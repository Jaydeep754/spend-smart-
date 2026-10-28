using System.Net;
using System.Net.Mail;

namespace SpendSmart.Services;

public interface IEmailSender
{
    Task SendPasswordResetCodeAsync(string recipient, string code);
    Task SendMessageAsync(string recipient, string subject, string body);
}

public sealed class SmtpEmailSender(IConfiguration configuration, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    public async Task SendPasswordResetCodeAsync(string recipient, string code)
    {
        var host = configuration["Email:SmtpHost"];
        var port = configuration.GetValue<int?>("Email:SmtpPort");
        var username = configuration["Email:Username"];
        var password = configuration["Email:Password"];
        var sender = configuration["Email:From"];
        if (string.IsNullOrWhiteSpace(host) || port is null || string.IsNullOrWhiteSpace(username) ||
            string.IsNullOrWhiteSpace(password) || string.IsNullOrWhiteSpace(sender))
            throw new InvalidOperationException("Password reset email is not configured. Add Email SMTP settings to appsettings or environment variables.");

        using var client = new SmtpClient(host, port.Value)
        {
            EnableSsl = true,
            Credentials = new NetworkCredential(username, password)
        };
        using var message = new MailMessage(sender, recipient)
        {
            Subject = "SpendSmart password reset code",
            Body = $"Your SpendSmart password reset code is {code}. It expires in 10 minutes. If you did not request this, ignore this email."
        };
        await client.SendMailAsync(message);
        logger.LogInformation("Password reset code sent to a configured recipient.");
    }

    public async Task SendMessageAsync(string recipient, string subject, string body)
    {
        var host = configuration["Email:SmtpHost"];
        var port = configuration.GetValue<int?>("Email:SmtpPort");
        var username = configuration["Email:Username"];
        var password = configuration["Email:Password"];
        var sender = configuration["Email:From"];
        if (string.IsNullOrWhiteSpace(host) || port is null || string.IsNullOrWhiteSpace(username) ||
            string.IsNullOrWhiteSpace(password) || string.IsNullOrWhiteSpace(sender))
            throw new InvalidOperationException("Email is not configured. Add Email SMTP settings to appsettings or environment variables.");

        using var client = new SmtpClient(host, port.Value)
        {
            EnableSsl = true,
            Credentials = new NetworkCredential(username, password)
        };
        using var message = new MailMessage(sender, recipient)
        {
            Subject = subject,
            Body = body
        };
        await client.SendMailAsync(message);
        logger.LogInformation("Admin email sent to a configured recipient.");
    }
}
