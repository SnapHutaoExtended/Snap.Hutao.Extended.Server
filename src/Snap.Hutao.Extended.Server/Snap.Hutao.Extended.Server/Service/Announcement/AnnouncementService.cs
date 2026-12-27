// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Extended.Server.Model.Context;
using Snap.Hutao.Extended.Server.Model.Entity.Announcement;
using Snap.Hutao.Extended.Server.Model.Upload;

namespace Snap.Hutao.Extended.Server.Service.Announcement;

// Scoped
public sealed class AnnouncementService
{
    internal static readonly TimeSpan MinAnnouncementTimeThreshold = TimeSpan.FromDays(30);

    private readonly AppDbContext appDbContext;

    public AnnouncementService(AppDbContext appDbContext)
    {
        this.appDbContext = appDbContext;
    }

    public static string LocaleOrDefault(string? locale)
    {
        string? normalized = locale?.Trim().ToUpperInvariant();
        return normalized is "CHS" or "CHT" or "DE" or "EN" or "ES" or "FR" or "ID" or "IT"
            or "JP" or "KR" or "PT" or "RU" or "TH" or "TR" or "VI" ? normalized : "ALL";
    }

    public static Version NormalizeVersion(Version version)
    {
        return new(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision));
    }

    public async ValueTask<List<EntityAnnouncement>> GetAnnouncementsAsync(Version currentVersion, string locale, IReadOnlySet<long> excludedIds)
    {
        long limit = (DateTimeOffset.UtcNow - MinAnnouncementTimeThreshold).ToUnixTimeSeconds();

        List<EntityAnnouncement> anns = await appDbContext.Announcements
            .AsNoTracking()
            .OrderByDescending(ann => ann.LastUpdateTime)
            .ThenByDescending(ann => ann.Id)
            .Where(ann => ann.WithdrawnAt == null && (ann.Locale == "ALL" || ann.Locale == locale))
            .Where(ann => ann.LastUpdateTime >= limit)
            .ToListAsync()
            .ConfigureAwait(false);

        List<EntityAnnouncement> result = [];
        foreach (EntityAnnouncement ann in anns)
        {
            if (ann.TryGetMaxPresentVersion(out Version? maxPresentVersion) && NormalizeVersion(maxPresentVersion) < NormalizeVersion(currentVersion))
            {
                continue;
            }

            if (!excludedIds.Contains(ann.Id))
            {
                result.Add(ann);
            }
        }

        return result;
    }

    public async ValueTask ProcessUploadAnnouncementAsync(HutaoUploadAnnouncement announcement)
    {
        EntityAnnouncement entity = new()
        {
            Locale = "ALL",
            LastUpdateTime = DateTimeOffset.Now.ToUnixTimeSeconds(),
            Title = announcement.Title,
            Content = announcement.Content,
            Severity = announcement.Severity,
            Link = announcement.Link,
            MaxPresentVersion = announcement.MaxPresentVersion,
        };

        appDbContext.Announcements.Add(entity);

        await appDbContext.SaveChangesAsync().ConfigureAwait(false);
    }
}