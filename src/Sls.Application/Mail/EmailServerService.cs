using System.Net.Mail;
using SmtpClient = MailKit.Net.Smtp.SmtpClient;
using System.Text.RegularExpressions;
using MailKit;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using MimeKit;
using Sls.Application.Editing;
using Sls.Application.Security;
using Sls.Domain;
using Sls.Infrastructure;

namespace Sls.Application.Mail;

/// <summary>The mail server as the page shows it. The password is never in it: only whether one is stored (Q-47).</summary>
public sealed record EmailServerView(
    string SmtpHost, int SmtpPort, bool UseTls, string? Username, string? PasswordSecretName, bool HasStoredPassword,
    string FromAddress, string? FromDisplayName, string? ReplyToAddress, bool IsActive, byte[]? RowVersion);

/// <param name="NewPassword">Typed to set or replace the password; empty keeps the one on file.</param>
/// <param name="ClearPassword">Removes the stored password.</param>
public sealed record EmailServerEdit(
    string SmtpHost, int SmtpPort, bool UseTls, string? Username, string? PasswordSecretName, string FromAddress,
    string? FromDisplayName, string? ReplyToAddress, bool IsActive, string? NewPassword, bool ClearPassword, byte[]? RowVersion);

public sealed record EmailMessage(string To, string Subject, string Body, bool IsHtml = false);

/// <summary>Whether a send worked. <paramref name="Problem"/> is plain words for staff and never holds the password.</summary>
public sealed record EmailSendResult(bool Sent, string? Problem)
{
    public static EmailSendResult Ok { get; } = new(true, null);
    public static EmailSendResult Failed(string problem) => new(false, problem);
}

/// <summary>Sends an email through the one shared mail server (Q-28, Q-43). Late emails and change notices use it.</summary>
public interface IEmailSender
{
    Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken ct = default);
}

