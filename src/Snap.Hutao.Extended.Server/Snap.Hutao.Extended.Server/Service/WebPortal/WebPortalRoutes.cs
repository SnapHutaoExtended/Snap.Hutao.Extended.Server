// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Extended.Server.Service.DesktopAuth;

namespace Snap.Hutao.Extended.Server.Service.WebPortal;

public static class WebPortalRoutes
{
    private static readonly FrozenSet<string> AccountPages = new[]
    {
        "account/",
        "account/profile/",
        "account/redeem/",
        "account/gacha-export/",
        "account/developer-license/",
        "account/maintenance/user-agent/",
        "account/maintenance/turnstile/",
        "account/maintenance/settings/",
        "account/maintenance/announcements/",
        "account/maintenance/users/",
        "account/maintenance/user-activity/",
        "account/maintenance/desktop-applications/",
        "account/maintenance/developer-licenses/",
    }.ToFrozenSet(StringComparer.Ordinal);

    public static string GetDestination(string? returnTo)
    {
        string? destination = returnTo;
        if (destination?.StartsWith("/zh-CN/", StringComparison.Ordinal) == true)
        {
            destination = destination["/zh-CN".Length..];
        }
        else if (destination?.StartsWith("/en/", StringComparison.Ordinal) == true)
        {
            destination = destination["/en".Length..];
        }

        const string desktopRequest = DesktopProtocol.PagePath + "?request=";
        if (destination?.StartsWith(desktopRequest, StringComparison.Ordinal) == true
            && DesktopProtocol.IsConsentRequestId(destination[desktopRequest.Length..]))
        {
            return destination;
        }

        return destination is not null && destination.StartsWith("/", StringComparison.Ordinal)
            && AccountPages.Contains(destination[1..])
            ? destination
            : "/account/";
    }

    public static IApplicationBuilder UseWebPortalRedirects(this IApplicationBuilder app)
    {
        return app.Use(async (context, next) =>
        {
            if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            // Existing desktop versions have the old documentation addresses compiled in.
            if (context.Request.Path.StartsWithSegments("/docs", out PathString rest))
            {
                RedirectDocumentation(context, rest);
                return;
            }

            if (context.Request.Path == "/statements/latest.html")
            {
                RedirectDocumentation(context, context.Request.Path);
                return;
            }

            string? page = context.Request.Path.Value?.ToLowerInvariant() switch
            {
                "/index.html" => "account/developer-license/",
                "/redeem.html" => "account/redeem/",
                "/gacha-export.html" => "account/gacha-export/",
                "/admin/user-agent.html" => "account/maintenance/user-agent/",
                _ => null,
            };

            if (page is null)
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            context.Response.Headers.CacheControl = "no-store";
            context.Response.Redirect("/" + page);
        });
    }

    private static void RedirectDocumentation(HttpContext context, PathString rest)
    {
        const string docs = "https://docs.hutao.dakang233.com";
        string section = rest.Value?.Split('/', 3).ElementAtOrDefault(1) ?? string.Empty;
        if (section is "statements" or "advanced" or "features" or "development" or "blog"
            or "support-us" or "support-us.html" or "download" or "download.html" or "quick-start"
            or "project" or "i18n" or "community" or "menu")
        {
            context.Response.Headers.Vary = "Accept-Language";
            rest = new PathString("/" + GetDocumentationLanguage(context.Request)).Add(rest);
        }

        context.Response.Headers.CacheControl = "no-store";
        context.Response.Redirect(docs + (rest.HasValue ? rest.ToUriComponent() : "/") + context.Request.QueryString.ToUriComponent());
    }

    private static string GetDocumentationLanguage(HttpRequest request)
    {
        foreach (var language in request.GetTypedHeaders().AcceptLanguage
            .Where(header => header.Quality is null or > 0)
            .OrderByDescending(header => header.Quality ?? 1))
        {
            string tag = language.Value.ToString().ToLowerInvariant();
            string? locale = tag.Split('-', 2)[0] switch
            {
                "zh" when tag.StartsWith("zh-hant", StringComparison.Ordinal) || tag is "zh-tw" or "zh-hk" or "zh-mo" => "tw",
                "zh" => "zh",
                "ja" => "jp",
                "en" => "en",
                "ru" => "ru",
                "id" => "id",
                _ => null,
            };

            if (locale is not null)
            {
                return locale;
            }
        }

        return "zh";
    }
}
