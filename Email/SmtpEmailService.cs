using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Vilka.Email;

public class SmtpEmailService(
    IOptions<EmailOptions> emailOptions,
    IOptions<SmtpOptions> smtpOptions,
    ILogger<SmtpEmailService> logger) : IEmailService {

    private readonly EmailOptions _email = emailOptions.Value;
    private readonly SmtpOptions _smtp = smtpOptions.Value;

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(_smtp.UserName) || string.IsNullOrWhiteSpace(_smtp.Password)) {
            logger.LogWarning("Smtp credentials are not configured, skipping email to {To}", message.To);
            return;
        }

        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(_email.FromName ?? string.Empty, _email.From));
        mime.To.Add(MailboxAddress.Parse(message.To));
        mime.Subject = message.Subject;
        mime.Body = new BodyBuilder {
            HtmlBody = message.HtmlBody,
            TextBody = message.TextBody
        }.ToMessageBody();

        using var client = new SmtpClient();
        try {
            await client.ConnectAsync(_smtp.Host, _smtp.Port, SecureSocketOptions.StartTls, cancellationToken);
            await client.AuthenticateAsync(_smtp.UserName, _smtp.Password, cancellationToken);
            await client.SendAsync(new SmtpSendRequest(mime), cancellationToken);
        }
        catch (Exception e) {
            // Same policy as the Resend sender: email is best-effort
            logger.LogError(e, "Failed to send email to {To}", message.To);
        }
        finally {
            if (client.IsConnected) {
                await client.DisconnectAsync(quit: true, cancellationToken);
            }
        }
    }
}
