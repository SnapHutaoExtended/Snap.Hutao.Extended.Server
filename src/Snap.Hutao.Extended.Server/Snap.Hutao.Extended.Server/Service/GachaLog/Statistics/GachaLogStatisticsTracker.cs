// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Extended.Server.Extension;
using Snap.Hutao.Extended.Server.Model.Context;
using Snap.Hutao.Extended.Server.Model.Entity.GachaLog;
using Snap.Hutao.Extended.Server.Model.GachaLog;
using Snap.Hutao.Extended.Server.Model.Metadata;
using Snap.Hutao.Extended.Server.Service.Legacy.Primitive;
using System.Runtime.InteropServices;

namespace Snap.Hutao.Extended.Server.Service.GachaLog.Statistics;

public sealed class GachaLogStatisticsTracker
{
    private readonly Map<int, int> idQualityMap;
    private readonly GachaEventInfo? currentAvatarEvent1;
    private readonly GachaEventInfo? currentAvatarEvent2;
    private readonly GachaEventInfo? currentWeaponEvent;
    private readonly GachaEventInfo? currentChronicled;
    private readonly FrozenSet<int>? currentAvatarEvent1Star5Ids;
    private readonly FrozenSet<int>? currentAvatarEvent2Star5Ids;
    private readonly FrozenSet<int>? currentWeaponEventStar5Ids;
    private readonly FrozenSet<int>? currentChronicledStar5Ids;

    private readonly HashSet<string> invalidGachaUids = [];

    // itemId -> count
    private readonly Map<int, long> currentAvatarEvent1Counter = [];
    private readonly Map<int, long> currentAvatarEvent2Counter = [];
    private readonly Map<int, long> currentWeaponEventCounter = [];
    private readonly Map<int, long> currentChronicledCounter = [];

    // pulls -> count
    private readonly PityDistribution avatar = new(90);
    private readonly PityDistribution weapon = new(80);
    private readonly PityDistribution chronicled = new(90);
    private readonly PityDistribution standard = new(90);
    private readonly PityDistribution beyondStandard = new(90);
    private readonly PityDistribution beyondEvent = new(90);
    private long totalMixedPullsCounter;

    public GachaLogStatisticsTracker(Map<int, int> idQualityMap, GachaEventBundle bundle)
    {
        this.idQualityMap = idQualityMap;
        currentAvatarEvent1 = bundle.AvatarEvent1;
        currentAvatarEvent2 = bundle.AvatarEvent2;
        currentWeaponEvent = bundle.WeaponEvent;
        currentChronicled = bundle.Chronicled;

        currentAvatarEvent1Star5Ids = currentAvatarEvent1?.GetUpOrangeItems().ToFrozenSet();
        currentAvatarEvent2Star5Ids = currentAvatarEvent2?.GetUpOrangeItems().ToFrozenSet();
        currentWeaponEventStar5Ids = currentWeaponEvent?.GetUpOrangeItems().ToFrozenSet();
        currentChronicledStar5Ids = currentChronicled?.GetUpOrangeItems().ToFrozenSet();
    }

    /// <summary>
    /// 当前处理的 Uid
    /// </summary>
    public string Uid { get; set; } = string.Empty;

    /// <summary>
    /// 追踪记录
    /// </summary>
    /// <param name="gachaItems">祈愿记录</param>
    public void Track(List<EntityGachaItem> gachaItems)
    {
        avatar.StartHistory();
        weapon.StartHistory();
        chronicled.StartHistory();
        standard.StartHistory();
        beyondStandard.StartHistory();
        beyondEvent.StartHistory();

        foreach (ref readonly EntityGachaItem item in CollectionsMarshal.AsSpan(gachaItems))
        {
            ++totalMixedPullsCounter;
            PityDistribution? pool = item.QueryType switch
            {
                GachaConfigType.ActivityAvatar or GachaConfigType.SpeicalActivityAvatar => avatar,
                GachaConfigType.ActivityWeapon => weapon,
                GachaConfigType.ActivityCity => chronicled,
                GachaConfigType.Standard => standard,
                GachaConfigType.UGCStandard => beyondStandard,
                GachaConfigType.UGCAvatarEventWish or GachaConfigType.UGCActivityAvatarMaleOne or GachaConfigType.UGCActivityAvatarMaleTwo
                    or GachaConfigType.UGCActivityAvatarFemaleOne or GachaConfigType.UGCActivityAvatarFemaleTwo => beyondEvent,
                _ => null,
            };
            if (pool is null)
            {
                continue;
            }

            idQualityMap.TryGetValue(item.ItemId, out int quality);
            if (!pool.Track(quality))
            {
                invalidGachaUids.Add(Uid);
            }

            // An incomplete first interval still contains valid banner pulls.
            if (quality is 3 or 4 or 5)
            {
                TryIncreaseCurrentWishItemCounter(item, quality);
            }
        }
    }

