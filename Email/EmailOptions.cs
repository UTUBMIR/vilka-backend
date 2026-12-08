using System.ComponentModel.DataAnnotations;

namespace Vilka.Email;

public class EmailOptions {
    public const string SectionName = "Email";

    // "resend" (HTTP API) or "smtp" (any SMTP server, e.g. Gmail)
    public string Provider { get; set; } = "resend";

    [Required]
    public string ApiKey { get; set; } = string.Empty;

    // Must be an address on a domain verified in Resend
    [Required, EmailAddress]
    public string From { get; set; } = string.Empty;

    public string? FromName { get; set; }

    // Base URL of the frontend, used for links inside emails.
    // Must be set per environment (appsettings or Email__FrontendUrl env var).
    public string FrontendUrl { get; set; } = string.Empty;
}
