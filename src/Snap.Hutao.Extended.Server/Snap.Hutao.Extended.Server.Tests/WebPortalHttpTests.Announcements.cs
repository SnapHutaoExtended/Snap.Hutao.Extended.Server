// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Snap.Hutao.Extended.Server.Service.Announcement;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Snap.Hutao.Extended.Server.Tests;

public sealed partial class WebPortalHttpTests
{
    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public async Task MaintainerAnnouncementPreviewPublishEditWithdrawAndDesktopDelivery()
    {
        const string Route = "/api/web/maintenance/announcements";
        using ExportTestEnvironment environment = new(mysql: true);
        await using WebApplication app = await CreateServerAsync(environment, configure: services => services.AddScoped<AnnouncementService>());
        using Browser browser = new(app.GetTestServer());
        using HttpClient desktop = app.GetTestClient();
        desktop.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Snap Hutao/2.1.10.0");
        var draft = new { locale = "CHS", title = " 公告 ", content = "第一行\r\n第二行", severity = 2, link = "https://example.com/help", maxPresentVersion = "2.1.10" };
        using HttpResponseMessage anonymous = await browser.SendAsync(HttpMethod.Get, Route);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        environment.Handler.Payload = LoginCaptcha;
        await SignInAsync(browser, Owner);
        using HttpResponseMessage forbidden = await browser.WriteAsync(HttpMethod.Post, Route, draft);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        await environment.Context.Users.Where(user => user.Id == 1).ExecuteUpdateAsync(set => set.SetProperty(user => user.IsMaintainer, true));
        using HttpResponseMessage csrf = await browser.SendAsync(HttpMethod.Post, Route, draft);
        Assert.Equal(HttpStatusCode.BadRequest, csrf.StatusCode);
        foreach (object invalid in new[]
        {
            draft with { title = " " },
            draft with { content = new string('a', 4001) },
            draft with { severity = 7 },
            draft with { link = "file:///example.txt" },
            draft with { link = "https://name@example.com" },
            draft with { maxPresentVersion = "v3" },
            draft with { locale = "other" },
        })
        {
            using HttpResponseMessage bad = await browser.WriteAsync(HttpMethod.Post, Route + "/preview", invalid);
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        }

        using HttpResponseMessage preview = await browser.WriteAsync(HttpMethod.Post, Route + "/preview", draft);
        JsonElement prepared = await preview.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("公告", prepared.GetProperty("title").GetString());
        Assert.Equal("第一行\n第二行", prepared.GetProperty("content").GetString());
        Assert.Equal("2.1.10.0", prepared.GetProperty("maxPresentVersion").GetString());
        Assert.Empty(await ReadAsync("CHS"));
        using HttpResponseMessage published = await browser.WriteAsync(HttpMethod.Post, Route, draft);
        published.EnsureSuccessStatusCode();
        JsonElement saved = await published.Content.ReadFromJsonAsync<JsonElement>();
        long id = saved.GetProperty("id").GetInt64();
        string path = $"{Route}/{id}/CHS";
        long first = saved.GetProperty("revision").GetInt64();
        JsonElement received = Assert.Single(await ReadAsync("chs"));
        Assert.Equal(id, received.GetProperty("Id").GetInt64());
        Assert.Equal(2, received.GetProperty("Severity").GetInt32());
        Assert.False(received.TryGetProperty("WithdrawnAt", out _));
        Assert.Empty(await ReadAsync("EN"));
        Assert.Empty(await ReadAsync("CHS", id));
        var edit = draft with { title = "第二稿", severity = 0, link = "", maxPresentVersion = "2.1.9" };
        using HttpResponseMessage edited = await browser.WriteAsync(HttpMethod.Put, $"{path}?revision={first}", edit);
        edited.EnsureSuccessStatusCode();
        long next = (await edited.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("revision").GetInt64();
        Assert.True(next > first);
        Assert.Empty(await ReadAsync("CHS"));
        using HttpResponseMessage stale = await browser.WriteAsync(HttpMethod.Put, $"{path}?revision={first}", draft);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using HttpResponseMessage removed = await browser.WriteAsync(HttpMethod.Post, $"{path}/withdraw?revision={next}");
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        desktop.DefaultRequestHeaders.Remove("User-Agent");
        desktop.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Snap Hutao/2.1.9.0");
        Assert.Empty(await ReadAsync("CHS"));
        using HttpResponseMessage history = await browser.SendAsync(HttpMethod.Get, Route);
        JsonElement archived = Assert.Single((await history.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray());
        Assert.True(archived.GetProperty("withdrawn").GetBoolean());
        Assert.Equal("第二稿", archived.GetProperty("title").GetString());
        long last = archived.GetProperty("revision").GetInt64();
        using HttpResponseMessage restored = await browser.WriteAsync(HttpMethod.Put, $"{path}?revision={last}", edit);
        restored.EnsureSuccessStatusCode();
        Assert.Equal("第二稿", Assert.Single(await ReadAsync("CHS")).GetProperty("Title").GetString());
        using HttpResponseMessage global = await browser.WriteAsync(HttpMethod.Post, Route, draft with { locale = "ALL" });
        global.EnsureSuccessStatusCode();
        Assert.Single(await ReadAsync("EN"));
        Assert.Equal(2, (await ReadAsync("CHS")).Length);
        await environment.Context.Announcements.ExecuteUpdateAsync(set => set.SetProperty(item => item.LastUpdateTime, 1L));
        Assert.Empty(await ReadAsync("CHS"));

        async Task<JsonElement[]> ReadAsync(string locale, params long[] excluded)
        {
            using HttpResponseMessage result = await desktop.PostAsJsonAsync($"/Announcement/List?locale={locale}", excluded);
            result.EnsureSuccessStatusCode();
            JsonElement data = await result.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(0, data.GetProperty("retcode").GetInt32());
            return data.GetProperty("data").EnumerateArray().ToArray();
        }
    }
}
