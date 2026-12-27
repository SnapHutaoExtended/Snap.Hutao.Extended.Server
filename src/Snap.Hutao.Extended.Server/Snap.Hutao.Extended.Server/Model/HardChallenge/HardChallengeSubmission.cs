// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Extended.Server.Model.HardChallenge;

public sealed record HardChallengeSubmission(uint ScheduleId, string Uid, HardChallengeEntry? SinglePlayer, HardChallengeEntry? MultiPlayer)
{
    public bool Validate()
    {
        return Uid is { Length: 9 or 10 } && Uid.All(char.IsAsciiDigit)
            && (SinglePlayer is not null || MultiPlayer is not null)
            && SinglePlayer?.Validate() != false && MultiPlayer?.Validate() != false;
    }
}
