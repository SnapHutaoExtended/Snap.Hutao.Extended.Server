// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.


using Snap.Hutao.Extended.Server.Option;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Snap.Hutao.Extended.Server.Service.Injection;

public sealed partial class InjectionArtifactStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly AppOptions options;

    public InjectionArtifactStore(AppOptions options)
    {
        this.options = options;
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Injection.ArtifactDirectory);

    public bool TryGet(string gameVersion, [NotNullWhen(true)] out InjectionArtifactManifest? manifest, [NotNullWhen(true)] out string? bundlePath)
    {
        manifest = null;
        bundlePath = null;
        if (!IsConfigured || !IsGameVersion(gameVersion))
        {
            return false;
        }

        string directory = Path.GetFullPath(Path.Combine(options.Injection.ArtifactDirectory!, gameVersion));
        string manifestPath = Path.Combine(directory, "manifest.json");
        if (!File.Exists(manifestPath))
        {
            return false;
        }

        try
        {
            string json = File.ReadAllText(manifestPath, Encoding.UTF8);
            if (json.Length > 64 * 1024)
            {
                return false;
            }

            InjectionArtifactManifest? parsed = JsonSerializer.Deserialize<InjectionArtifactManifest>(json, JsonOptions);
            if (parsed is null || parsed.SchemaVersion != 1 || parsed.GameVersion != gameVersion || !IsSha256(parsed.BundleSha256) || parsed.BundleSize <= 0 || !IsPlainFileName(parsed.BundleFileName) || !IsPlainFileName(parsed.Artifact.FileName) || !IsSha256(parsed.Artifact.Sha256) || parsed.Artifact.Size <= 0 || !IsPlainFileName(parsed.FullTrust.FileName) || !IsSha256(parsed.FullTrust.Sha256) || parsed.FullTrust.Size <= 0)
            {
                return false;
            }

            string candidate = Path.GetFullPath(Path.Combine(directory, parsed.BundleFileName));
            string prefix = directory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !File.Exists(candidate) || new FileInfo(candidate).Length != parsed.BundleSize)
            {
                return false;
            }

            manifest = parsed;
            bundlePath = candidate;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    public ImmutableArray<string> ListGameVersions()
    {
        if (!IsConfigured || !Directory.Exists(options.Injection.ArtifactDirectory))
        {
            return [];
        }

        return [.. Directory.EnumerateDirectories(options.Injection.ArtifactDirectory).Select(Path.GetFileName).Where(static name => name is not null && IsGameVersion(name)).Select(static name => name!).Order(StringComparer.Ordinal)];
    }

    private static bool IsPlainFileName(string value)
    {
        return !string.IsNullOrWhiteSpace(value) && value == Path.GetFileName(value) && value.IndexOfAny(['/', '\\', ':', '\0']) < 0;
    }

    private static bool IsSha256(string value)
    {
        return value.Length == 64 && value.All(static c => c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F');
    }

    private static bool IsGameVersion(string value)
    {
        return VersionRegex().IsMatch(value);
    }

    [GeneratedRegex(@"^\d+\.\d+\.\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex VersionRegex();
}
