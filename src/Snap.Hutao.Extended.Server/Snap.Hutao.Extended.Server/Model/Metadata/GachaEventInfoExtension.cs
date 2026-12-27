// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Extended.Server.Model.Entity.GachaLog;

namespace Snap.Hutao.Extended.Server.Model.Metadata;

public static class GachaEventInfoExtension
{
    public static IEnumerable<int> GetUpOrangeItems(this GachaEventInfo info)
    {
        uint[] items = JsonSerializer.Deserialize<uint[]>(info.UpOrangeList) ?? [];
        return items
            .Where(v => v is not 0U)
            .Select(v => (int)v);
    }

    public static bool ItemInThisEvent(this GachaEventInfo info, EntityGachaItem item)
    {
        DateTime time = item.Time.ToOffset(TimeSpan.FromHours(8)).DateTime;
        return item.GachaType == info.Type && time >= info.From && time <= info.To;
    }
}
