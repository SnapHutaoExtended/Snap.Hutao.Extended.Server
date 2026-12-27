// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Snap.Hutao.Extended.Server.Job;
using Snap.Hutao.Extended.Server.Model.Upload;
using Snap.Hutao.Extended.Server.Service.Legacy;
using Snap.Hutao.Extended.Server.Service.Legacy.PizzaHelper;
using Snap.Hutao.Extended.Server.Service.Ranking;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Snap.Hutao.Extended.Server.Tests;

public sealed partial class WebPortalHttpTests
{
    [Fact]
    public void AbyssMonthlyRolloverMatchesChinaTime()
    {
        DateTimeOffset reset = new(2026, 1, 15, 20, 0, 0, TimeSpan.Zero);
        Assert.Equal(reset, SpiralAbyssScheduleId.StartOfPeriod(reset));
        Assert.Equal(reset.AddMonths(-1), SpiralAbyssScheduleId.StartOfPeriod(reset.AddSeconds(-1)));
        Assert.Equal(SpiralAbyssScheduleId.GetForDateTimeOffset(reset.AddSeconds(-1)) + 1, SpiralAbyssScheduleId.GetForDateTimeOffset(reset));
        Assert.Equal(reset, SpiralAbyssScheduleId.StartOfPeriod(reset.AddDays(22)));
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public async Task AbyssUploadRankRefreshAndRolloverThroughDesktopApi()
    {
        using ExportTestEnvironment environment = new(mysql: true);
        await using WebApplication app = await CreateServerAsync(environment, configure: services =>
        {
            services.AddScoped<PizzaHelperRecordService>();
            services.AddScoped<RecordService>();
            services.AddScoped<IRankService, RankService>();
            services.AddScoped<SpiralAbyssStatisticsService>();
            services.AddTransient<SpiralAbyssRecordCleanJob>();
            services.AddTransient<StatisticsService>();
        });
        using HttpClient desktop = app.GetTestClient();
        desktop.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Snap Hutao/2.1.10.0");
        const string First = "100000006";
        const string Second = "8000000001";
        const string Retired = "100000008";
        int[] ids = [10000005, 10000006, 10000015, 10000021, 10000022, 10000023, 10000024, 10000025, 10000026];
        int period = SpiralAbyssScheduleId.GetForNow();
        long start = SpiralAbyssScheduleId.StartOfPeriod(DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        await UploadAsync(Retired, ids[0], 400, 1000);
        await environment.Context.Records.Where(r => r.Uid == Retired).ExecuteUpdateAsync(update => update.SetProperty(r => r.UploadTime, start - 1));
        Assert.False((await ReadAsync("Record/Check?Uid=" + Retired)).GetBoolean());
        await UploadAsync(First, ids[0], 200, 400);
        await UploadAsync(Second, ids[0], 100, 600);
        Assert.True((await ReadAsync("Record/Check?Uid=" + Second)).GetBoolean());
        JsonElement first = await ReadAsync("Record/Rank?Uid=" + First);
        Assert.Equal(1D, first.GetProperty("Damage").GetProperty("Rate").GetDouble());
        Assert.Equal(0.5D, first.GetProperty("TakeDamage").GetProperty("RateOnAvatar").GetDouble());
        await UploadAsync(First, ids[2], 300, 700);
        Assert.Equal(1D, (await ReadAsync("Record/Rank?Uid=" + Second)).GetProperty("Damage").GetProperty("RateOnAvatar").GetDouble());
        Assert.Equal(3, await environment.Context.Records.CountAsync());
        using (IServiceScope scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<SpiralAbyssRecordCleanJob>().Execute(null!, default);
            await scope.ServiceProvider.GetRequiredService<StatisticsService>().RunAsync();
            await scope.ServiceProvider.GetRequiredService<SpiralAbyssRecordCleanJob>().Execute(null!, default);
        }

        Assert.Equal(2, await environment.Context.Records.CountAsync());
        Assert.Equal(2, await environment.Context.SpiralAbysses.CountAsync());
        Assert.Equal(8, await environment.Context.SpiralAbyssFloors.CountAsync());
        Assert.Equal(2, await environment.Context.TakeDamageRanks.CountAsync());
        Assert.Equal(2, await environment.Context.DamageRanks.CountAsync());
        Assert.Equal(18, await environment.Context.Avatars.CountAsync());
        foreach (bool previous in new[] { false, true })
        {
            JsonElement overview = await ReadAsync("Statistics/Overview?Last=" + previous);
            int expected = previous ? 1 : 2;
            Assert.Equal(previous ? period - 1 : period, overview.GetProperty("ScheduleId").GetInt32());
            Assert.Equal(expected, overview.GetProperty("RecordTotal").GetInt32());
            Assert.Equal(expected, overview.GetProperty("SpiralAbyssFullStar").GetInt32());
            foreach (string part in new[] { "Avatar/AttendanceRate", "Avatar/UtilizationRate", "Avatar/HoldingRate", "Avatar/AvatarCollocation", "Weapon/WeaponCollocation", "Team/Combination" })
            {
                Assert.NotEmpty((await ReadAsync($"Statistics/{part}?Last={previous}")).EnumerateArray());
            }
        }

        async Task<JsonElement> ReadAsync(string route)
        {
            using HttpResponseMessage response = await desktop.GetAsync("/" + route);
            response.EnsureSuccessStatusCode();
            JsonElement result = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(0, result.GetProperty("retcode").GetInt32());
            return result.GetProperty("data");
        }

        async Task UploadAsync(string uid, int damageAvatar, int damage, int taken)
        {
            var record = new
            {
                Uid = uid,
                Identity = UploaderIdentities.GenshinPizzaHelper,
                Avatars = ids.Select(avatar => new { AvatarId = avatar, WeaponId = 11501, ReliquarySetIds = new[] { 1500001, 1500001 } }),
                SpiralAbyss = new
                {
                    ScheduleId = period,
                    TotalBattleTimes = 12,
                    TotalWinTimes = 12,
                    Damage = new { AvatarId = damageAvatar, Value = damage },
                    TakeDamage = new { AvatarId = ids[1], Value = taken },
                    Floors = Enumerable.Range(9, 4).Select(floor => new
                    {
                        Index = floor,
                        Star = 9,
                        Levels = Enumerable.Range(1, 3).Select(level => new
                        {
                            Index = level,
                            Star = 3,
                            Battles = new[] { new { Index = 1, Avatars = ids[..4] }, new { Index = 2, Avatars = ids[4..8] } },
                        }),
                    }),
                },
            };
            using HttpResponseMessage response = await desktop.PostAsJsonAsync("/Record/Upload", record);
            response.EnsureSuccessStatusCode();
            JsonElement data = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(data.GetProperty("retcode").GetInt32() == 0, data.GetProperty("message").GetString());
        }
    }
}
