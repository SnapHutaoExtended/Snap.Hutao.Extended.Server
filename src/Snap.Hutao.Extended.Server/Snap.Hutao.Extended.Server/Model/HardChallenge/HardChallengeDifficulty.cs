// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Extended.Server.Model.HardChallenge;

public sealed record HardChallengeDifficulty(int Difficulty, int PlayerCount, double AverageSeconds, int FastestSeconds);
