using System.ComponentModel.DataAnnotations;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using OnlineShop.Application.Notifications;

namespace OnlineShop.Infrastructure.Notifications;

/// <summary>How emails leave the shop (<c>Email:Delivery</c>).</summary>
public enum EmailDelivery
{
    /// <summary>Write .eml files to <see cref="EmailOptions.PickupDirectory"/> (development, tests).</summary>
    Pickup,
    /// <summary>Send through the configured SMTP server (production).</summary>
    Smtp
}

/// <summary>Section <c>Email</c>. The SMTP password belongs in user-secrets / environment variables.</summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";

    public EmailDelivery Delivery { get; set; } = EmailDelivery.Pickup;

    [Required, EmailAddress]
    public string FromAddress { get; set; } = "no-reply@localhost";

    public string? FromName { get; set; }

    public string PickupDirectory { get; set; } = "App_Data/mail";

    public string? SmtpHost { get; set; }
    public int SmtpPort { get; set; } = 587;
    public string? SmtpUser { get; set; }
    public string? SmtpPassword { get; set; }

    /// <summary>STARTTLS on 587 / TLS on 465. Turning it off sends passwords in clear text.</summary>
    public bool SmtpUseTls { get; set; } = true;
}

/// <summary>Builds the MIME message both senders deliver, so a pickup .eml looks exactly like the real email.</summary>
internal static class MimeMessages
{
    public static MimeMessage Create(EmailOptions options, EmailMessage message)
    {
        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(options.FromName ?? string.Empty, options.FromAddress));
        mime.To.Add(MailboxAddress.Parse(message.To));
        mime.Subject = message.Subject;
        if (!string.IsNullOrWhiteSpace(message.ReplyTo) && MailboxAddress.TryParse(message.ReplyTo, out var replyTo))
            mime.ReplyTo.Add(replyTo);
        foreach (var (name, value) in message.Headers ?? new Dictionary<string, string>())
            mime.Headers.Add(name, value);
        mime.Body = new BodyBuilder { TextBody = message.TextBody, HtmlBody = message.HtmlBody }.ToMessageBody();
        return mime;
    }
}

/// <summary>Development/test delivery: each email becomes a .eml file that any mail client can open.</summary>
public sealed class PickupDirectoryEmailSender(IOptions<EmailOptions> options, TimeProvider clock) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        var directory = Path.GetFullPath(options.Value.PickupDirectory);
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, $"{clock.GetUtcNow():yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.eml");
        await MimeMessages.Create(options.Value, message).WriteToAsync(file, cancellationToken);
    }
}

/// <summary>Production delivery through any SMTP server (works with Iranian and international mail providers).</summary>
public sealed class SmtpEmailSender(IOptions<EmailOptions> options) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.SmtpHost))
            throw new InvalidOperationException("Email:SmtpHost is required when Email:Delivery is Smtp.");

        using var client = new SmtpClient();
        var security = !settings.SmtpUseTls
            ? SecureSocketOptions.None
            : settings.SmtpPort == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
        await client.ConnectAsync(settings.SmtpHost, settings.SmtpPort, security, cancellationToken);
        if (!string.IsNullOrEmpty(settings.SmtpUser))
            await client.AuthenticateAsync(settings.SmtpUser, settings.SmtpPassword ?? string.Empty, cancellationToken);
        await client.SendAsync(MimeMessages.Create(settings, message), cancellationToken);
        await client.DisconnectAsync(quit: true, cancellationToken);
    }
}
