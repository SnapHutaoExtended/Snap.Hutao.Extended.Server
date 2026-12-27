// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Extended.Server.Model.GachaLog;

public sealed class GachaEventStatistics
{
    public GachaEventStatisticsStatus Status { get; set; }

    public List<ItemCount> AvatarEvent { get; set; } = [];

    public List<ItemCount> AvatarEvent2 { get; set; } = [];

    public List<ItemCount> WeaponEvent { get; set; } = [];

    public List<ItemCount> Chronicled { get; set; } = [];

    public HashSet<string> InvalidUids { get; set; } = default!;

    public long PullsEnumerated { get; set; }
}