// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.


using Snap.Hutao.Extended.Server.Option;
using System.Security.Cryptography;
using System.Text.Json;

namespace Snap.Hutao.Extended.Server.Service.Injection;

public sealed class InjectionLeaseIssuer
{
    private const string Issuer = "Snap.Hutao.Extended.Server";

    private const string Audience = "Snap.Hutao.Extended.Client";

    private readonly AppOptions options;

    public InjectionLeaseIssuer(AppOptions options)
    {
        this.options = options;
    }

    public string? Issue(int userId, string rawDeviceId, string gameVersion, int protocolVersion, string artifactHash)
    {
        string? encodedKey = options.Injection.LeaseSigningPrivateKeyPkcs8Base64;
        if (string.IsNullOrWhiteSpace(encodedKey))
        {
            return null;
        }

        try
        {
            using ECDsa signer = ECDsa.Create();
            signer.ImportPkcs8PrivateKey(Convert.FromBase64String(encodedKey), out _);
            long issuedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            int configuredLifetime = options.Injection.LeaseLifetimeSeconds;
            int lifetime = Math.Clamp(configuredLifetime <= 0 ? 120 : configuredLifetime, 30, 300);
            Dictionary<string, object> header = new()
            {
                ["alg"] = "ES256",
                ["typ"] = "hit+jwt",
            };
            Dictionary<string, object> payload = new()
            {
                ["iss"] = Issuer,
                ["aud"] = Audience,
                ["sub"] = userId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["dev"] = ComputeDeviceHash(rawDeviceId),
                ["gv"] = gameVersion,
                ["abi"] = protocolVersion,
                ["art"] = artifactHash.ToLowerInvariant(),
                ["iat"] = issuedAt,
                ["nbf"] = issuedAt,
                ["exp"] = issuedAt + lifetime,
                ["jti"] = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),
            };
            string encodedHeader = Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(header));
            string encodedPayload = Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(payload));
            string signingInput = encodedHeader + "." + encodedPayload;
            byte[] signature = signer.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            return signingInput + "." + Base64UrlEncode(signature);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return null;
        }
    }

    public static string ComputeDeviceHash(string rawDeviceId)
    {
        string normalized = rawDeviceId.Trim().ToLowerInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized))).ToLowerInvariant();
    }

    private static string Base64UrlEncode(ReadOnlySpan<byte> data)
    {
        return Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
