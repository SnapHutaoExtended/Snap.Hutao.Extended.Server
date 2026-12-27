// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.RateLimiting;
using Snap.Hutao.Extended.Server.Model.Upload;
using Snap.Hutao.Extended.Server.Service.WebPortal;
using StackExchange.Redis;
using System.Globalization;

namespace Snap.Hutao.Extended.Server.Service.Telemetry;

public sealed class TelemetryService(RedisWebPortalStore store)
{
    public const string RateLimit = "crash-summary";
    internal const string Prefix = "hutao:crash-summary:v1:";

    public static void Configure(IServiceCollection services)
    {
        services.AddScoped<TelemetryService>();
        services.AddRateLimiter(options => options.AddFixedWindowLimiter(RateLimit, limiter =>
        {
            limiter.PermitLimit = 300;
            limiter.Window = TimeSpan.FromMinutes(1);
        }));
    }

    public async Task<bool> CountAsync(CrashSummaryUpload summary)
    {
        if (!summary.IsValid())
        {
            return false;
        }

        DateTime day = DateTime.UtcNow.Date;
        IDatabase database = await store.GetDatabaseAsync().ConfigureAwait(false);
        ITransaction transaction = database.CreateTransaction();
        string key = Key(day);
        string field = FormattableString.Invariant($"{summary.Version}|{summary.Windows}|{summary.Category}");
        Task<long> count = transaction.HashIncrementAsync(key, field);
        Task<bool> expiry = transaction.KeyExpireAsync(key, day.AddDays(30));
        if (!await transaction.ExecuteAsync().ConfigureAwait(false))
        {
            return false;
        }

        await Task.WhenAll(count, expiry).ConfigureAwait(false);
        return await expiry.ConfigureAwait(false);
    }

    public async Task<object> TodayAsync()
    {
        DateTime day = DateTime.UtcNow.Date;
        IDatabase database = await store.GetDatabaseAsync().ConfigureAwait(false);
        HashEntry[] stats = await database.HashGetAllAsync(Key(day)).ConfigureAwait(false);
        return new
        {
            date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            counts = stats.Select(item =>
            {
                string[] fields = item.Name.ToString().Split('|');
                return new
                {
                    version = fields[0],
                    windows = int.Parse(fields[1], CultureInfo.InvariantCulture),
                    category = int.Parse(fields[2], CultureInfo.InvariantCulture),
                    count = (long)item.Value,
                };
            }).OrderByDescending(row => row.count),
        };
    }

    internal static string Key(DateTime day)
    {
        return Prefix + day.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
    }
}
