// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Extended.Server.Model.Context;
using Snap.Hutao.Extended.Server.Model.Entity.RoleCombat;
using Snap.Hutao.Extended.Server.Model.Legacy;
using Snap.Hutao.Extended.Server.Model.RoleCombat;

namespace Snap.Hutao.Extended.Server.Service.RoleCombat;

public sealed class RoleCombatService(AppDbContext database, IMemoryCache cache)
{
    public const string Working = "RoleCombatService.Working";

    public static string CacheKey(int scheduleId) => $"RoleCombatStatistics:{scheduleId}";

    public async Task<RoleCombatStatisticsItem> ReadAsync(bool last, CancellationToken token)
    {
        DateTimeOffset start = RoleCombatScheduleId.StartOfPeriod(DateTimeOffset.UtcNow);
        int scheduleId = RoleCombatScheduleId.GetForDateTimeOffset(start) - (last ? 1 : 0);
        string key = CacheKey(scheduleId);
        if (cache.TryGetValue(key, out RoleCombatStatisticsItem? cached) && cached is not null)
        {
            return cached;
        }

        if (last)
        {
            string? snapshot = await database.RoleCombatStatistics.AsNoTracking()
                .Where(s => s.ScheduleId == scheduleId)
                .OrderByDescending(s => s.PrimaryId)
                .Select(s => s.Data)
                .FirstOrDefaultAsync(token).ConfigureAwait(false);
            if (snapshot is not null && JsonSerializer.Deserialize<RoleCombatStatisticsItem>(snapshot) is { } previous)
            {
                cache.Set(key, previous, TimeSpan.FromHours(1));
                return previous;
            }

            start = start.AddMonths(-1);
        }

        RoleCombatStatisticsItem result = await AggregateAsync(start, token).ConfigureAwait(false);
        cache.Set(key, result, TimeSpan.FromMinutes(1));
        return result;
    }

    public async Task RunAsync()
    {
        if (cache.TryGetValue(Working, out _))
        {
            return;
        }

        try
        {
            cache.Set(Working, true);
            DateTimeOffset start = RoleCombatScheduleId.StartOfPeriod(DateTimeOffset.UtcNow);
            await SavePeriodAsync(start, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            cache.Remove(Working);
        }
    }

    public async Task SavePeriodAsync(DateTimeOffset start, CancellationToken token)
    {
        RoleCombatStatisticsItem item = await AggregateAsync(start, token).ConfigureAwait(false);
        RoleCombatStatistics? statistics = await database.RoleCombatStatistics
            .Where(s => s.ScheduleId == item.ScheduleId).OrderByDescending(s => s.PrimaryId)
            .FirstOrDefaultAsync(token).ConfigureAwait(false);
        if (statistics is null)
        {
            statistics = new() { ScheduleId = item.ScheduleId };
            database.RoleCombatStatistics.Add(statistics);
        }
        else if (item.RecordTotal == 0 && JsonSerializer.Deserialize<RoleCombatStatisticsItem>(statistics.Data) is { RecordTotal: > 0 })
        {
            return;
        }

        statistics.Data = JsonSerializer.Serialize(item);
        await database.SaveChangesAsync(token).ConfigureAwait(false);
        cache.Set(CacheKey(item.ScheduleId), item, TimeSpan.FromMinutes(1));
    }

    private async Task<RoleCombatStatisticsItem> AggregateAsync(DateTimeOffset start, CancellationToken token)
    {
        long lower = start.ToUnixTimeSeconds();
        long upper = start.AddMonths(1).ToUnixTimeSeconds();
        var records = database.RoleCombatRecords.AsNoTracking().Where(r => r.UploadTime >= lower && r.UploadTime < upper);
        int total = await records.Select(r => r.Uid).Distinct().CountAsync(token).ConfigureAwait(false);
        RoleCombatStatisticsItem result = new()
        {
            ScheduleId = RoleCombatScheduleId.GetForDateTimeOffset(start),
            RecordTotal = total,
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        };

        if (total > 0)
        {
            var counts = await records.SelectMany(r => r.Avatars, (record, avatar) => new { record.Uid, avatar.AvatarId })
                .Distinct()
                .GroupBy(row => row.AvatarId)
                .Select(group => new { AvatarId = group.Key, Count = group.Count() })
                .OrderByDescending(row => row.Count).ThenBy(row => row.AvatarId)
                .ToListAsync(token).ConfigureAwait(false);
            result.BackupAvatarRates = counts.Select(row => new ItemRate<uint, double>(row.AvatarId, row.Count / (double)total)).ToList();
        }

        return result;
    }
}
