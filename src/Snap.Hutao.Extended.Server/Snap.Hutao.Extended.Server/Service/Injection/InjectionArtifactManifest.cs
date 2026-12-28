// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

using System.Text.Json.Serialization;

namespace Snap.Hutao.Extended.Server.Service.Injection;

public sealed class InjectionArtifactManifest
{
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; }

    [JsonPropertyName("gameVersion")]
    public string GameVersion { get; set; } = string.Empty;

    [JsonPropertyName("bundleFileName")]
    public string BundleFileName { get; set; } = string.Empty;

    [JsonPropertyName("bundleSha256")]
    public string BundleSha256 { get; set; } = string.Empty;

    [JsonPropertyName("bundleSize")]
    public long BundleSize { get; set; }

    [JsonPropertyName("artifact")]
    public InjectionBundleMember Artifact { get; set; } = new();

    [JsonPropertyName("fullTrust")]
    public InjectionBundleMember FullTrust { get; set; } = new();
}

public sealed class InjectionBundleMember
{
    [JsonPropertyName("fileName")]
    public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = string.Empty;

    [JsonPropertyName("size")]
    public long Size { get; set; }
}
