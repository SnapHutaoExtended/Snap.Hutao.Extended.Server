// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Snap.Hutao.Extended.Server.Controller;
using Snap.Hutao.Extended.Server.Model.Context;
using Snap.Hutao.Extended.Server.Model.Entity.Injection;
using Snap.Hutao.Extended.Server.Model.Entity.Passport;
using Snap.Hutao.Extended.Server.Service.Injection;
using Snap.Hutao.Extended.Server.Service.Authorization;
using System.Data.Common;
using System.IdentityModel.Tokens.Jwt;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Snap.Hutao.Extended.Server.Tests;

public sealed class InjectionHttpTests
{
    private const string Version = "7.3.0";
    private static readonly SymmetricSecurityKey SigningKey = new(Encoding.UTF8.GetBytes("Synthetic injection endpoint policy signing fixture"));

    [Fact]
    public async Task AnonymousStatusAndArtifactDownloadsAreRejected()
    {
        using Fixture fixture = new();
        await using var app = await fixture.CreateServerAsync();
        using HttpClient client = app.GetTestClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync($"/Injection/Status?gameVersion={Version}&protocolVersion=1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync($"/Injection/Artifact/{Version}?protocolVersion=1")).StatusCode);
    }

    [Fact]
    public async Task PolicyGlobalAndSelectedMachineControlImmediateAuthorizedDownloads()
    {
        using Fixture fixture = new();
        await using var app = await fixture.CreateServerAsync();
        using HttpClient user = fixture.CreateClient(app, 1, "device-a");
        using HttpClient otherUser = fixture.CreateClient(app, 2, "device-a");
        using HttpClient admin = fixture.CreateClient(app, 1, "admin-device");

        JsonElement initial = await GetStatusAsync(user);
        Assert.False(initial.GetProperty("allowed").GetBoolean());
        Assert.Equal("Disabled", initial.GetProperty("reason").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync($"/Injection/Artifact/{Version}?protocolVersion=1")).StatusCode);
        Guid revision = Guid.Empty;
        using HttpResponseMessage forbiddenAdmin = await admin.PutAsJsonAsync("/Injection/Admin/Policy", new { Mode = "Global", ExpectedRevision = revision });
        Assert.Equal(HttpStatusCode.OK, forbiddenAdmin.StatusCode);
        JsonElement updated = await forbiddenAdmin.Content.ReadFromJsonAsync<JsonElement>();
        revision = updated.GetProperty("revision").GetGuid();

        JsonElement allowed = await GetStatusAsync(user);
        Assert.True(allowed.GetProperty("allowed").GetBoolean());
        Assert.Equal("Global", allowed.GetProperty("mode").GetString());
        Assert.Equal(fixture.PluginSha, allowed.GetProperty("artifact").GetProperty("sha256").GetString());
        string lease = allowed.GetProperty("lease").GetString()!;
        VerifyLeaseSignature(lease);
        using HttpResponseMessage download = await user.GetAsync($"/Injection/Artifact/{Version}?protocolVersion=1");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.True(download.Headers.CacheControl?.NoStore);
        byte[] content = await download.Content.ReadAsByteArrayAsync();
        Assert.Equal(fixture.BundleBytes, content);

        using HttpResponseMessage stale = await admin.PutAsJsonAsync("/Injection/Admin/Policy", new { Mode = "Disabled", ExpectedRevision = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using HttpResponseMessage selected = await admin.PutAsJsonAsync("/Injection/Admin/Policy", new { Mode = "SelectedMachines", ExpectedRevision = revision });
        Assert.Equal(HttpStatusCode.OK, selected.StatusCode);
        Assert.False((await GetStatusAsync(user)).GetProperty("allowed").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync($"/Injection/Artifact/{Version}?protocolVersion=1")).StatusCode);

        using HttpResponseMessage grant = await admin.PostAsJsonAsync("/Injection/Admin/Machines", new { DeviceId = "device-a", Note = "fixture" });
        grant.EnsureSuccessStatusCode();
        string deviceHash = (await grant.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deviceHash").GetString()!;
        Assert.True((await GetStatusAsync(user)).GetProperty("allowed").GetBoolean());
        Assert.False((await GetStatusAsync(otherUser, "device-b")).GetProperty("allowed").GetBoolean());
        using HttpResponseMessage revoked = await admin.DeleteAsync($"/Injection/Admin/Machines/{deviceHash}");
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        Assert.False((await GetStatusAsync(user)).GetProperty("allowed").GetBoolean());
    }

    [Fact]
    public async Task MissingDeviceHeaderAndNonMaintainerAreRejected()
    {
        using Fixture fixture = new();
        await using var app = await fixture.CreateServerAsync();
        using HttpClient noDevice = fixture.CreateClient(app, 1, null);
        Assert.Equal(HttpStatusCode.BadRequest, (await noDevice.GetAsync($"/Injection/Status?gameVersion={Version}&protocolVersion=1")).StatusCode);
        using HttpClient regular = fixture.CreateClient(app, 2, "device-b");
        Assert.Equal(HttpStatusCode.Forbidden, (await regular.GetAsync("/Injection/Admin/Policy")).StatusCode);
        using HttpClient admin = fixture.CreateClient(app, 1, "device-a");
        using HttpResponseMessage policy = await admin.GetAsync("/Injection/Admin/Policy");
        policy.EnsureSuccessStatusCode();
        JsonElement body = await policy.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.TryGetProperty("LeaseSigningPrivateKeyPkcs8Base64", out _));
        Assert.True(body.GetProperty("leaseSigningConfigured").GetBoolean());
        Assert.Contains(Version, body.GetProperty("availableGameVersions").EnumerateArray().Select(item => item.GetString()));
    }

    private static async Task<JsonElement> GetStatusAsync(HttpClient client, string? device = "device-a")
    {
        using HttpRequestMessage request = new(HttpMethod.Get, $"/Injection/Status?gameVersion={Version}&protocolVersion=1");
        if (device is not null)
        {
            request.Headers.Add("x-hutao-device-id", device);
        }

        using HttpResponseMessage response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static void VerifyLeaseSignature(string lease)
    {
        string[] parts = lease.Split('.');
        Assert.Equal(3, parts.Length);
        using ECDsa verifier = ECDsa.Create();
        verifier.ImportSubjectPublicKeyInfo(Convert.FromBase64String(TestKeys.PublicKey), out _);
        byte[] signature = Base64UrlDecode(parts[2]);
        Assert.True(verifier.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        using JsonDocument payload = JsonDocument.Parse(Base64UrlDecode(parts[1]));
        Assert.Equal("Snap.Hutao.Extended.Client", payload.RootElement.GetProperty("aud").GetString());
        Assert.Equal(1, payload.RootElement.GetProperty("abi").GetInt32());
    }

    private static byte[] Base64UrlDecode(string value)
    {
        string padded = value.Replace('-', '+').Replace('_', '/') + new string('=', (4 - value.Length % 4) % 4);
        return Convert.FromBase64String(padded);
    }

    private sealed class TestKeys
    {
        public static readonly ECDsa Key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        public static readonly string PublicKey = Convert.ToBase64String(Key.ExportSubjectPublicKeyInfo());
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string directory;

        public Fixture()
        {
            directory = Path.Combine(Path.GetTempPath(), "hutao-injection-http-" + Guid.NewGuid().ToString("N"));
            string versionDirectory = Path.Combine(directory, Version);
            Directory.CreateDirectory(versionDirectory);
            byte[] plugin = Encoding.UTF8.GetBytes("fake-plugin-hash");
            byte[] helper = Encoding.UTF8.GetBytes("fake-helper-binary");
            PluginSha = Convert.ToHexStringLower(SHA256.HashData(plugin));
            BundleBytes = BuildBundle(versionDirectory, plugin, helper);
            Environment = new ExportTestEnvironment();
            Environment.Options.Injection = new()
            {
                ArtifactDirectory = directory,
                LeaseSigningPrivateKeyPkcs8Base64 = Convert.ToBase64String(TestKeys.Key.ExportPkcs8PrivateKey()),
            };
            Environment.Context.Users.Single(user => user.Id == 1).IsMaintainer = true;
            Environment.Context.SaveChanges();
            Environment.Context.ChangeTracker.Clear();
        }

        public ExportTestEnvironment Environment { get; }

        public byte[] BundleBytes { get; }

        public string PluginSha { get; }

        public async Task<WebApplication> CreateServerAsync()
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            IServiceCollection services = builder.Services;
            services.AddSingleton(Environment.Options);
            services.AddSingleton<AppDbContext>();
            services.AddDbContext<AppDbContext>((provider, options) => options.UseSqlite(provider.GetRequiredService<DbConnection>()));
            services.AddSingleton(provider => (DbConnection)Environment.Context.Database.GetDbConnection());
            services.AddIdentityCore<HutaoUser>();
            services.AddAuthentication("Bearer").AddJwtBearer(options =>
            {
                options.TokenValidationParameters = new() { IssuerSigningKey = SigningKey, ValidateIssuerSigningKey = true, ValidateIssuer = false, ValidateAudience = false };
            });
            services.AddAuthorization();
            services.AddSingleton<InjectionArtifactStore>();
            services.AddSingleton<InjectionLeaseIssuer>();
            services.AddScoped<InjectionAccessService>();
            services.AddControllers().AddApplicationPart(typeof(InjectionController).Assembly).AddJsonOptions(options => options.JsonSerializerOptions.PropertyNameCaseInsensitive = true);
            WebApplication app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapControllers();
            await app.StartAsync();
            app.GetTestServer().BaseAddress = new("https://localhost");
            return app;
        }

        public HttpClient CreateClient(WebApplication app, int userId, string? device)
        {
            HttpClient client = app.GetTestClient();
            JwtSecurityToken credential = new(claims: [new Claim(PassportClaimTypes.UserId, userId.ToString())], expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new(SigningKey, SecurityAlgorithms.HmacSha256));
            client.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(credential));
            if (device is not null)
            {
                client.DefaultRequestHeaders.Add("x-hutao-device-id", device);
            }

            return client;
        }

        public void Dispose()
        {
            Environment.Dispose();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }

        private static byte[] BuildBundle(string versionDirectory, byte[] plugin, byte[] helper)
        {
            string bundleName = $"Snap.Hutao.Injection.{Version}.zip";
            string bundlePath = Path.Combine(versionDirectory, bundleName);
            using (ZipArchive archive = ZipFile.Open(bundlePath, ZipArchiveMode.Create))
            {
                Write(archive, "UnlockerIsland.dll", plugin);
                Write(archive, "FullTrust.exe", helper);
            }

            byte[] bundle = File.ReadAllBytes(bundlePath);
            var manifest = new
            {
                schemaVersion = 1,
                gameVersion = Version,
                bundleFileName = bundleName,
                bundleSha256 = Convert.ToHexStringLower(SHA256.HashData(bundle)),
                bundleSize = bundle.LongLength,
                artifact = new { fileName = "UnlockerIsland.dll", sha256 = Convert.ToHexStringLower(SHA256.HashData(plugin)), size = plugin.LongLength },
                fullTrust = new { fileName = "FullTrust.exe", sha256 = Convert.ToHexStringLower(SHA256.HashData(helper)), size = helper.LongLength },
            };
            File.WriteAllText(Path.Combine(versionDirectory, "manifest.json"), JsonSerializer.Serialize(manifest));
            return bundle;
        }

        private static void Write(ZipArchive archive, string name, byte[] data)
        {
            ZipArchiveEntry entry = archive.CreateEntry(name);
            using Stream stream = entry.Open();
            stream.Write(data);
        }
    }
}
