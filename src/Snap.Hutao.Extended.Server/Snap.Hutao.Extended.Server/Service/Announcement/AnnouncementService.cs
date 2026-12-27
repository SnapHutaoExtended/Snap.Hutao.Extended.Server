// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Extended.Server.Model.Context;
using Snap.Hutao.Extended.Server.Model.Entity.Announcement;
using Snap.Hutao.Extended.Server.Model.Upload;

namespace Snap.Hutao.Extended.Server.Service.Announcement;

// Scoped
public sealed class AnnouncementService
{
    private const string SnapHutaoClientHeaderPrefix = "Snap Hutao/";
    private static readonly TimeSpan MinAnnouncementTimeThreshold = TimeSpan.FromDays(30);

    private readonly AppDbContext appDbContext;

    public AnnouncementService(AppDbContext appDbContext)
    {
        this.appDbContext = appDbContext;
    }

    public async ValueTask<List<EntityAnnouncement>> GetAnnouncementsAsync(Version currentVersion, string locale, IReadOnlySet<long> excludedIds)
    {
        long limit = (DateTimeOffset.UtcNow - MinAnnouncementTimeThreshold).ToUnixTimeSeconds();

        List<EntityAnnouncement> anns = await appDbContext.Announcements
            .AsNoTracking()
            .OrderByDescending(ann => ann.LastUpdateTime)
            .Where(ann => ann.Locale == locale)
            .Where(ann => ann.LastUpdateTime >= limit)
            .ToListAsync()
            .ConfigureAwait(false);

        List<EntityAnnouncement> result = [];
        foreach (EntityAnnouncement ann in anns)
        {
            if (ann.TryGetMaxPresentVersion(out Version? maxPresentVersion) && maxPresentVersion < currentVersion)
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