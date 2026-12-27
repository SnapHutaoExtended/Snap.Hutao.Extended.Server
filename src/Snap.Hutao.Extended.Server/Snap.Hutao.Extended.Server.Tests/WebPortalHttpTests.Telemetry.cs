// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Snap.Hutao.Extended.Server.Service.Telemetry;
using Snap.Hutao.Extended.Server.Service.WebPortal;
using StackExchange.Redis;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Snap.Hutao.Extended.Server.Tests;

public sealed partial class WebPortalHttpTests
{
    [ExportIntegrationFact("HUTAO_EXPORT_TEST_REDIS")]
    public async Task CrashSummariesOnlyCountApprovedFieldsAndRequireMaintainerToRead()
    {
        const string Summary = "/HutaoLog/Summary";
        const string Report = "/api/web/maintenance/crash-summaries";
        const string Payload = """{"consent":true,"version":"2.1.10","windows":11,"category":3}""";
        using ExportTestEnvironment environment = new();
        environment.Options.RedisAddress = Environment.GetEnvironmentVariable("HUTAO_EXPORT_TEST_REDIS")!;
        await using WebApplication app = await CreateServerAsync(environment, configure: TelemetryService.Configure);
        using HttpClient desktop = app.GetTestClient();
        using Browser browser = new(app.GetTestServer());
        IDatabase db = await app.Services.GetRequiredService<RedisWebPortalStore>().GetDatabaseAsync();
        string key = TelemetryService.Key(DateTime.UtcNow);
        const string Field = "2.1.10|11|3";
        long before = (long?)await db.HashGetAsync(key, Field) ?? 0L;

        foreach (string bad in new[]
        {
            Payload.Replace("true", "false"),
            Payload.Replace("2.1.10", "2.1.10-user"),
            Payload.Replace("2.1.10", "2.1.0010"),
            Payload.Replace(":11", ":12"),
            Payload.Replace(":3", ":8"),
            Payload.Replace(":3", ":\"3\""),
            Payload.Replace("}", ",\"message\":\"private\"}"),
            Payload.Replace("}", ",\"deviceId\":\"private\"}"),
            Payload.Replace("\"consent\":true,", string.Empty),
            Payload.Replace(",\"category\":3", string.Empty),
        })
        {
            using HttpResponseMessage invalid = await desktop.PostAsync(Summary, new StringContent(bad, Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }

        Assert.Equal(before, (long?)await db.HashGetAsync(key, Field) ?? 0L);
        for (int i = 0; i < 2; i++)
        {
            using HttpResponseMessage response = await desktop.PostAsync(Summary, new StringContent(Payload, Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        Assert.Equal(before + 2, (long)await db.HashGetAsync(key, Field));
        Assert.InRange((await db.KeyTimeToLiveAsync(key))!.Value.TotalDays, 28.99, 30);
        using HttpResponseMessage oldPost = await desktop.PostAsJsonAsync("/HutaoLog/Upload", new { message = "private" });
        using HttpResponseMessage oldRead = await desktop.GetAsync("/HutaoLog/ByDeviceId?id=fixture");
        Assert.Equal(HttpStatusCode.Gone, oldPost.StatusCode);
        Assert.Equal(HttpStatusCode.Gone, oldRead.StatusCode);
        using HttpResponseMessage anonymous = await browser.SendAsync(HttpMethod.Get, Report);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        environment.Handler.Payload = LoginCaptcha;
        await SignInAsync(browser, Owner);
        using HttpResponseMessage forbidden = await browser.SendAsync(HttpMethod.Get, Report);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        await environment.Context.Users.Where(user => user.Id == 1).ExecuteUpdateAsync(set => set.SetProperty(user => user.IsMaintainer, true));
        using HttpResponseMessage report = await browser.SendAsync(HttpMethod.Get, Report);
        JsonElement stats = await report.Content.ReadFromJsonAsync<JsonElement>();
        JsonElement row = stats.GetProperty("counts").EnumerateArray().Single(item =>
            item.GetProperty("version").GetString() == "2.1.10" && item.GetProperty("windows").GetInt32() == 11 && item.GetProperty("category").GetInt32() == 3);
        Assert.Equal(before + 2, row.GetProperty("count").GetInt64());
        Assert.Equal(4, row.EnumerateObject().Count());
    }
}
