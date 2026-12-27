// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Extended.Server.Model.Context;
using Snap.Hutao.Extended.Server.Model.Entity.HardChallenge;
using Snap.Hutao.Extended.Server.Model.HardChallenge;
using Snap.Hutao.Extended.Server.Model.Legacy;
using Snap.Hutao.Extended.Server.Option;
using System.Security.Cryptography;

namespace Snap.Hutao.Extended.Server.Service.HardChallenge;

public sealed class HardChallengeService(AppDbContext database, AppOptions options, IMemoryCache cache, ILogger<HardChallengeService> logger)
{
    private static readonly SemaphoreSlim[] Writers = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    public async Task<uint> GetScheduleIdAsync(bool last, CancellationToken token)
    {
        string directory = string.IsNullOrWhiteSpace(options.MetadataSnapshotDirectory) ? "Snap.Metadata" : options.MetadataSnapshotDirectory;
        string path = Path.Combine(directory, "Genshin", "CHS", "HardChallengeSchedule.json");
        if (!cache.TryGetValue(path, out HardChallengeSchedule[]? periods) || periods is null)
        {
            try
            {
                await using FileStream stream = File.OpenRead(path);
                HardChallengeSchedule[] data = await JsonSerializer.DeserializeAsync<HardChallengeSchedule[]>(stream, cancellationToken: token).ConfigureAwait(false) ?? [];
                periods = data.Where(period => period.Id > 0 && period.Begin < period.End).OrderByDescending(period => period.Begin).ToArray();
                cache.Set(path, periods, TimeSpan.FromMinutes(5));
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("Hard challenge schedules unavailable ({Failure})", ex.GetType().Name);
                return 0;
            }
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        HardChallengeSchedule? current = periods.FirstOrDefault(period => period.Begin <= now && now <= period.End);
        if (!last)
        {
            return current?.Id ?? 0;
        }

        return periods.FirstOrDefault(period => period.End <= (current?.Begin ?? now))?.Id ?? 0;
    }

    public async Task SaveAsync(HardChallengeSubmission submission, CancellationToken token)
    {
        string input = $"hutao:hard-challenge:v1:{submission.ScheduleId}:{submission.Uid}";
        string key = Convert.ToHexString(HMACSHA256.HashData(options.GetJwtSecurityKey().Key, Encoding.UTF8.GetBytes(input)));
        SemaphoreSlim gate = Writers[Convert.ToInt32(key[..2], 16) % Writers.Length];
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            List<HardChallengeRecord> previous = await database.HardChallengeRecords
                .Where(row => row.ScheduleId == submission.ScheduleId && row.PlayerKey == key)
                .ToListAsync(token).ConfigureAwait(false);
            Update(submission.SinglePlayer, false);
            Update(submission.MultiPlayer, true);
            await database.SaveChangesAsync(token).ConfigureAwait(false);
            cache.Remove(CacheKey(submission.ScheduleId));

            void Update(HardChallengeEntry? entry, bool multiplayer)
            {
                if (entry is null)
                {
                    return;
                }

                HardChallengeRecord? row = previous.SingleOrDefault(r => r.Multiplayer == multiplayer);
                if (row is null)
                {
                    row = new() { ScheduleId = submission.ScheduleId, PlayerKey = key, Multiplayer = multiplayer };
                    database.HardChallengeRecords.Add(row);
                }

                row.Difficulty = entry.Difficulty;
                row.Seconds = entry.Seconds;
                row.AvatarIds = JsonSerializer.Serialize(entry.AvatarIds.Distinct().Order());
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<HardChallengeStatistics> ReadAsync(uint scheduleId, CancellationToken token)
    {
        string key = CacheKey(scheduleId);
        if (cache.TryGetValue(key, out HardChallengeStatistics? result) && result is not null)
        {
            return result;
        }

        List<HardChallengeRecord> records = await database.HardChallengeRecords
            .AsNoTracking().Where(row => row.ScheduleId == scheduleId).ToListAsync(token).ConfigureAwait(false);
        result = new(scheduleId, records.Select(row => row.PlayerKey).Distinct().Count(),
            Aggregate(records.Where(row => !row.Multiplayer).ToArray()), Aggregate(records.Where(row => row.Multiplayer).ToArray()));
        cache.Set(key, result, TimeSpan.FromMinutes(1));
        return result;
    }

    private static string CacheKey(uint id) => $"HardChallengeStatistics:{id}";

    private static HardChallengeMode Aggregate(HardChallengeRecord[] rows)
    {
        List<HardChallengeDifficulty> difficulties = rows.GroupBy(row => row.Difficulty)
            .OrderByDescending(group => group.Key)
            .Select(group => new HardChallengeDifficulty(group.Key, group.Count(), Math.Round(group.Average(row => row.Seconds), 1), group.Min(row => row.Seconds)))
            .ToList();
        List<ItemRate<uint, double>> rates = rows
            .SelectMany(row => (JsonSerializer.Deserialize<uint[]>(row.AvatarIds) ?? []).Distinct())
            .GroupBy(id => id)
            .Select(group => new ItemRate<uint, double>(group.Key, group.Count() / (double)rows.Length))
            .OrderByDescending(rate => rate.Rate).ThenBy(rate => rate.Item).ToList();
        return new(rows.Length, difficulties, rates);
    }
}
