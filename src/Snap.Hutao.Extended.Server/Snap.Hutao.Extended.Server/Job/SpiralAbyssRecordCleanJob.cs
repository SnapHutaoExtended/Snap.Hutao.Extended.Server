// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Quartz;
using Sentry;
using Snap.Hutao.Extended.Server.Model.Context;
using Snap.Hutao.Extended.Server.Service.Legacy;

namespace Snap.Hutao.Extended.Server.Job;

[DisallowConcurrentExecution]
public sealed class SpiralAbyssRecordCleanJob(AppDbContext database, StatisticsService statistics, IMemoryCache cache) : IJob
{
    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        SentryId id = SentrySdk.CaptureCheckIn(nameof(SpiralAbyssRecordCleanJob), CheckInStatus.InProgress);
        try
        {
            await ArchiveAsync(DateTimeOffset.UtcNow, cancellationToken).ConfigureAwait(false);
            SentrySdk.CaptureCheckIn(nameof(SpiralAbyssRecordCleanJob), CheckInStatus.Ok, id);
        }
        catch
        {
            SentrySdk.CaptureCheckIn(nameof(SpiralAbyssRecordCleanJob), CheckInStatus.Error, id);
            throw;
        }
    }

    internal async Task ArchiveAsync(DateTimeOffset now, CancellationToken token)
    {
        await StatisticsService.RefreshLock.WaitAsync(token).ConfigureAwait(false);
        try
        {
            cache.Set(StatisticsService.Working, true);
            DateTimeOffset start = SpiralAbyssScheduleId.StartOfPeriod(now);
            int previous = SpiralAbyssScheduleId.GetForDateTimeOffset(start.AddDays(-1));
            await statistics.SavePeriodAsync(previous, true).ConfigureAwait(false);
            long cutoff = start.ToUnixTimeSeconds();
            var obsolete = database.Records.Where(row => row.UploadTime < cutoff);
            var oldAbysses = database.SpiralAbysses.Where(row => obsolete.Any(record => record.PrimaryId == row.RecordId));
            await using var transaction = await database.Database.BeginTransactionAsync(token).ConfigureAwait(false);
            await database.DamageRanks.Where(row => oldAbysses.Any(item => item.PrimaryId == row.SpiralAbyssId))
                .ExecuteDeleteAsync(token).ConfigureAwait(false);
            await database.TakeDamageRanks.Where(row => oldAbysses.Any(item => item.PrimaryId == row.SpiralAbyssId))
                .ExecuteDeleteAsync(token).ConfigureAwait(false);
            await database.SpiralAbyssFloors.Where(row => oldAbysses.Any(item => item.PrimaryId == row.SpiralAbyssId))
                .ExecuteDeleteAsync(token).ConfigureAwait(false);
            await oldAbysses.ExecuteDeleteAsync(token).ConfigureAwait(false);
            await database.Avatars.Where(row => obsolete.Any(item => item.PrimaryId == row.RecordId))
                .ExecuteDeleteAsync(token).ConfigureAwait(false);
            await obsolete.ExecuteDeleteAsync(token).ConfigureAwait(false);
            await transaction.CommitAsync(token).ConfigureAwait(false);
        }
        finally
        {
            cache.Remove(StatisticsService.Working);
            StatisticsService.RefreshLock.Release();
        }
    }
}
