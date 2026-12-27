// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Extended.Server.Model.Entity.HardChallenge;

[Table("hard_challenge_records")]
[PrimaryKey(nameof(ScheduleId), nameof(PlayerKey), nameof(Multiplayer))]
public sealed class HardChallengeRecord
{
    public uint ScheduleId { get; set; }

    [StringLength(64)]
    public string PlayerKey { get; set; } = default!;

    public bool Multiplayer { get; set; }

    public int Difficulty { get; set; }

    public int Seconds { get; set; }

    [StringLength(128)]
    public string AvatarIds { get; set; } = default!;
}
