// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.Extensions.Logging.Abstractions;
using MimeKit;
using Snap.Hutao.Extended.Server.Option;
using Snap.Hutao.Extended.Server.Service;
using System.Net;
using System.Text.Json;
using Xunit;

namespace Snap.Hutao.Extended.Server.Tests;

public sealed class ResendMailTransportTests
{
    private static readonly ResendOptions Config = new()
    {
        ApiKey = "fixture-key",
        EmailAddress = "sender@example.com",
        DisplayName = "胡桃延续版",
    };

    [Fact]
    public void UsesProxyOnlyWhenConfiguredAndDisablesRedirects()
    {
        using SocketsHttpHandler direct = ResendMailTransport.CreateHandler(new());
        using SocketsHttpHandler proxied = ResendMailTransport.CreateHandler(new()
        {
            ProxyAddress = "http://proxy.example.org:18088",
        });

        Assert.Null(direct.Proxy);
        Assert.False(direct.AllowAutoRedirect);
        Assert.False(proxied.AllowAutoRedirect);
        Assert.Equal(new Uri("http://proxy.example.org:18088"), proxied.Proxy!.GetProxy(new Uri("https://api.resend.com/emails")));
    }

    [Fact]
    public async Task SendsSingleAuthenticatedHtmlRequestAndReadsReceipt()
    {
        Guid expected = Guid.NewGuid();
        StubHandler handler = new(async (request, token) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://api.resend.com/emails", request.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            Assert.Equal("fixture-key", request.Headers.Authorization.Parameter);
            Assert.Equal("fixture-operation", Assert.Single(request.Headers.GetValues("Idempotency-Key")));
            using JsonDocument body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            MailboxAddress sender = MailboxAddress.Parse(body.RootElement.GetProperty("from").GetString()!);
            Assert.Equal("胡桃延续版", sender.Name);
            Assert.Equal("sender@example.com", sender.Address);
            Assert.Equal("recipient@example.com", Assert.Single(body.RootElement.GetProperty("to").EnumerateArray()).GetString());
            Assert.Equal("Fixture subject", body.RootElement.GetProperty("subject").GetString());
            Assert.Equal("<p>Fixture body</p>", body.RootElement.GetProperty("html").GetString());
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"{{\"id\":\"{expected}\"}}") };
        });
        using HttpClient client = new(handler);

        Guid receipt = await ResendMailTransport.SendAsync(
            client, Config, "recipient@example.com", "Fixture subject", "<p>Fixture body</p>", "fixture-operation", default);

        Assert.Equal(expected, receipt);
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task DesktopVerificationAndExportMessagesReachConfiguredTransportExactlyOnce()
    {
        StubHandler handler = new(async (request, token) =>
        {
            using JsonDocument body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            Assert.Equal("recipient@example.com", Assert.Single(body.RootElement.GetProperty("to").EnumerateArray()).GetString());
            Assert.Contains("FIXTURE1", body.RootElement.GetProperty("html").GetString());
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"{{\"id\":\"{Guid.NewGuid()}\"}}") };
        });
        MailService mail = new(
            new AppOptions
            {
                Resend = new() { Enabled = true, ApiKey = Config.ApiKey, EmailAddress = Config.EmailAddress },
            },
            NullLogger<MailService>.Instance,
            new StubFactory(handler));

        await mail.SendRegistrationVerifyCodeAsync("recipient@example.com", "FIXTURE1");
        await mail.SendResetPasswordVerifyCodeAsync("recipient@example.com", "FIXTURE1");
        await mail.SendResetUsernameVerifyCodeAsync("recipient@example.com", "FIXTURE1");
        await mail.SendCancelRegistrationVerifyCodeAsync("recipient@example.com", "FIXTURE1");
        await mail.SendGachaExportVerifyCodeAsync("recipient@example.com", "FIXTURE1");
        Assert.Equal(5, handler.RequestCount);
    }

    [Fact]
    public async Task DoesNotRetryOrIncludeProviderBodyInRejection()
    {
        StubHandler handler = new((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
        {
            Content = new StringContent("fixture-key recipient@example.com"),
        }));
        using HttpClient client = new(handler);

        HttpRequestException rejection = await Assert.ThrowsAsync<HttpRequestException>(() =>
            ResendMailTransport.SendAsync(client, Config, "recipient@example.com", "Fixture subject", "<p>Fixture body</p>", "fixture-operation", default));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, rejection.StatusCode);
        Assert.DoesNotContain("fixture-key", rejection.Message);
        Assert.DoesNotContain("recipient@example.com", rejection.Message);
        Assert.Equal(1, handler.RequestCount);
    }

    private sealed class StubFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            Assert.Equal(ResendMailTransport.HttpClientName, name);
            return new HttpClient(handler, disposeHandler: false);
        }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            return send(request, cancellationToken);
        }
    }
}
