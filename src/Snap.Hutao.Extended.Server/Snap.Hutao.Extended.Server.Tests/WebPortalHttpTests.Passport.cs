// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Snap.Hutao.Extended.Server.Controller.Filter;
using Snap.Hutao.Extended.Server.Option;
using Snap.Hutao.Extended.Server.Service;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Snap.Hutao.Extended.Server.Tests;

public sealed partial class WebPortalHttpTests
{
    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL", "HUTAO_EXPORT_TEST_REDIS")]
    public async Task DesktopPassportRegistrationRecoveryAndCloudRoundTrip()
    {
        using ExportTestEnvironment environment = new(mysql: true);
        using RSA fixture = RSA.Create(2048);
        using PassportMailbox mailbox = new();
        environment.Options.RSAPrivateKey = fixture.ExportPkcs8PrivateKeyPem();
        environment.Options.RedisAddress = Environment.GetEnvironmentVariable("HUTAO_EXPORT_TEST_REDIS")!;
        environment.Options.Resend = new() { Enabled = true, ApiKey = "fixture", EmailAddress = "sender@example.com" };

        await using WebApplication app = await CreateServerAsync(environment, configure: services =>
        {
            services.Configure<MvcOptions>(options => options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true);
            services.AddTransient<ValidateGachaLogPermission>();
            services.AddHttpClient(ResendMailTransport.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => mailbox);
            services.Configure<JwtBearerOptions>("Bearer", options => options.TokenValidationParameters = new()
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = environment.Options.GetJwtSecurityKey(),
                ValidateIssuer = true,
                ValidIssuer = environment.Options.JwtIssuer,
                ValidateAudience = false,
                RequireExpirationTime = true,
                ValidateLifetime = true,
            });
        });

        using HttpClient client = app.GetTestClient();
        string email = $"passport-{Guid.NewGuid():N}@example.com";
        string device = Guid.NewGuid().ToString("D");
        string account = Encrypt(email);
        string password = Encrypt(Password);
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Snap Hutao/2.1.9.0");
        client.DefaultRequestHeaders.Add("x-hutao-device-id", device);
        client.DefaultRequestHeaders.Add("x-hutao-device-name", "Test");
        client.DefaultRequestHeaders.Add("x-hutao-device-os", "Windows");
        const string Passport = "/Passport/v2/";

        await SendAsync(Passport + "Verify", new { UserName = account });
        JsonElement registration = await SendAsync(Passport + "Register", new { UserName = account, Password = password, VerifyCode = Encrypt(mailbox.TakeCode()) });
        SignIn(registration);
        Assert.Equal(email, (await SendAsync(Passport + "UserInfo")).GetProperty("UserName").GetString(), ignoreCase: true);
        await SendAsync(Passport + "LoggedInDevices");

        JsonElement session = await SendAsync(Passport + "RefreshToken", new { RefreshToken = Encrypt(registration.GetProperty("RefreshToken").GetString()!) });
        SignIn(session);
        await SendAsync(Passport + "UserInfo");
        await SendAsync(Passport + "RevokeToken", new { DeviceId = Encrypt(device) });
        client.DefaultRequestHeaders.Authorization = null;

        await SendAsync(Passport + "Verify", new { UserName = account, IsResetPassword = true });
        string changed = Encrypt("ChangedFixture1!");
        await SendAsync(Passport + "ResetPassword", new { UserName = account, Password = changed, VerifyCode = Encrypt(mailbox.TakeCode()) });
        SignIn(await SendAsync(Passport + "Login", new { UserName = account, Password = changed }));
        await SendAsync(Passport + "UserInfo");

        const string Uid = "100000004";
        const string Id = "9007199254740998";
        await SendAsync("/GachaLog/Upload", new
        {
            Uid,
            Items = new[] { new { Id, ItemId = 10000002, GachaType = 301, QueryType = 301, Time = DateTimeOffset.UtcNow } },
        });
        Assert.Equal(Uid, Assert.Single((await SendAsync("/GachaLog/Entries")).EnumerateArray()).GetProperty("Uid").GetString());
        await SendAsync("/GachaLog/EndIds?Uid=" + Uid);
        JsonElement records = await SendAsync("/GachaLog/Retrieve", new { Uid, EndIds = new Dictionary<string, string> { ["301"] = "0" } });
        Assert.Equal(Id, Assert.Single(records.EnumerateArray()).GetProperty("Id").GetString());
        foreach (string pool in new[] { "AvatarEvent", "WeaponEvent", "Chronicled", "Standard", "BeyondStandard", "BeyondEvent" })
        {
            JsonElement snapshot = await SendAsync("/GachaLog/Statistics/Distribution/" + pool);
            Assert.Equal(JsonValueKind.Array, snapshot.GetProperty("Distribution").ValueKind);
        }

        await SendAsync("/GachaLog/Delete?Uid=" + Uid);
        Assert.Empty((await SendAsync("/GachaLog/Entries")).EnumerateArray());
        await SendAsync(Passport + "RevokeAllTokens", new { });
        client.DefaultRequestHeaders.Authorization = null;
        await SendAsync(Passport + "Verify", new { UserName = account, IsCancelRegistration = true });
        await SendAsync(Passport + "Cancel", new { UserName = account, Password = changed, VerifyCode = Encrypt(mailbox.TakeCode()) });
        Assert.False(await environment.Context.Users.AnyAsync(row => row.NormalizedUserName == email.ToUpperInvariant()));

        string Encrypt(string value) => Convert.ToBase64String(fixture.Encrypt(Encoding.UTF8.GetBytes(value), RSAEncryptionPadding.OaepSHA1));

        void SignIn(JsonElement credentials)
        {
            client.DefaultRequestHeaders.Authorization = new("Bearer", credentials.GetProperty("AccessToken").GetString());
        }

        async Task<JsonElement> SendAsync(string path, object? payload = null)
        {
            using HttpResponseMessage response = payload is null ? await client.GetAsync(path) : await client.PostAsJsonAsync(path, payload);
            Assert.True(response.IsSuccessStatusCode, $"{path} HTTP {(int)response.StatusCode}");
            JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
            int code = body.GetProperty("retcode").GetInt32();
            Assert.True(code == 0, $"{path} retcode {code}");
            return body.TryGetProperty("data", out JsonElement data) ? data : default;
        }
    }

    private sealed class PassportMailbox : HttpMessageHandler
    {
        private string? code;

        public string TakeCode()
        {
            string? value = Interlocked.Exchange(ref code, null);
            Assert.NotNull(value);
            Assert.Equal(8, value.Length);
            return value;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal("https://api.resend.com/emails", request.RequestUri?.AbsoluteUri);
            JsonElement body = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
            string html = body.GetProperty("html").GetString()!;
            code = Regex.Match(html, """class="mail-code">([A-Z0-9]{8})<""", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)).Groups[1].Value;
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { id = Guid.NewGuid() }) };
        }
    }
}