    public GachaEventStatistics CompleteTracking(AppDbContext appDbContext, IMemoryCache memoryCache)
    {
        if (invalidGachaUids.Count != 0)
        {
            appDbContext.InvalidGachaUids.AddRangeAndSave(invalidGachaUids.Select(uid => new InvalidGachaUid() { Uid = uid }));

            return new()
            {
                Status = GachaEventStatisticsStatus.InvalidItemDetected,
                InvalidUids = invalidGachaUids,
                PullsEnumerated = totalMixedPullsCounter,
            };
        }

        GachaEventStatistics statistics = new()
        {
            Status = GachaEventStatisticsStatus.Ok,
            AvatarEvent = currentAvatarEvent1Counter.Select(kvp => new ItemCount() { Item = kvp.Key, Count = kvp.Value }).ToList(),
            AvatarEvent2 = currentAvatarEvent2Counter.Select(kvp => new ItemCount() { Item = kvp.Key, Count = kvp.Value }).ToList(),
            WeaponEvent = currentWeaponEventCounter.Select(kvp => new ItemCount() { Item = kvp.Key, Count = kvp.Value }).ToList(),
            Chronicled = currentChronicledCounter.Select(kvp => new ItemCount() { Item = kvp.Key, Count = kvp.Value }).ToList(),
            PullsEnumerated = totalMixedPullsCounter,
        };

        Dictionary<string, object> snapshots = new()
        {
            [GachaStatistics.AvaterEventGachaDistribution] = avatar.Snapshot(),
            [GachaStatistics.WeaponEventGachaDistribution] = weapon.Snapshot(),
            [GachaStatistics.ChronicledGachaDistribution] = chronicled.Snapshot(),
            [GachaStatistics.StandardGachaDistribution] = standard.Snapshot(),
            [GachaStatistics.BeyondStandardGachaDistribution] = beyondStandard.Snapshot(),
            [GachaStatistics.BeyondEventGachaDistribution] = beyondEvent.Snapshot(),
            [GachaStatistics.GachaEventStatistics] = statistics,
        };

        Dictionary<string, GachaStatistics> existing = appDbContext.GachaStatistics.ToDictionary(s => s.Name);
        foreach ((string name, object data) in snapshots)
        {
            if (!existing.TryGetValue(name, out GachaStatistics? row))
            {
                row = GachaStatistics.CreateWithName(name);
                appDbContext.GachaStatistics.Add(row);
            }

            row.Data = JsonSerializer.Serialize(data);
        }

        appDbContext.SaveChanges();
        foreach ((string name, object data) in snapshots)
        {
            memoryCache.Set(name, data);
        }

        return statistics;
    }

    private static bool ImpossiblePresence(FrozenSet<int> upStar5Items, EntityGachaItem item, int quality)
    {
        // TODO: Handle quality 4
        if (quality is not 5 || upStar5Items.Count == 0)
        {
            return false;
        }

        if (upStar5Items.Contains(item.ItemId))
        {
            return false;
        }

        if (SpecializedGachaLogItems.IsStandardWishItem(item))
        {
            return false;
        }

        return true;
    }

    private void TryIncreaseCurrentWishItemCounter(EntityGachaItem item, int quality)
    {
        if (currentAvatarEvent1 is not null && currentAvatarEvent1.ItemInThisEvent(item))
        {
            currentAvatarEvent1Counter.IncreaseOne(item.ItemId);

            if (ImpossiblePresence(currentAvatarEvent1Star5Ids!, item, quality))
            {
                invalidGachaUids.Add(Uid);
            }
        }
        else if (currentAvatarEvent2 is not null && currentAvatarEvent2.ItemInThisEvent(item))
        {
            currentAvatarEvent2Counter.IncreaseOne(item.ItemId);

            if (ImpossiblePresence(currentAvatarEvent2Star5Ids!, item, quality))
            {
                invalidGachaUids.Add(Uid);
            }
        }
        else if (currentWeaponEvent is not null && currentWeaponEvent.ItemInThisEvent(item))
        {
            currentWeaponEventCounter.IncreaseOne(item.ItemId);

            if (ImpossiblePresence(currentWeaponEventStar5Ids!, item, quality))
            {
                invalidGachaUids.Add(Uid);
            }
        }
        else if (currentChronicled is not null && currentChronicled.ItemInThisEvent(item))
        {
            currentChronicledCounter.IncreaseOne(item.ItemId);

            if (ImpossiblePresence(currentChronicledStar5Ids!, item, quality))
            {
                invalidGachaUids.Add(Uid);
            }
        }
    }
}