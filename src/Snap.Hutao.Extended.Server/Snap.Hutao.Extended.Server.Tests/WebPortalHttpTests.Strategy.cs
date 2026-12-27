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
    public async Task StrategyDirectoryUsesDesktopNamesAndNoSyntheticIds()
    {
        using ExportTestEnvironment environment = new();
        await using WebApplication app = await CreateServerAsync(environment);
        using HttpClient desktop = app.GetTestClient();
        JsonElement directory = await desktop.GetFromJsonAsync<JsonElement>("/strategy/all");
        Assert.Equal(0, directory.GetProperty("retcode").GetInt32());
        JsonElement catalog = directory.GetProperty("data");
        Assert.True(catalog.EnumerateObject().Count() >= 126);
        Assert.All(catalog.EnumerateObject(), entry =>
        {
            Assert.True(entry.Value.GetProperty("mys_strategy_id").GetInt32() > 0);
            if (entry.Value.TryGetProperty("hoyolab_strategy_id", out JsonElement guide))
            {
                Assert.True(guide.GetInt32() > 0);
            }
        });
        JsonElement response = await desktop.GetFromJsonAsync<JsonElement>("/strategy/item?item_id=10000059");
        JsonProperty item = Assert.Single(response.GetProperty("data").EnumerateObject());
        Assert.Equal("10000059", item.Name);
        Assert.Equal(241, item.Value.GetProperty("mys_strategy_id").GetInt32());
        Assert.Equal(192, item.Value.GetProperty("hoyolab_strategy_id").GetInt32());
        JsonElement missing = await desktop.GetFromJsonAsync<JsonElement>("/strategy/item?item_id=0");
        Assert.Empty(missing.GetProperty("data").EnumerateObject());
    }
}
