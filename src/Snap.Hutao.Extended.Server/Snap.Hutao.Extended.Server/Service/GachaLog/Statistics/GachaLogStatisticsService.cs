// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Extended.Server.Model.Context;
using Snap.Hutao.Extended.Server.Model.Entity.GachaLog;
using Snap.Hutao.Extended.Server.Model.GachaLog;
using Snap.Hutao.Extended.Server.Model.Metadata;
using Snap.Hutao.Extended.Server.Service.Legacy.Primitive;
using System.Runtime.InteropServices;

namespace Snap.Hutao.Extended.Server.Service.GachaLog.Statistics;

// Transient
public sealed class GachaLogStatisticsService
{
    public const string Working = "GachaLogStatisticsService.Working";

    // Compile queries that used multiple times to increase performance
    private static readonly Func<AppDbContext, IEnumerable<string>> UidsQuery = EF.CompileQuery((AppDbContext context) =>
        context.GachaItems.AsNoTracking().Where(g => g.IsTrusted).Select(g => g.Uid).Distinct());

    // .AsQueryable() make sure the compiler use the correct overload.
    private static readonly Func<AppDbContext, string, IEnumerable<EntityGachaItem>> GachaItemsQuery = EF.CompileQuery((AppDbContext context, string uid) =>
        context.GachaItems.AsNoTracking().Where(g => g.IsTrusted && g.Uid == uid).OrderBy(g => g.Id).AsQueryable());

    private readonly AppDbContext appDbContext;
    private readonly MetadataDbContext metadataDbContext;
    private readonly IMemoryCache memoryCache;

    public GachaLogStatisticsService(IServiceProvider serviceProvider)
    {
        appDbContext = serviceProvider.GetRequiredService<AppDbContext>();
        metadataDbContext = serviceProvider.GetRequiredService<MetadataDbContext>();
        memoryCache = serviceProvider.GetRequiredService<IMemoryCache>();
    }

    public async Task RunAsync()
    {
        if (memoryCache.TryGetValue(Working, out _))
        {
            return;
        }

        try
        {
            memoryCache.Set(Working, true);
            Map<int, int> idQualityMap = await GetIdQualityMapAsync();
            GachaEventBundle bundle = await GetCurrentGachaEventAsync();

            if (idQualityMap.Count == 0)
            {
                return;
            }

            GachaLogStatisticsTracker tracker = new(idQualityMap, bundle);

            await Task.Run(() => RunCore(tracker)).ConfigureAwait(false);
            GachaEventStatistics statistics = tracker.CompleteTracking(appDbContext, memoryCache);
            if (statistics.Status == GachaEventStatisticsStatus.InvalidItemDetected)
            {
                // The first pass persisted the rejected UIDs. Publish only clean aggregates.
                GachaLogStatisticsTracker clean = new(idQualityMap, bundle);
                RunCore(clean);
                clean.CompleteTracking(appDbContext, memoryCache);
            }
        }
        finally
        {
            memoryCache.Remove(Working);
        }
    }

    private async Task<Map<int, int>> GetIdQualityMapAsync()
    {
        List<KnownItem> knownItems = await metadataDbContext.KnownItems.AsNoTracking().ToListAsync().ConfigureAwait(false);
        Map<int, int> qualities = new(knownItems.ToDictionary(x => (int)x.Id, x => (int)x.Quality));
        var beyond = await metadataDbContext.BeyondItems.AsNoTracking()
            .Where(item => item.Locale == "CHS")
            .Select(item => new { item.Id, item.RankLevel })
            .ToListAsync().ConfigureAwait(false);
        foreach (var item in beyond)
        {
            qualities.TryAdd((int)item.Id, (int)item.RankLevel);
        }

        return qualities;
    }

    private async Task<GachaEventBundle> GetCurrentGachaEventAsync()
    {
        DateTime now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).DateTime;
        List<GachaEventInfo> events = await metadataDbContext.GachaEvents.AsNoTracking()
            .Where(g => g.From <= now && g.To >= now)
            .OrderByDescending(g => g.Locale == "CHS")
            .ThenByDescending(g => g.From)
            .ThenByDescending(g => g.Order)
            .ThenBy(g => g.Locale)
            .ToListAsync().ConfigureAwait(false);

        return new()
        {
            AvatarEvent1 = events.FirstOrDefault(g => g.Type == GachaConfigType.ActivityAvatar),
            AvatarEvent2 = events.FirstOrDefault(g => g.Type == GachaConfigType.SpeicalActivityAvatar),
            WeaponEvent = events.FirstOrDefault(g => g.Type == GachaConfigType.ActivityWeapon),
            Chronicled = events.FirstOrDefault(g => g.Type == GachaConfigType.ActivityCity),
        };
    }

    private void RunCore(GachaLogStatisticsTracker tracker)
    {
        List<string> uids = UidsQuery(appDbContext).ToList();
        HashSet<string> invalidUids = [.. appDbContext.InvalidGachaUids.Select(i => i.Uid)];
        foreach (ref string uid in CollectionsMarshal.AsSpan(uids))
        {
            if (invalidUids.Contains(uid))
            {
                continue;
            }

            tracker.Uid = uid;

            // 按 Id 递增
            List<EntityGachaItem> gachaItems = GachaItemsQuery(appDbContext, uid).ToList();
            tracker.Track(gachaItems);
        }
    }
}
