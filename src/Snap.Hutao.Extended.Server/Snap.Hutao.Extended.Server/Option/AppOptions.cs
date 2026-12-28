// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Extended.Server.Option;

public sealed class AppOptions
{
    public GachaWebExportOptions GachaWebExport { get; set; } = new();

    public ClientUserAgentAdminOptions ClientUserAgentAdmin { get; set; } = new();

    public WebPortalOptions WebPortal { get; set; } = new();

    public TurnstileOptions Turnstile { get; set; } = new();

    public InjectionOptions Injection { get; set; } = new();

    public string PublicOrigin { get; set; } = "https://hutao.dakang233.com";

    public string JwtIssuer { get; set; } = "hutao.dakang233.com";

    public string? MetadataSnapshotDirectory { get; set; }

    public string JwtRaw { get; set; } = default!;

    public string MailerSecret { get; set; } = default!;

    public string RedisAddress { get; set; } = default!;

    public string RSAPrivateKey { get; set; } = string.Empty;

    public byte[] OAuthStateEncryptKey { get; set; } = default!;

    public string CdnEndpoint { get; set; } = default!;

    public string CdnToken { get; set; } = default!;

    public AfdianOptions Afdian { get; set; } = default!;

    public Afdian2Options Afdian2 { get; set; } = default!;

    public GenshinPizzaHelperOptions GenshinPizzaHelper { get; set; } = default!;

    public FufuOptions Fufu { get; set; } = default!;

    public SmtpOptions Smtp { get; set; } = new();

    public ResendOptions Resend { get; set; } = new();

    public GithubOptions Github { get; set; } = default!;

    public TurnstileOptions GetTurnstileOptions()
    {
        // Existing deployments can keep their export widget keys until migrating to App:Turnstile.
        return Turnstile.HasConfiguration ? Turnstile : new()
        {
            SiteKey = GachaWebExport.SiteKey,
            SecretKey = GachaWebExport.SecretKey,
            AllowedHostnames = GachaWebExport.AllowedHostnames,
        };
    }
}
