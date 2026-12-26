// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Hosting;
using Snap.Hutao.Server.Service.DesktopAuth;

namespace Snap.Hutao.Server.Service.WebPortal;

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

            // The desktop update window requests this path directly on the service origin.
            if (context.Request.Path == "/statements/latest.html" && RouteDocumentation(context, "/statements/latest.html"))
            {
                return;
            }

            if (context.Request.Path.StartsWithSegments("/docs", out PathString rest))
            {
                if (!RouteDocumentation(context, rest))
                {
                    await next(context).ConfigureAwait(false);
                }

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

    private static bool RouteDocumentation(HttpContext context, PathString rest)
    {
        // Keep entry points in the desktop application independent of the browser's locale.
        string path = rest.Value ?? string.Empty;
        string section = path.Split('/', 3).ElementAtOrDefault(1) ?? string.Empty;
        if (section is "statements" or "advanced" or "features" or "development" or "blog"
            or "support-us" or "support-us.html" or "download" or "download.html" or "quick-start"
            or "side-load" or "star-request" or "project" or "i18n" or "community" or "menu")
        {
            string locale = GetDocumentationLanguage(context.Request);
            context.Response.Headers.Vary = "Accept-Language";
            context.Response.Headers.CacheControl = "no-store";
            PathString localized = new PathString("/docs/" + locale).Add(rest);
            context.Response.Redirect(localized.ToUriComponent() + context.Request.QueryString.ToUriComponent());
            return true;
        }

        // VitePress generates .html files but links to extensionless pages. Leave
        // directories, assets and /doc (Swagger) to the existing middleware.
        if (section is "zh" or "en" or "tw" or "id" or "ru" or "jp"
            && !path.EndsWith('/') && !path.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
        {
            string html = context.Request.Path.Value + ".html";
            IWebHostEnvironment environment = context.RequestServices.GetRequiredService<IWebHostEnvironment>();
            if (environment.WebRootFileProvider.GetFileInfo(html).Exists)
            {
                context.Request.Path = html;
            }
            else
            {
                // These historical pages were never translated into every language.
                string? fallback = path[(section.Length + 1)..] switch
                {
                    "/side-load" => $"/docs/{section}/quick-start",
                    "/star-request" => $"/docs/{section}/project",
                    "/statements/update-log-pre-1.15.0-archive" => "/docs/en/statements/update-log-pre-1.15.0-archive.html",
                    _ => null,
                };
                if (fallback is not null)
                {
                    context.Response.Redirect(fallback);
                    return true;
                }
            }
        }

        return false;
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
