using System.Globalization;
using System.Net;
using System.Net.Sockets;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Utils;

namespace FanFan.Api.Features.Auth;

public interface ICodeDelivery
{
    Task SendAsync(
        string email,
        string? username,
        string code,
        bool confirmation,
        CancellationToken cancellationToken
    );
}

internal sealed partial class CodeDelivery(
    IOptions<FanFanOptions> options,
    IWebHostEnvironment host,
    ILogger<CodeDelivery> logger
) : ICodeDelivery
{
    private const int ImplicitTlsPort = 465;
    private const int DisconnectTimeoutSeconds = 5;
    private const string DefaultSenderName = "ФАН ФАН";
    private const string DefaultRecipientName = "Пользователь";

    [LoggerMessage(Level = LogLevel.Information, Message = "Development login code {Code}")]
    private partial void LogDevelopmentCode(string code);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Email delivery failed via {Host}:{Port} ({ErrorType}, smtp status {StatusCode})"
    )]
    private partial void LogDeliveryFailure(
        string host,
        int port,
        string errorType,
        string statusCode
    );

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "SMTP disconnect failed after message acceptance via {Host}:{Port} ({ErrorType})"
    )]
    private partial void LogDisconnectFailure(string host, int port, string errorType);

    public async Task SendAsync(
        string email,
        string? username,
        string code,
        bool confirmation,
        CancellationToken cancellationToken
    )
    {
        var mail = options.Value.Mail;
        if (host.IsDevelopment() && !mail.IsConfigured)
        {
            LogDevelopmentCode(code);
            return;
        }

        using var message = BuildMessage(email, username, code, confirmation, mail);
        using var client = new SmtpClient { Timeout = mail.Timeout * 1000 };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(mail.Timeout));

        try
        {
            var socketOptions = ResolveSocketOptions(mail);
            await client.ConnectAsync(mail.Host, mail.Port, socketOptions, timeout.Token);
            await client.AuthenticateAsync(mail.Username, mail.Password, timeout.Token);
            await client.SendAsync(message, timeout.Token);
        }
        catch (Exception ex) when (IsDeliveryFailure(ex, cancellationToken))
        {
            var statusCode = ex is SmtpCommandException commandEx
                ? commandEx.StatusCode.ToString()
                : "none";
            LogDeliveryFailure(mail.Host, mail.Port, ex.GetType().Name, statusCode);
            throw new UpstreamServiceException(ErrorCodes.EmailDeliveryFailed);
        }

        await DisconnectSafelyAsync(client, mail);
    }

    internal static SecureSocketOptions ResolveSocketOptions(MailOptions mail) =>
        mail.Port == ImplicitTlsPort
            ? SecureSocketOptions.SslOnConnect
            : SecureSocketOptions.StartTls;

    internal static MailboxAddress ParseSender(string rawSender)
    {
        var parsed = MailboxAddress.Parse(ParserOptions.Default, rawSender);
        if (string.IsNullOrWhiteSpace(parsed.Name))
        {
            parsed.Name = DefaultSenderName;
        }

        return parsed;
    }

    internal static MimeMessage BuildMessage(
        string email,
        string? username,
        string code,
        bool confirmation,
        MailOptions mail
    )
    {
        const int minutes = EmailCodeService.CodeLifetimeMinutes;
        var subjectSuffix = confirmation ? "подтверди почту в ФАН ФАН" : "код входа в ФАН ФАН";
        var sender = ParseSender(mail.Sender);
        var recipientName = string.IsNullOrWhiteSpace(username) ? DefaultRecipientName : username;

        var message = new MimeMessage();
        message.From.Add(sender);
        message.To.Add(new MailboxAddress(recipientName, email));
        message.Subject = $"{code}\u00A0— {subjectSuffix}";
        message.MessageId = MimeUtils.GenerateMessageId(sender.Domain);
        message.Headers.Add("Auto-Submitted", "auto-generated");

        var bodyBuilder = new BodyBuilder
        {
            TextBody = BuildPlainTextBody(username, code, minutes, confirmation),
            HtmlBody = BuildHtmlBody(username, code, minutes, confirmation),
        };
        message.Body = bodyBuilder.ToMessageBody();
        return message;
    }

    private static bool IsDeliveryFailure(Exception ex, CancellationToken callerToken) =>
        ex
            is SmtpCommandException
                or SmtpProtocolException
                or AuthenticationException
                or SslHandshakeException
                or NotSupportedException
                or IOException
                or SocketException
        || (ex is OperationCanceledException && !callerToken.IsCancellationRequested);

    private async Task DisconnectSafelyAsync(SmtpClient client, MailOptions mail)
    {
        using var disconnectTimeout = new CancellationTokenSource(
            TimeSpan.FromSeconds(DisconnectTimeoutSeconds)
        );
        try
        {
            await client.DisconnectAsync(quit: true, disconnectTimeout.Token);
        }
        catch (Exception ex)
            when (ex
                    is SmtpCommandException
                        or SmtpProtocolException
                        or IOException
                        or SocketException
                        or OperationCanceledException
            )
        {
            LogDisconnectFailure(mail.Host, mail.Port, ex.GetType().Name);
        }
    }

    internal static string PluralizeMinutes(int count)
    {
        var mod100 = count % 100;
        var mod10 = count % 10;
        if (mod100 is >= 11 and <= 14)
        {
            return "минут";
        }

        return mod10 switch
        {
            1 => "минуту",
            2 or 3 or 4 => "минуты",
            _ => "минут",
        };
    }

    internal static string BuildPlainTextBody(
        string? username,
        string code,
        int minutes,
        bool confirmation
    )
    {
        var greeting = string.IsNullOrWhiteSpace(username) ? "Привет!" : $"Привет, {username}!";
        var instruction = confirmation
            ? "Введи этот код в приложении ФАН ФАН, чтобы подтвердить свою почту и завершить настройку аккаунта:"
            : "Введи этот код на экране входа, чтобы войти в приложение ФАН ФАН:";
        var minuteWord = PluralizeMinutes(minutes);

        return string.Join(
            "\n",
            greeting,
            string.Empty,
            instruction,
            string.Empty,
            $"    {code}",
            string.Empty,
            $"Код действует {minutes.ToString(CultureInfo.InvariantCulture)} {minuteWord}. Никому не сообщай его.",
            string.Empty,
            "Если это письмо пришло по ошибке, просто проигнорируй его.",
            string.Empty,
            "—",
            "Приложение ФАН ФАН",
            "Это автоматическое письмо, отвечать на него не нужно."
        );
    }

    internal static string BuildHtmlBody(
        string? username,
        string code,
        int minutes,
        bool confirmation
    )
    {
        var title = confirmation ? "Подтверждение почты" : "Вход в ФАН ФАН";
        var codeLabel = confirmation ? "Код подтверждения" : "Код входа";
        var instruction = confirmation
            ? "Введи этот код в приложении ФАН ФАН, чтобы подтвердить свою почту и завершить настройку аккаунта."
            : "Введи этот код на экране входа, чтобы войти в приложение ФАН ФАН.";
        var minuteWord = PluralizeMinutes(minutes);
        var minutesText = minutes.ToString(CultureInfo.InvariantCulture);
        var encodedCode = WebUtility.HtmlEncode(code);
        var greetingHtml = string.IsNullOrWhiteSpace(username)
            ? "Привет!"
            : $"Привет, <strong style=\"color:#111827;\">{WebUtility.HtmlEncode(username)}</strong>!";

        return $$"""
            <!doctype html>
            <html lang="ru">
            <head>
                <meta charset="utf-8" />
                <meta name="viewport" content="width=device-width, initial-scale=1.0" />
                <meta name="color-scheme" content="light only" />
                <meta name="supported-color-schemes" content="light only" />
                <title>{{title}}</title>
            </head>
            <body style="margin:0; padding:0; background-color:#f9fafb; font-family:'Inter', -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, Helvetica, Arial, sans-serif; color:#111827;">
                <div style="display:none; max-height:0; overflow:hidden; opacity:0; mso-hide:all;">
                    {{codeLabel}}: {{encodedCode}}. Действует {{minutesText}} {{minuteWord}}.
                </div>
                <table role="presentation" cellpadding="0" cellspacing="0" border="0" width="100%" style="width:100%; border-collapse:collapse; background-color:#f9fafb;">
                    <tr>
                        <td style="padding:40px 16px;">
                            <table role="presentation" cellpadding="0" cellspacing="0" border="0" width="100%" style="max-width:480px; margin:0 auto; border-collapse:collapse;">
                                <tr>
                                    <td style="padding:0 8px 20px; text-align:center;">
                                        <span style="font-family:'Unbounded', 'Inter', -apple-system, sans-serif; font-size:22px; line-height:28px; font-weight:800; letter-spacing:0.02em; color:#d61450;">ФАН&nbsp;ФАН</span>
                                    </td>
                                </tr>
                                <tr>
                                    <td style="padding:32px; background-color:#ffffff; border:1px solid #e5e7eb; border-radius:16px;">
                                        <h1 style="margin:0 0 20px; font-family:'Unbounded', 'Inter', -apple-system, sans-serif; font-size:22px; line-height:30px; font-weight:700; color:#111827;">{{title}}</h1>
                                        <p style="margin:0 0 12px; font-size:15px; line-height:24px; color:#374151;">{{greetingHtml}}</p>
                                        <p style="margin:0 0 24px; font-size:15px; line-height:24px; color:#4b5563;">{{instruction}}</p>
                                        <table role="presentation" cellpadding="0" cellspacing="0" border="0" width="100%" style="border-collapse:collapse; margin:0 0 24px;">
                                            <tr>
                                                <td style="padding:20px; background-color:#f9fafb; border:1px solid #e5e7eb; border-radius:12px; text-align:center;">
                                                    <div style="font-size:12px; line-height:16px; font-weight:600; letter-spacing:0.08em; text-transform:uppercase; color:#6b7280;">{{codeLabel}}</div>
                                                    <div style="margin-top:8px; font-family:'Unbounded', 'Inter', -apple-system, sans-serif; font-size:36px; line-height:44px; font-weight:800; letter-spacing:0.16em; color:#111827;">{{encodedCode}}</div>
                                                </td>
                                            </tr>
                                        </table>
                                        <p style="margin:0 0 8px; font-size:14px; line-height:22px; color:#4b5563;">Код действует <strong>{{minutesText}}</strong> {{minuteWord}}. Никому не сообщай его.</p>
                                        <p style="margin:0; font-size:13px; line-height:20px; color:#9ca3af;">Если это письмо пришло по ошибке, просто проигнорируй его.</p>
                                    </td>
                                </tr>
                                <tr>
                                    <td style="padding:20px 8px 0; text-align:center; font-size:12px; line-height:18px; color:#9ca3af;">Приложение ФАН ФАН · автоматическое письмо, отвечать на него не нужно</td>
                                </tr>
                            </table>
                        </td>
                    </tr>
                </table>
            </body>
            </html>
            """;
    }
}
