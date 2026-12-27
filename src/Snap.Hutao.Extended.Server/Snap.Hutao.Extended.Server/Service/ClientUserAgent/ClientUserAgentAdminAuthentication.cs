// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Extended.Server.Core;
using Snap.Hutao.Extended.Server.Option;
using Snap.Hutao.Extended.Server.Service.WebPortal;
using System.Threading.RateLimiting;

namespace Snap.Hutao.Extended.Server.Service.ClientUserAgent;

public static class ClientUserAgentAdminAuthentication
{
    public const string ApiPath = "/admin/user-agent/api";
    public const string AntiforgeryHeader = WebPortalAuthentication.AntiforgeryHeader;
    public const string LoginRateLimit = "HutaoUserAgentAdminLogin";

    public static IServiceCollection AddClientUserAgentManagement(this IServiceCollection services, ClientUserAgentAdminOptions adminOptions)
    {
        services.AddScoped<ClientUserAgentService>();
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(LoginRateLimit, context => RateLimitPartition.GetFixedWindowLimiter(
                ClientIpAddress.Resolve(context, adminOptions.TrustedProxies),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 15, Window = TimeSpan.FromMinutes(1) }));
        });

        return services;
    }
}
