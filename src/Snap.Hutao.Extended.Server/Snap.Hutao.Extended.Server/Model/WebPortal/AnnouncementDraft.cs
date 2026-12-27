// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Extended.Server.Model.Entity.Announcement;
using Snap.Hutao.Extended.Server.Service.Announcement;

namespace Snap.Hutao.Extended.Server.Model.WebPortal;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class AnnouncementDraft
{
    public required string Locale { get; init; }

    public required string Title { get; init; }

    public required string Content { get; init; }

    public required AnnouncementSeverity Severity { get; init; }

    public string? Link { get; init; }

    public string? MaxPresentVersion { get; init; }

    public bool TryPrepare([NotNullWhen(true)] out EntityAnnouncement? result)
    {
        result = null;
        string locale = AnnouncementService.LocaleOrDefault(Locale);
        string title = Title?.Trim() ?? string.Empty;
        string content = Content?.Trim().ReplaceLineEndings("\n") ?? string.Empty;
        string link = Link?.Trim() ?? string.Empty;
        string? maximum = MaxPresentVersion?.Trim();
        if (locale != Locale || !Enum.IsDefined(Severity)
            || title.Length is 0 or > 120 || title.Any(char.IsControl)
            || content.Length is 0 or > 4000 || content.Any(ch => char.IsControl(ch) && ch is not ('\t' or '\n'))
            || link.Length > 2048 || link.Any(char.IsControl))
        {
            return false;
        }

        if (link.Length != 0)
        {
            if (!Uri.TryCreate(link, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps
                || uri.UserInfo.Length != 0 || uri.Host.Length == 0)
            {
                return false;
            }

            link = uri.AbsoluteUri;
        }

        if (!string.IsNullOrEmpty(maximum))
        {
            if (!Version.TryParse(maximum, out Version? version) || version.Build < 0 || maximum != version.ToString())
            {
                return false;
            }

            maximum = AnnouncementService.NormalizeVersion(version).ToString();
        }

        result = new()
        {
            Locale = locale,
            Title = title,
            Content = content,
            Severity = Severity,
            Link = link,
            MaxPresentVersion = string.IsNullOrEmpty(maximum) ? null : maximum,
            LastUpdateTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        };
        return true;
    }
}
