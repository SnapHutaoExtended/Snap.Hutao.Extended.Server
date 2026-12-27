// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using MimeKit;
using Snap.Hutao.Extended.Server.Option;
using System.Net;
using System.Net.Http.Headers;

namespace Snap.Hutao.Extended.Server.Service;

internal static class ResendMailTransport
{
    internal const string HttpClientName = "ResendMail";

    internal static SocketsHttpHandler CreateHandler(ResendOptions config)
    {
        return new()
        {
            AllowAutoRedirect = false,
            Proxy = string.IsNullOrWhiteSpace(config.ProxyAddress) ? null : new WebProxy(config.ProxyAddress),
        };
    }

    internal static async Task<Guid> SendAsync(HttpClient client, ResendOptions config, string recipient, string subject, string html, string idempotencyKey, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(config.ApiKey) || string.IsNullOrWhiteSpace(config.EmailAddress))
        {
            throw new InvalidOperationException("Set App:Resend:ApiKey and App:Resend:EmailAddress to use Resend.");
        }

        using HttpRequestMessage request = new(HttpMethod.Post, "https://api.resend.com/emails");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey);
        request.Headers.Add("Idempotency-Key", idempotencyKey);
        request.Content = JsonContent.Create(new
        {
            from = new MailboxAddress(config.DisplayName, config.EmailAddress).ToString(encode: false),
            to = new[] { MailboxAddress.Parse(recipient).Address },
            subject,
            html,
        });

        using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException("Resend rejected the email request.", null, response.StatusCode);
        }

        EmailReceipt? receipt = await response.Content.ReadFromJsonAsync<EmailReceipt>(cancellationToken).ConfigureAwait(false);
        if (Guid.TryParse(receipt?.Id, out Guid emailId))
        {
            return emailId;
        }

        throw new InvalidOperationException("Resend did not return a message ID.");
    }

    private sealed record EmailReceipt(string Id);
}
