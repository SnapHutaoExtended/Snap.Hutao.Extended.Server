// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Extended.Server.Model.Context;
using Snap.Hutao.Extended.Server.Model.Entity.SpiralAbyss;

namespace Snap.Hutao.Extended.Server.Service.Legacy;

// Scoped
public sealed class SpiralAbyssStatisticsService
{
    private readonly AppDbContext appDbContext;
    private readonly IMemoryCache memoryCache;

    public SpiralAbyssStatisticsService(AppDbContext appDbContext, IMemoryCache memoryCache)
    {
        this.appDbContext = appDbContext;
        this.memoryCache = memoryCache;
    }

    public T? GetStatistics<T>(string name)
        where T : class
    {
        return GetStatistics<T>(name, SpiralAbyssScheduleId.GetForNow());
    }

    public T? GetStatistics<T>(string name, int scheduleId)
        where T : class
    {
        string key = $"{name}:{scheduleId}";
        if (memoryCache.TryGetValue(key, out object? data))
        {
            return (T)data!;
        }

        LegacyStatistics? statistics = appDbContext.Statistics
            .Where(s => s.ScheduleId == scheduleId)
            .SingleOrDefault(s => s.Name == name);

        if (statistics is null)
        {
            return null;
        }

        T? typedData = JsonSerializer.Deserialize<T>(statistics.Data);
        memoryCache.Set(key, typedData, TimeSpan.FromDays(1));

        return typedData;
    }

    public void SaveStatistics<T>(int scheduleId, string name, T data)
    {
        SaveSnapshot(scheduleId, new Dictionary<string, object?> { [name] = data });
    }

    internal void SaveSnapshot(int scheduleId, IReadOnlyDictionary<string, object?> snapshot)
    {
        var serialized = snapshot.ToDictionary(pair => pair.Key, pair => JsonSerializer.Serialize(pair.Value));
        var existing = appDbContext.Statistics.Where(s => s.ScheduleId == scheduleId).ToDictionary(s => s.Name);
        foreach ((string name, string data) in serialized)
        {
            if (!existing.TryGetValue(name, out LegacyStatistics? item))
            {
                item = LegacyStatistics.CreateWithNameAndScheduleId(name, scheduleId);
                appDbContext.Statistics.Add(item);
            }

            item.Data = data;
        }

        appDbContext.SaveChanges();
        foreach ((string name, object? data) in snapshot)
        {
            memoryCache.Set($"{name}:{scheduleId}", data, TimeSpan.FromDays(1));
        }
    }
}
