// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Extended.Server.Model.HardChallenge;

public sealed record HardChallengeStatistics(uint ScheduleId, int RecordTotal, HardChallengeMode SinglePlayer, HardChallengeMode MultiPlayer);
