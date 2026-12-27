// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Snap.Hutao.Extended.Server.Controller;
using Snap.Hutao.Extended.Server.Job;
using Snap.Hutao.Extended.Server.Model.Context;
using Snap.Hutao.Extended.Server.Model.Entity.GachaLog;
using Snap.Hutao.Extended.Server.Model.GachaLog;
using Snap.Hutao.Extended.Server.Model.Metadata;
using Snap.Hutao.Extended.Server.Model.Response;
using Snap.Hutao.Extended.Server.Service.GachaLog;
using Snap.Hutao.Extended.Server.Service.GachaLog.Statistics;
using Xunit;

namespace Snap.Hutao.Extended.Server.Tests;

public sealed class GlobalWishStatisticsTests
{
    [Fact]
    public void PublishesPartialBannersAndSixIndependentDistributions()
    {
        AssertSnapshots(mysql: false);
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public void PersistsAllDistributionsOnMySql()
    {
        AssertSnapshots(mysql: true);
    }

    [Fact]
    public void EmptyStoreSuppliesConcreteLists()
    {
        using ExportTestEnvironment environment = new();
        using MemoryCache cache = new(new MemoryCacheOptions());
        GachaLogController controller = new(new(environment.Context, cache));
        GachaEventStatistics events = Payload<GachaEventStatistics>(controller.CurrentEventStatistics());
        Assert.Empty(events.AvatarEvent);
        Assert.Empty(events.AvatarEvent2);
        Assert.Empty(events.WeaponEvent);
        Assert.Empty(events.Chronicled);
        Assert.All(Distributions(controller), item => Assert.Empty(item.Distribution));
    }

    [Fact]
    public void MissingMetadataBreaksIntervalsWithoutCountingAcrossPlayers()
    {
        using ExportTestEnvironment environment = new();
        using MemoryCache cache = new(new MemoryCacheOptions());
        GachaLogStatisticsTracker tracker = new(new() { [1] = 5, [2] = 3 }, new()) { Uid = "100000001" };
        tracker.Track([Item(1), Item(999), Item(1)]);
        tracker.Uid = "100000003";
        tracker.Track([Item(2), Item(1)]);
        GachaEventStatistics result = tracker.CompleteTracking(environment.Context, cache);
        Assert.Equal(5, result.PullsEnumerated);
        Assert.Empty(Payload<GachaDistribution>(new GachaLogController(new(environment.Context, cache)).AvatarEventDistribution()).Distribution);
        Assert.Equal(["100000002"], environment.Context.InvalidGachaUids.Select(row => row.Uid).ToArray());
    }

    [Fact]
    public void InvalidSamplesDoNotReplacePublishedCounts()
    {
        using ExportTestEnvironment environment = new();
        using MemoryCache cache = new(new MemoryCacheOptions());
        GachaLogStatisticsTracker valid = new(new() { [1] = 5 }, new());
        valid.Track([Item(1)]);
        valid.CompleteTracking(environment.Context, cache);

        GachaLogStatisticsTracker invalid = new(new() { [1] = 5, [2] = 3 }, new()) { Uid = "100000001" };
        invalid.Track([Item(1), .. Enumerable.Repeat(Item(2), 90), Item(1)]);
        Assert.Equal(GachaEventStatisticsStatus.InvalidItemDetected, invalid.CompleteTracking(environment.Context, cache).Status);
        Assert.Equal(1, Payload<GachaEventStatistics>(new GachaLogController(new(environment.Context, cache)).CurrentEventStatistics()).PullsEnumerated);
        Assert.Contains(environment.Context.InvalidGachaUids, row => row.Uid == "100000001");
    }

    [Fact]
    public void MizukiBecomesAStandardLossFromVersion55ForBothAvatarBanners()
    {
        DateTimeOffset release = new(2025, 3, 26, 6, 0, 0, TimeSpan.FromHours(8));
        Assert.False(SpecializedGachaLogItems.IsAvatarStandardWishItem(10000109, release.AddSeconds(-1)));
        foreach (GachaConfigType pool in new[] { GachaConfigType.ActivityAvatar, GachaConfigType.SpeicalActivityAvatar })
        {
            EntityGachaItem item = Item(10000109, pool);
            item.Time = release;
            Assert.True(SpecializedGachaLogItems.IsStandardWishItem(item));
        }

        Assert.False(SpecializedGachaLogItems.IsStandardWishItem(Item(10000109, GachaConfigType.ActivityWeapon)));
    }

    internal static async Task AssertScheduledRefreshAsync(MetadataDbContext metadata)
    {
        using ExportTestEnvironment environment = new(mysql: true);
        await using ServiceProvider services = new ServiceCollection()
            .AddSingleton(environment.Context)
            .AddSingleton(metadata)
            .AddMemoryCache()
            .AddTransient<GachaLogStatisticsRefreshJob>()
            .AddTransient<GachaLogStatisticsService>()
            .AddTransient<GachaLogService>()
            .BuildServiceProvider();
        GachaLogService uploads = services.GetRequiredService<GachaLogService>();
        const int Mizuki = 10000109;
        const int Fischl = 10000031;
        const int Aquila = 11501;
        const int Favonius = 11401;
        Assert.True(await metadata.KnownItems.AnyAsync(item => item.Id == Mizuki && item.Quality == 5));
        Assert.True(await metadata.KnownItems.AnyAsync(item => item.Id == Aquila && item.Quality == 5));
        int outfit = (int)await metadata.BeyondItems.Where(item => item.Locale == "CHS" && item.RankLevel == 5).Select(item => item.Id).FirstAsync();
        int accessory = (int)await metadata.BeyondItems.Where(item => item.Locale == "CHS" && item.RankLevel == 4).Select(item => item.Id).FirstAsync();
        List<SimpleGachaItem> items = [];
        foreach (GachaConfigType pool in new[]
        {
            GachaConfigType.ActivityAvatar, GachaConfigType.ActivityWeapon, GachaConfigType.Standard,
            GachaConfigType.ActivityCity, GachaConfigType.UGCStandard, GachaConfigType.UGCAvatarEventWish,
        })
        {
            bool beyond = pool is GachaConfigType.UGCStandard or GachaConfigType.UGCAvatarEventWish;
            int orange = beyond ? outfit : pool == GachaConfigType.ActivityWeapon ? Aquila : Mizuki;
            int purple = beyond ? accessory : pool == GachaConfigType.ActivityWeapon ? Favonius : Fischl;
            foreach (int id in new[] { orange, purple, orange })
            {
                items.Add(new()
                {
                    GachaType = pool,
                    QueryType = pool,
                    Time = DateTimeOffset.UtcNow.AddSeconds(items.Count - 30),
                    Id = 9007199254750000L + items.Count,
                    ItemId = id,
                });
            }
        }

        GachaLogSaveResult saved = await uploads.SaveGachaItemsAsync(1, "100000007", items);
        Assert.Equal(GachaLogSaveResultKind.Ok, saved.Kind);
        Assert.Equal(items.Count, saved.SaveCount);
        Assert.Equal(items.Count, await environment.Context.GachaItems.CountAsync(item => item.IsTrusted));
        await services.GetRequiredService<GachaLogStatisticsRefreshJob>().Execute(null!, default);
        Assert.False(await environment.Context.InvalidGachaUids.AnyAsync(entry => entry.Uid == "100000007"));
        environment.Context.ChangeTracker.Clear();
        using MemoryCache fresh = new(new MemoryCacheOptions());
        GachaLogController controller = new(new(environment.Context, fresh));
        Assert.Equal(18, Payload<GachaEventStatistics>(controller.CurrentEventStatistics()).PullsEnumerated);
        Assert.All(Distributions(controller), data =>
        {
            Assert.Equal(2, data.TotalValidPulls);
            Assert.Equal(2, Assert.Single(data.Distribution).Pull);
        });
    }

    private static void AssertSnapshots(bool mysql)
    {
        using ExportTestEnvironment environment = new(mysql: mysql);
        using MemoryCache cache = new(new MemoryCacheOptions());
        GachaEventBundle events = new()
        {
            AvatarEvent1 = new()
            {
                Type = GachaConfigType.ActivityAvatar,
                From = new(2026, 12, 16, 6, 0, 0),
                To = new(2026, 12, 17, 6, 0, 0),
                UpOrangeList = "[1]",
            },
        };
        GachaLogStatisticsTracker tracker = new(new() { [1] = 5, [2] = 3, [3] = 4 }, events);
        foreach (GachaConfigType pool in new[]
        {
            GachaConfigType.ActivityAvatar, GachaConfigType.ActivityWeapon, GachaConfigType.Standard,
            GachaConfigType.ActivityCity, GachaConfigType.UGCStandard, GachaConfigType.UGCActivityAvatarMaleTwo,
        })
        {
            tracker.Track([Item(2, pool), Item(1, pool), Item(3, pool), Item(1, pool)]);
        }

        GachaEventStatistics result = tracker.CompleteTracking(environment.Context, cache);
        Assert.Equal(GachaEventStatisticsStatus.Ok, result.Status);
        Assert.Equal(24, result.PullsEnumerated);
        Assert.Equal(4, result.AvatarEvent.Sum(item => item.Count));
        Assert.Equal(2, Assert.Single(result.AvatarEvent, item => item.Item == 1).Count);
        Assert.Empty(result.AvatarEvent2);
        Assert.Empty(result.WeaponEvent);
        environment.Context.ChangeTracker.Clear();
        using MemoryCache fresh = new(new MemoryCacheOptions());
        GachaLogController controller = new(new(environment.Context, fresh));
        Assert.Equal(24, Payload<GachaEventStatistics>(controller.CurrentEventStatistics()).PullsEnumerated);
        Assert.All(Distributions(controller), snapshot =>
        {
            Assert.Equal(2, snapshot.TotalValidPulls);
            PullCount count = Assert.Single(snapshot.Distribution);
            Assert.Equal(2, count.Pull);
            Assert.Equal(1, count.Count);
        });
    }

    private static EntityGachaItem Item(int id, GachaConfigType type = GachaConfigType.ActivityAvatar)
    {
        return new()
        {
            ItemId = id,
            GachaType = type,
            QueryType = type,
            Time = new(2026, 12, 15, 22, 0, 0, TimeSpan.Zero),
        };
    }

    private static T Payload<T>(IActionResult action)
    {
        return Assert.IsType<Response<T>>(Assert.IsType<JsonResult>(action).Value).Data!;
    }

    private static IEnumerable<GachaDistribution> Distributions(GachaLogController controller)
    {
        yield return Payload<GachaDistribution>(controller.AvatarEventDistribution());
        yield return Payload<GachaDistribution>(controller.WeaponEventDistribution());
        yield return Payload<GachaDistribution>(controller.StandardDistribution());
        yield return Payload<GachaDistribution>(controller.ChronicledDistribution());
        yield return Payload<GachaDistribution>(controller.BeyondStandardDistribution());
        yield return Payload<GachaDistribution>(controller.BeyondEventDistribution());
    }
}
