// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Quartz;
using Sentry;
using Snap.Hutao.Extended.Server.Model.Context;
using Snap.Hutao.Extended.Server.Service.RoleCombat;

namespace Snap.Hutao.Extended.Server.Job;

public sealed class RoleCombatRecordCleanJob : IJob
{
    private readonly AppDbContext appDbContext;
    private readonly IMemoryCache memoryCache;
    private readonly RoleCombatService statistics;

    public RoleCombatRecordCleanJob(IServiceProvider serviceProvider)
    {
        memoryCache = serviceProvider.GetRequiredService<IMemoryCache>();
        statistics = serviceProvider.GetRequiredService<RoleCombatService>();
        appDbContext = serviceProvider.GetRequiredService<AppDbContext>();
    }

    /// <inheritdoc/>
    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        SentryId id = SentrySdk.CaptureCheckIn("RoleCombatRecordCleanJob", CheckInStatus.InProgress);
        try
        {
            try
            {
                memoryCache.Set(RoleCombatService.Working, true);

                DateTimeOffset start = RoleCombatScheduleId.StartOfPeriod(DateTimeOffset.UtcNow);
                await statistics.SavePeriodAsync(start.AddMonths(-1), cancellationToken).ConfigureAwait(false);
                long cutoff = start.ToUnixTimeSeconds();
                var obsolete = appDbContext.RoleCombatRecords.Where(r => r.UploadTime < cutoff);
                await using var transaction = await appDbContext.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                await appDbContext.RoleCombatAvatars.Where(a => obsolete.Any(r => r.PrimaryId == a.RecordId))
                    .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
                await obsolete.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

                // await discordService.ReportRoleCombatCleanResultAsync(result).ConfigureAwait(false);
            }
            finally
            {
                memoryCache.Remove(RoleCombatService.Working);
            }

            SentrySdk.CaptureCheckIn("RoleCombatRecordCleanJob", CheckInStatus.Ok, id);
        }
        catch
        {
            SentrySdk.CaptureCheckIn("RoleCombatRecordCleanJob", CheckInStatus.Error, id);
            throw;
        }
    }
}