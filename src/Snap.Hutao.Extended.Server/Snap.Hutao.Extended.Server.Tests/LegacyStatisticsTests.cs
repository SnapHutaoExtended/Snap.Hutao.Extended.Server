// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Snap.Hutao.Extended.Server.Controller;
using Snap.Hutao.Extended.Server.Core;
using Snap.Hutao.Extended.Server.Model.Entity.SpiralAbyss;
using Snap.Hutao.Extended.Server.Model.Legacy;
using Snap.Hutao.Extended.Server.Model.Response;
using Snap.Hutao.Extended.Server.Service.Legacy;
using System.Text.Json;
using Xunit;

namespace Snap.Hutao.Extended.Server.Tests;

public sealed class LegacyStatisticsTests
{
    [Fact]
    public void MissingPeriodReturnsTypedEmptyDataWithoutOverwritingLastSnapshot()
    {
        using ExportTestEnvironment environment = new();
        using MemoryCache cache = new(new MemoryCacheOptions());
        SpiralAbyssStatisticsService store = new(environment.Context, cache);
        StatisticsController controller = new(store);
        int previous = SpiralAbyssScheduleId.GetForNow() - 1;
        Overview result = Assert.IsType<Response<Overview>>(Assert.IsType<JsonResult>(controller.Overview(true)).Value).Data!;
        Assert.Equal(previous, result.ScheduleId);
        Assert.Equal(0, result.RecordTotal);
        IActionResult[] rankings =
        [
            controller.AttendanceRate(true),
            controller.UtilizationRate(true),
            controller.HoldingRate(true),
            controller.AvatarCollocation(true),
            controller.WeaponCollocation(true),
            controller.Combination(true),
        ];
        foreach (IActionResult ranking in rankings)
        {
            JsonElement response = JsonSerializer.SerializeToElement(Assert.IsType<JsonResult>(ranking).Value);
            Assert.Equal(0, response.GetProperty("data").GetArrayLength());
        }

        Assert.Null(store.GetStatistics<Overview>(LegacyStatistics.Overview, previous));
        Overview published = new() { ScheduleId = previous, RecordTotal = 7 };
        store.SaveStatistics(previous, LegacyStatistics.Overview, published);
        Assert.Same(published, Assert.IsType<Response<Overview>>(Assert.IsType<JsonResult>(controller.Overview(true)).Value).Data);
    }

    [Fact]
    public void OldUploadsAdvancePaginationWithoutCountingInCurrentPeriod()
    {
        using ExportTestEnvironment environment = new();
        using MemoryCache cache = new(new MemoryCacheOptions());
        SpiralAbyssStatisticsService store = new(environment.Context, cache);
        StatisticsTracker tracker = new();
        tracker.Track(new() { PrimaryId = 1, UploadTime = DateTimeOffset.UtcNow.AddMonths(-2).ToUnixTimeSeconds(), Avatars = [] });
        Assert.Equal(1, tracker.LastId);
        tracker.Track(new() { PrimaryId = 2, UploadTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), Avatars = [] });
        Assert.Equal(1, tracker.CompleteTracking(store, ValueStopwatch.StartNew()).RecordTotal);
    }

    [Fact]
    public void EmptyPeriodPersistsZeroAverage()
    {
        AssertEmptyPeriod(mysql: false);
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public void EmptyPeriodPersistsZeroAverageOnMySql()
    {
        AssertEmptyPeriod(mysql: true);
    }

    [Fact]
    public void FailedSerializationPreservesLastPublishedOverview()
    {
        using ExportTestEnvironment environment = new();
        using MemoryCache cache = new(new MemoryCacheOptions());
        SpiralAbyssStatisticsService store = new(environment.Context, cache);
        Overview original = new() { ScheduleId = 42, RecordTotal = 2, TimeAverage = 1.5D };
        store.SaveStatistics(42, LegacyStatistics.Overview, original);

        Overview invalid = new() { ScheduleId = 42, TimeAverage = double.PositiveInfinity };
        Assert.Throws<ArgumentException>(() => store.SaveStatistics(42, LegacyStatistics.Overview, invalid));
        Assert.Same(original, store.GetStatistics<Overview>(LegacyStatistics.Overview, 42));
    }

    private static void AssertEmptyPeriod(bool mysql)
    {
        using ExportTestEnvironment environment = new(mysql: mysql);
        using MemoryCache cache = new(new MemoryCacheOptions());
        SpiralAbyssStatisticsService store = new(environment.Context, cache);
        Overview result = new StatisticsTracker().CompleteTracking(store, ValueStopwatch.StartNew());

        Assert.Equal(0, result.RecordTotal);
        Assert.Equal(0D, result.TimeAverage);
        environment.Context.ChangeTracker.Clear();
        using MemoryCache fresh = new(new MemoryCacheOptions());
        SpiralAbyssStatisticsService reader = new(environment.Context, fresh);
        Overview? persisted = reader.GetStatistics<Overview>(LegacyStatistics.Overview, result.ScheduleId);
        Assert.NotNull(persisted);
        Assert.Equal(0, persisted.RecordTotal);
        Assert.Equal(0D, persisted.TimeAverage);
        Assert.Equal(result.Timestamp, persisted.Timestamp);
    }
}