/// <summary>
/// The Email Server Settings page (docs/02-data-model.md "EmailServerSetting", docs/05-website-pages.md) and the sender
/// that uses it. Administrators only. The password is write-only: it is encrypted on save and never read back to a
/// screen, the API or a log. In test and production the password lives in the password vault instead, and the row
/// holds only its name (<see cref="EmailServerSetting.PasswordSecretName"/>), looked up as a configuration setting
/// that the host fills from the vault (an environment variable on AWS).
/// </summary>
public class EmailServerService(
    IDbContextFactory<SlsDbContext> dbFactory, IFieldPermissionService permissions, ISensitiveDataProtector protector,
    IConfiguration configuration) : IEmailSender
{
    private static readonly Regex SecretName = new("^[A-Za-z0-9_:./-]{1,200}$", RegexOptions.Compiled);

    public async Task<EmailServerView?> GetAsync(CancellationToken ct = default)
    {
        await RequireAdminAsync("see the email server settings", ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var row = await db.EmailServerSettings.AsNoTracking().SingleOrDefaultAsync(ct);
        return row is null ? null : new EmailServerView(row.SmtpHost, row.SmtpPort, row.UseTls, row.Username, row.PasswordSecretName,
            row.PasswordEncrypted is { Length: > 0 }, row.FromAddress, row.FromDisplayName, row.ReplyToAddress, row.IsActive, row.RowVersion);
    }

    public async Task SaveAsync(EmailServerEdit edit, CancellationToken ct = default)
    {
        await RequireAdminAsync("change the email server settings", ct);
        var host = edit.SmtpHost.Trim();
        var from = edit.FromAddress.Trim();
        var replyTo = Blank(edit.ReplyToAddress);
        var secret = Blank(edit.PasswordSecretName);
        var problems = new List<string>();
        if (host.Length == 0) problems.Add("Server address is required.");
        else if (host.Length > 255 || host.Any(char.IsWhiteSpace)) problems.Add("Server address can't have spaces and can be at most 255 characters.");
        if (edit.SmtpPort is < 1 or > 65535) problems.Add("Port must be from 1 to 65535.");
        if (!edit.UseTls && !IsLoopback(host)) problems.Add("Email must use a secure connection (TLS). Turning it off is allowed only for a mail catcher on this same computer (localhost).");
        if (from.Length == 0) problems.Add("From address is required.");
        else if (!IsAddress(from)) problems.Add("From address isn't a valid email address.");
        if (replyTo is not null && !IsAddress(replyTo)) problems.Add("Reply-to address isn't a valid email address.");
        if (secret is not null && !SecretName.IsMatch(secret)) problems.Add("Password name can have letters, digits and . _ : / - only, up to 200 characters.");
        if ((edit.FromDisplayName?.Trim().Length ?? 0) > 100) problems.Add("From name can be at most 100 characters.");
        if ((edit.Username?.Trim().Length ?? 0) > 255) problems.Add("Login can be at most 255 characters.");
        if (!string.IsNullOrEmpty(edit.NewPassword) && edit.ClearPassword) problems.Add("Type a new password or tick remove, not both.");
        EntityEditing.ThrowIfAny(problems);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var row = await db.EmailServerSettings.SingleOrDefaultAsync(ct);
        var isNew = row is null;
        row ??= db.EmailServerSettings.Add(new EmailServerSetting()).Entity;
        if (!isNew && edit.RowVersion is not null) db.Entry(row).Property(r => r.RowVersion).OriginalValue = edit.RowVersion;
        row.SmtpHost = host;
        row.SmtpPort = edit.SmtpPort;
        row.UseTls = edit.UseTls;
        row.Username = Blank(edit.Username);
        row.PasswordSecretName = secret;
        row.FromAddress = from;
        row.FromDisplayName = Blank(edit.FromDisplayName);
        row.ReplyToAddress = replyTo;
        row.IsActive = edit.IsActive;
        if (edit.ClearPassword) row.PasswordEncrypted = null;
        else if (!string.IsNullOrEmpty(edit.NewPassword)) row.PasswordEncrypted = protector.Protect(edit.NewPassword);
        await EntityEditing.SaveAsync(db, ct);
    }

    /// <summary>Sends one test message to <paramref name="toAddress"/> so an administrator can see the settings work.</summary>
    public async Task<EmailSendResult> SendTestAsync(string toAddress, CancellationToken ct = default)
    {
        await RequireAdminAsync("send a test email", ct);
        if (!IsAddress(toAddress.Trim())) return EmailSendResult.Failed("That isn't a valid email address.");
        return await SendAsync(new EmailMessage(toAddress.Trim(), "Pegasus test email",
            "This is a test message from Pegasus. If you can read it, the email server settings work."), ct);
    }

    public async Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var s = await db.EmailServerSettings.AsNoTracking().SingleOrDefaultAsync(ct);
        if (s is null) return EmailSendResult.Failed("The email server isn't set up yet (Email Server Settings page).");
        if (!s.IsActive) return EmailSendResult.Failed("Email sending is turned off on the Email Server Settings page.");
        // A row saved before this rule (or edited in the database) is still not allowed to send mail in the clear to another computer.
        if (!s.UseTls && !IsLoopback(s.SmtpHost)) return EmailSendResult.Failed("Email must use a secure connection (TLS). Tick the secure connection box on the Email Server Settings page.");
        if (!IsAddress(message.To)) return EmailSendResult.Failed($"{message.To} isn't a valid email address.");

        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(s.FromDisplayName ?? "", s.FromAddress));
        mime.To.Add(MailboxAddress.Parse(message.To));
        if (s.ReplyToAddress is { Length: > 0 } replyTo) mime.ReplyTo.Add(MailboxAddress.Parse(replyTo));
        mime.Subject = message.Subject;
        mime.Body = new TextPart(message.IsHtml ? "html" : "plain") { Text = message.Body };

        try
        {
            using var client = new SmtpClient { Timeout = 20_000 };
            var security = !s.UseTls ? SecureSocketOptions.None : s.SmtpPort == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
            await client.ConnectAsync(s.SmtpHost, s.SmtpPort, security, ct);
            if (s.Username is { Length: > 0 } user && Password(s) is { } password)
                await client.AuthenticateAsync(user, password, ct);
            await client.SendAsync(mime, ct);
            await client.DisconnectAsync(true, ct);
            return EmailSendResult.Ok;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Plain words for the page and the retry log. The message never holds the password (MailKit doesn't put it there).
            return EmailSendResult.Failed($"The email server refused or couldn't be reached: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>The stored (encrypted) password, else the vault's, which the host puts in the setting named by the row.</summary>
    private string? Password(EmailServerSetting s) =>
        s.PasswordEncrypted is { Length: > 0 } data ? protector.Unprotect(data)
        : s.PasswordSecretName is { Length: > 0 } name ? configuration[name] : null;

    private async Task RequireAdminAsync(string what, CancellationToken ct)
    {
        if (!(await permissions.GetForCurrentUserAsync(ct)).IsAdmin) throw new FieldPermissionException([what + " (administrators only)"]);
    }

    /// <summary>True only for this computer itself (a local mail catcher in development): nothing leaves the machine, so no TLS is needed.</summary>
    internal static bool IsLoopback(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || (System.Net.IPAddress.TryParse(host, out var ip) && System.Net.IPAddress.IsLoopback(ip));

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static bool IsAddress(string text) =>
        MailAddress.TryCreate(text, out var a) && a.Address == text && text.Contains('@') && text.Length <= 254;
}
