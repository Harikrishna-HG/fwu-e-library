using Microsoft.AspNetCore.Identity.UI.Services;

namespace Document.Repository.Services;

/// <summary>Development stand-in used when no SMTP server is configured.</summary>
public class DevelopmentEmailSender(ILogger<DevelopmentEmailSender> logger) : IEmailSender
{
    public Task SendEmailAsync(string email, string subject, string htmlMessage)
    {
        logger.LogInformation("Email not sent (no SMTP server configured). To: {Email}, subject: {Subject}", email, subject);
        return Task.CompletedTask;
    }
}
