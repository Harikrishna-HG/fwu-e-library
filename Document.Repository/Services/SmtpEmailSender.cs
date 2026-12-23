using System.ComponentModel.DataAnnotations;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Document.Repository.Services;

public class EmailOptions
{
    [Required(ErrorMessage = "Email:Host is required (SMTP server name).")]
    public string Host { get; set; } = string.Empty;

    [Range(1, 65535)]
    public int Port { get; set; } = 587;

    public string? UserName { get; set; }
    public string? Password { get; set; }

    [Required(ErrorMessage = "Email:FromAddress is required.")]
    [EmailAddress(ErrorMessage = "Email:FromAddress must be an email address.")]
    public string FromAddress { get; set; } = string.Empty;

    public string FromName { get; set; } = "FWU Central E-Library";

    /// <summary>StartTls (port 587), SslOnConnect (port 465) or None (trusted local relay only).</summary>
    public SecureSocketOptions Security { get; set; } = SecureSocketOptions.StartTls;
}

public class SmtpEmailSender(IOptions<EmailOptions> options, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    public async Task SendEmailAsync(string email, string subject, string htmlMessage)
    {
        var settings = options.Value;

        try
        {
            var message = new MimeMessage();
            message.From.Add(new MailboxAddress(settings.FromName, settings.FromAddress));
            message.To.Add(MailboxAddress.Parse(email));
            message.Subject = subject;
            message.Body = new BodyBuilder { HtmlBody = htmlMessage }.ToMessageBody();

            using var client = new SmtpClient { Timeout = 15000 };
            await client.ConnectAsync(settings.Host, settings.Port, settings.Security);
            if (!string.IsNullOrEmpty(settings.UserName))
            {
                await client.AuthenticateAsync(settings.UserName, settings.Password ?? string.Empty);
            }
            await client.SendAsync(new SmtpSendRequest(message));
            await client.DisconnectAsync(true);
        }
        catch (Exception ex)
        {
            // The account already exists by the time this runs, so failing the request would
            // only confuse the user. They can ask for the message again from the login page.
            logger.LogError(ex, "Sending email '{Subject}' failed.", subject);
        }
    }
}
