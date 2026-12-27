// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Extended.Server.Model.Upload;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
[JsonNumberHandling(JsonNumberHandling.Strict)]
public sealed class CrashSummaryUpload
{
    public required bool Consent { get; init; }

    public required string Version { get; init; }

    public required int Windows { get; init; }

    public required int Category { get; init; }

    public bool IsValid()
    {
        return Consent && Windows is 10 or 11 && Category is >= 0 and <= 7
            && System.Version.TryParse(Version, out Version? version)
            && version is { Major: 2, Minor: >= 1 and <= 99, Build: >= 0 and <= 999, Revision: -1 }
            && version.ToString() == Version;
    }
}
