// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Snap.Hutao.Extended.Server.Job;
using Snap.Hutao.Extended.Server.Service.RoleCombat;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Snap.Hutao.Extended.Server.Tests;

public sealed partial class WebPortalHttpTests
{
    [Fact]
    public void TheatreResetUsesFourAmInChina()
    {
        DateTimeOffset reset = new(2026, 12, 1, 4, 0, 0, TimeSpan.FromHours(8));
        Assert.Equal(32, RoleCombatScheduleId.GetForDateTimeOffset(reset.ToUniversalTime()));
        Assert.Equal(31, RoleCombatScheduleId.GetForDateTimeOffset(reset.AddSeconds(-1)));
        Assert.Equal(reset.AddMonths(-1), RoleCombatScheduleId.StartOfPeriod(reset.AddSeconds(-1)));
    }

    [Fact]
    public Task TheatreUploadReplacesPerPlayerAndKeepsPreviousPeriod()
    {
        return CheckTheatreAsync(mysql: false);
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public Task TheatreUploadReplacesPerPlayerAndKeepsPreviousPeriodOnMySql()
    {
        return CheckTheatreAsync(mysql: true);
    }

    private static async Task CheckTheatreAsync(bool mysql)
    {
        using ExportTestEnvironment environment = new(mysql: mysql);
        DateTimeOffset start = RoleCombatScheduleId.StartOfPeriod(DateTimeOffset.UtcNow);
        int id = RoleCombatScheduleId.GetForDateTimeOffset(start);
        environment.Context.RoleCombatRecords.Add(new()
        {
            Uid = "100000004",
            Uploader = "Snap Hutao",
            UploadTime = start.AddDays(-1).ToUnixTimeSeconds(),
            Avatars = [new() { AvatarId = 10000001 }],
        });
        await environment.Context.SaveChangesAsync();
        await using WebApplication app = await CreateServerAsync(environment, configure: services =>
        {
            services.AddTransient<RoleCombatService>();
            services.AddTransient<RoleCombatRecordCleanJob>();
        });
        using HttpClient client = app.GetTestClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Snap Hutao/2.1.9.0");
        JsonElement empty = await StatsAsync(false);
        Assert.Equal(id, empty.GetProperty("ScheduleId").GetInt32());
        Assert.Empty(empty.GetProperty("BackupAvatarRates").EnumerateArray());
        int[] avatars = Enumerable.Range(10000011, 8).ToArray();
        await UploadAsync("100000004", avatars);
        Assert.Equal(1, (await StatsAsync(false)).GetProperty("RecordTotal").GetInt32());
        await UploadAsync("100000004", [10000020, .. avatars.Skip(1), 10000020]);
        await UploadAsync("100000005", avatars);
        using (IServiceScope scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<RoleCombatRecordCleanJob>().Execute(null!, default);
            await scope.ServiceProvider.GetRequiredService<RoleCombatService>().RunAsync();
        }

        JsonElement current = await StatsAsync(false);
        Assert.Equal(2, current.GetProperty("RecordTotal").GetInt32());
        var rates = current.GetProperty("BackupAvatarRates").EnumerateArray().ToDictionary(item => item.GetProperty("Item").GetInt32(), item => item.GetProperty("Rate").GetDouble());
        Assert.Equal(9, rates.Count);
        Assert.Equal(0.5, rates[10000011]);
        Assert.Equal(0.5, rates[10000020]);
        Assert.Equal(1, rates[10000012]);
        JsonElement last = await StatsAsync(true);
        Assert.Equal(id - 1, last.GetProperty("ScheduleId").GetInt32());
        Assert.Equal(1, last.GetProperty("RecordTotal").GetInt32());
        Assert.Equal(10000001, Assert.Single(last.GetProperty("BackupAvatarRates").EnumerateArray()).GetProperty("Item").GetInt32());
        Assert.Equal(2, await environment.Context.RoleCombatRecords.CountAsync());

        async Task<JsonElement> StatsAsync(bool last)
        {
            using HttpResponseMessage response = await client.GetAsync("/RoleCombat/Statistics?Last=" + last);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        }

        async Task UploadAsync(string uid, int[] selected)
        {
            using HttpResponseMessage response = await client.PostAsJsonAsync("/RoleCombat/Upload", new
            {
                Version = 1, Identity = "Snap Hutao", Uid = uid, ScheduleId = id, BackupAvatars = selected,
            });
            response.EnsureSuccessStatusCode();
            Assert.Equal(0, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("retcode").GetInt32());
        }
    }
}
