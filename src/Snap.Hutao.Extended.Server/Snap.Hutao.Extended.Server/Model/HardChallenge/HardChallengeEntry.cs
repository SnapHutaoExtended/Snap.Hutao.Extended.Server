// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Extended.Server.Model.HardChallenge;

public sealed record HardChallengeEntry(int Difficulty, int Seconds, uint[] AvatarIds)
{
    public bool Validate()
    {
        return Difficulty is >= 1 and <= 6
            && Seconds is > 0 and <= 3600
            && AvatarIds is { Length: >= 1 and <= 12 }
            && AvatarIds.All(id => id is >= 10000001 and <= 19999999);
    }
}
