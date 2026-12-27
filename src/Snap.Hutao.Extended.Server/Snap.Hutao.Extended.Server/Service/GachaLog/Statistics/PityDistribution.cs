// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Extended.Server.Extension;
using Snap.Hutao.Extended.Server.Model.GachaLog;
using Snap.Hutao.Extended.Server.Service.Legacy.Primitive;

namespace Snap.Hutao.Extended.Server.Service.GachaLog.Statistics;

internal sealed class PityDistribution(int limit)
{
    private readonly Map<int, long> counts = [];
    private long total;
    private int? distance;

    public void StartHistory()
    {
        distance = null;
    }

    public bool Track(int quality)
    {
        if (quality is < 3 or > 5)
        {
            // A gap of unknown rarity makes the next interval unreliable.
            StartHistory();
            return true;
        }

        if (distance is int previous)
        {
            distance = previous + 1;
            ++total;
            if (quality == 5)
            {
                if (distance > limit)
                {
                    return false;
                }

                counts.IncreaseOne(distance.Value);
            }
        }

        if (quality == 5)
        {
            distance = 0;
        }

        return true;
    }

    public GachaDistribution Snapshot()
    {
        return new()
        {
            TotalValidPulls = total,
            Distribution = counts.OrderBy(entry => entry.Key)
                .Select(entry => new PullCount { Pull = entry.Key, Count = entry.Value }).ToList(),
        };
    }
}
