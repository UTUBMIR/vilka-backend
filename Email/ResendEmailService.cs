using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace Vilka.Email;

public class ResendEmailService(
    HttpClient http,
    IOptions<EmailOptions> options,
    ILogger<ResendEmailService> logger) : IEmailService {

    private readonly EmailOptions _options = options.Value;

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(_options.ApiKey)) {
            // Keeps local development working without email secrets
            logger.LogWarning("Email:ApiKey is not configured, skipping email to {To}", message.To);
            return;
        }

        var from = string.IsNullOrWhiteSpace(_options.FromName)
            ? _options.From
            : $"{_options.FromName} <{_options.From}>";

        using var request = new HttpRequestMessage(HttpMethod.Post, "emails") {
            Content = JsonContent.Create(new ResendEmailRequest(
                from,
                [message.To],
                message.Subject,
                message.HtmlBody,
                message.TextBody))
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);

        using var response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode) {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            logger.LogError(
                "Resend rejected the email to {To}: {StatusCode} {Body}",
                message.To,
                (int)response.StatusCode,
                body);
        }
    }

    private record ResendEmailRequest(
        [property: JsonPropertyName("from")] string From,
        [property: JsonPropertyName("to")] string[] To,
        [property: JsonPropertyName("subject")] string Subject,
        [property: JsonPropertyName("html")] string Html,
        [property: JsonPropertyName("text")] string? Text);
}
