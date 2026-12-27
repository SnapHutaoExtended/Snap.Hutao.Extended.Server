// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Snap.Hutao.Extended.Server.Tests;

public sealed partial class WebPortalHttpTests
{
    [Fact]
    public async Task OrdinaryLaunchRestrictionNeverEnablesOrDistributesCode()
    {
        using ExportTestEnvironment environment = new();
        await using WebApplication app = await CreateServerAsync(environment);
        using HttpClient desktop = app.GetTestClient();
        await CheckAsync("2.1.10.0", "version");
        await CheckAsync("2.1.9", "global");
        await CheckAsync("invalid", "global");
        app.Configuration["LaunchRestrictions:BlockedVersions"] = "2.1.9, 2.1.11";
        await CheckAsync("2.1.9.0", "version");
        await CheckAsync("2.1.10.0", "global");
        await CheckAsync("2.1.11", "version");

        async Task CheckAsync(string version, string scope)
        {
            using HttpResponseMessage response = await desktop.GetAsync("/Features/LaunchRestrictions?version=" + version);
            response.EnsureSuccessStatusCode();
            JsonElement result = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(result.GetProperty("disabled").GetBoolean());
            Assert.Equal(scope, result.GetProperty("scope").GetString());
            Assert.Equal(2, result.EnumerateObject().Count());
            Assert.True(response.Headers.CacheControl?.NoStore);
        }
    }
}
