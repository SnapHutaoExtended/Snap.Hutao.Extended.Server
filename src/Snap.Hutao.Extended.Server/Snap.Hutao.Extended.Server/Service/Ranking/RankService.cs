// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Extended.Server.Model.Context;
using Snap.Hutao.Extended.Server.Model.Legacy;
using Snap.Hutao.Extended.Server.Service.Legacy;

namespace Snap.Hutao.Extended.Server.Service.Ranking;

public sealed class RankService(AppDbContext database) : IRankService
{
    public async Task<Rank> RetrieveRankAsync(string uid)
    {
        // Use the committed rows so a repeated submission, changed avatar or cache restart cannot leave stale ranks.
        long cutoff = SpiralAbyssScheduleId.StartOfPeriod(DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        var damage = database.DamageRanks.AsNoTracking()
            .Where(row => row.SpiralAbyss.Record.UploadTime >= cutoff)
            .Select(row => new Entry { Avatar = row.AvatarId, Value = row.Value, Uid = row.Uid });
        RankValue? dealt = await ReadAsync(damage, uid).ConfigureAwait(false);
        if (dealt is null)
        {
            return new(null, null);
        }

        var taken = database.TakeDamageRanks.AsNoTracking()
            .Where(row => row.SpiralAbyss.Record.UploadTime >= cutoff)
            .Select(row => new Entry { Avatar = row.AvatarId, Value = row.Value, Uid = row.Uid });
        return new(dealt, await ReadAsync(taken, uid).ConfigureAwait(false));
    }

    private static async Task<RankValue?> ReadAsync(IQueryable<Entry> entries, string uid)
    {
        var position = await entries.Where(entry => entry.Uid == uid)
            .Select(entry => new
            {
                entry.Avatar,
                entry.Value,
                Overall = entries.Count(),
                Below = entries.Count(other => other.Value <= entry.Value),
                ByAvatar = entries.Count(other => other.Avatar == entry.Avatar),
                BelowByAvatar = entries.Count(other => other.Avatar == entry.Avatar && other.Value <= entry.Value),
            }).SingleOrDefaultAsync().ConfigureAwait(false);
        return position is null ? null : new RankValue(
            position.Avatar,
            position.Value,
            (double)position.Below / position.Overall,
            (double)position.BelowByAvatar / position.ByAvatar);
    }

    private sealed class Entry
    {
        public required string Uid { get; init; }

        public int Avatar { get; init; }

        public int Value { get; init; }
    }
}
