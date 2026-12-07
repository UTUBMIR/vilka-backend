using System.ComponentModel.DataAnnotations;

namespace Vilka.Email;

public class EmailOptions {
    public const string SectionName = "Email";

    [Required]
    public string ApiKey { get; set; } = string.Empty;

    // Must be an address on a domain verified in Resend
    [Required, EmailAddress]
    public string From { get; set; } = string.Empty;

    public string? FromName { get; set; }

    // Base URL of the frontend, used for links inside emails
    public string FrontendUrl { get; set; } = "http://localhost:5173";
}
