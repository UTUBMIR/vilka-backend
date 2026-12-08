namespace Vilka.Email;

// Used when Email:Provider is "smtp". For Gmail: smtp.gmail.com:587 with an
// app password (Google account -> Security -> App passwords, 2FA required)
public class SmtpOptions {
    public const string SectionName = "Smtp";

    public string Host { get; set; } = "smtp.gmail.com";
    public int Port { get; set; } = 587;
    public string UserName { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}
