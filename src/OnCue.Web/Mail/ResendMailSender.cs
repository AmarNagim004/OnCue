using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace OnCue.Web.Mail;

/// <summary>
/// Sends through Resend's HTTP API (https://resend.com/docs/api-reference/emails/send-email). Its own HttpClient,
/// not the factory's: that one logs every request.
/// </summary>
public sealed class ResendMailSender : IMailSender, IDisposable
{
    public static readonly Uri Endpoint = new("https://api.resend.com/emails");
    private readonly HttpClient _http;
    private readonly string _from;

    public ResendMailSender(IOptions<MailOptions> options)
        : this(options, new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(15) })
    {
    }

    internal ResendMailSender(IOptions<MailOptions> options, HttpMessageHandler handler)
    {
        _from = options.Value.From!.Trim();
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", options.Value.ResendApiKey!.Trim());
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("OnCue/1.0"); // Resend refuses requests without one
    }

    public async Task SendAsync(MailMessage message, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
        {
            Content = JsonContent.Create(new
            {
                from = _from,
                to = new[] { message.To },
                subject = message.Subject,
                html = message.Html,
                text = message.Text,
            }),
        };
        request.Headers.Add("Idempotency-Key", message.Id.ToString("N"));
        try
        {
            using var response = await _http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var error = await ReadErrorNameAsync(response, cancellationToken);
                var transient = (int)response.StatusCode >= 500 ||
                    (response.StatusCode == HttpStatusCode.TooManyRequests && !error.EndsWith("_quota_exceeded", StringComparison.Ordinal));
                throw new MailException($"Resend answered {(int)response.StatusCode} {error}", transient);
            }
        }
        catch (HttpRequestException)
        {
            throw new MailException("Resend can't be reached", transient: true);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new MailException("Resend took too long", transient: true);
        }
    }

    /// <summary>Resend's error code ("validation_error"). Its message is left out: that can quote the address.</summary>
    private static async Task<string> ReadErrorNameAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var name = json.RootElement.GetProperty("name").GetString() ?? "";
            return name.Length is > 0 and <= 64 && name.All(c => char.IsAsciiLetterLower(c) || c == '_') ? name : "(no code)";
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return "(no code)";
        }
    }

    public void Dispose() => _http.Dispose();
}
