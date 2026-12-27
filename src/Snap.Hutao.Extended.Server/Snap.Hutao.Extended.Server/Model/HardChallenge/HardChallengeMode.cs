// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Extended.Server.Model.HardChallenge;

public sealed record HardChallengeMode(int PlayerCount, List<HardChallengeDifficulty> Difficulties, List<Legacy.ItemRate<uint, double>> AvatarRates);
