// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Snap.Hutao.Extended.Server.Controller;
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
