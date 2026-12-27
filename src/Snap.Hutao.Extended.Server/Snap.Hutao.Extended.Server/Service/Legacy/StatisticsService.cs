// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Extended.Server.Core;
using Snap.Hutao.Extended.Server.Model.Context;
using Snap.Hutao.Extended.Server.Model.Entity.SpiralAbyss;
using Snap.Hutao.Extended.Server.Model.Legacy;
using System.Runtime.InteropServices;

namespace Snap.Hutao.Extended.Server.Service.Legacy;

// Transient
public sealed class StatisticsService
{
    /// <summary>
    /// 统计服务正在工作
    /// </summary>
    public const string Working = "StatisticsService.Working";
    internal const int Partition = 512;

    internal static readonly SemaphoreSlim RefreshLock = new(1, 1);

    // Compile queries that used multiple times to increase performance
    private static readonly Func<AppDbContext, long, IEnumerable<EntityRecord>> PartitionQuery = EF.CompileQuery((AppDbContext context, long lastId) =>
        context.Records.AsNoTracking().OrderBy(r => r.PrimaryId).Where(r => r.PrimaryId > lastId).Take(Partition));

    private static readonly Func<AppDbContext, long, IEnumerable<EntityAvatar>> AvatarQuery = EF.CompileQuery((AppDbContext context, long recordId) =>
        context.Avatars.AsNoTracking().Where(a => a.RecordId == recordId));

    private static readonly Func<AppDbContext, long, EntitySpiralAbyss?> SpiralAbyssQuery = EF.CompileQuery((AppDbContext context, long recordId) =>
        context.SpiralAbysses.AsNoTracking().SingleOrDefault(s => s.RecordId == recordId));

    private static readonly Func<AppDbContext, long, IEnumerable<EntityFloor>> FloorQuery = EF.CompileQuery((AppDbContext context, long spiralAbyssId) =>
        context.SpiralAbyssFloors.AsNoTracking().Where(f => f.SpiralAbyssId == spiralAbyssId));

    private readonly SpiralAbyssStatisticsService spiralAbyssStatisticsService;
    private readonly ILogger<StatisticsService> logger;

    private readonly AppDbContext appDbContext;
    private readonly IMemoryCache memoryCache;

    public StatisticsService(IServiceProvider serviceProvider)
    {
        spiralAbyssStatisticsService = serviceProvider.GetRequiredService<SpiralAbyssStatisticsService>();
        logger = serviceProvider.GetRequiredService<ILogger<StatisticsService>>();

        appDbContext = serviceProvider.GetRequiredService<AppDbContext>();
        memoryCache = serviceProvider.GetRequiredService<IMemoryCache>();
    }

    public async Task RunAsync()
    {
        if (!await RefreshLock.WaitAsync(0).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            memoryCache.Set(Working, true);
            await SavePeriodAsync(SpiralAbyssScheduleId.GetForNow(), false).ConfigureAwait(false);
        }
        finally
        {
            memoryCache.Remove(Working);
            RefreshLock.Release();
        }
    }

    internal async Task SavePeriodAsync(int scheduleId, bool preservePrevious)
    {
        StatisticsTracker tracker = new(scheduleId);
        ValueStopwatch stopwatch = ValueStopwatch.StartNew();
        await Task.Run(() => RunCore(tracker)).ConfigureAwait(false);
        if (preservePrevious && spiralAbyssStatisticsService.GetStatistics<Overview>(LegacyStatistics.Overview, scheduleId) is { } previous
            && tracker.Count < previous.RecordTotal)
        {
            // A prior cleanup or a new upload may already have removed rows belonging to the previous period.
            return;
        }

        tracker.CompleteTracking(spiralAbyssStatisticsService, stopwatch);
    }

    private void RunCore(StatisticsTracker tracker)
    {
        int count = 0;
        while (true)
        {
            logger.LogInformation("StatisticsService: Processing {Count} records", count += Partition);

            List<EntityRecord> partialRecords = PartitionQuery(appDbContext, tracker.LastId).ToList();
            foreach (ref EntityRecord record in CollectionsMarshal.AsSpan(partialRecords))
            {
                record.Avatars = AvatarQuery(appDbContext, record.PrimaryId).ToList();
                record.SpiralAbyss = SpiralAbyssQuery(appDbContext, record.PrimaryId);

                if (record.SpiralAbyss != null)
                {
                    record.SpiralAbyss.Floors = FloorQuery(appDbContext, record.SpiralAbyss.PrimaryId).ToList();
                }

                tracker.Track(record);
            }

            if (partialRecords.Count < Partition)
            {
                break;
            }
        }
    }
}