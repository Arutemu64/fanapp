using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using System.Text;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Features.Auth;

public interface ICodeDelivery
{
    Task SendAsync(
        string email,
        string? username,
        string code,
        bool confirmation,
        CancellationToken cancellationToken);
}

internal sealed partial class CodeDelivery(
    IOptions<FanFanOptions> options,
    IWebHostEnvironment host,
    ILogger<CodeDelivery> logger) : ICodeDelivery
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Development login code {Code}")]
    private partial void LogDevelopmentCode(string code);

    public async Task SendAsync(
        string email,
        string? username,
        string code,
        bool confirmation,
        CancellationToken cancellationToken)
    {
        var mail = options.Value.Mail;
        if (host.IsDevelopment() && !mail.IsConfigured)
        {
            LogDevelopmentCode(code);
            return;
        }

        var minutes = confirmation ? 60 : 15;
        var subjectSuffix = confirmation ? "подтверди почту в ФАН ФАН" : "код входа в ФАН ФАН";
        var textBody = BuildPlainTextBody(username, code, minutes, confirmation);
        var htmlBody = BuildHtmlBody(username, code, minutes, confirmation);

        using var relay = new SmtpClient(mail.Host, mail.Port)
        {
            EnableSsl = true,
            Credentials = new NetworkCredential(mail.Username, mail.Password),
        };

        var recipient = new MailAddress(email, string.IsNullOrWhiteSpace(username) ? "Пользователь" : username, Encoding.UTF8);
        var sender = new MailAddress(mail.Sender, "ФАН ФАН", Encoding.UTF8);
        using var message = new MailMessage(sender, recipient)
        {
            Subject = $"{code}\u00A0— {subjectSuffix}",
            SubjectEncoding = Encoding.UTF8,
            BodyEncoding = Encoding.UTF8,
            Body = textBody,
        };
        message.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(textBody, Encoding.UTF8, MediaTypeNames.Text.Plain));
        message.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(htmlBody, Encoding.UTF8, MediaTypeNames.Text.Html));

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(mail.Timeout));
        try
        {
            await relay.SendMailAsync(message, timeout.Token);
        }
        catch (Exception ex) when (ex is SmtpException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new UpstreamServiceException(ErrorCodes.EmailDeliveryFailed);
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

    internal static string BuildPlainTextBody(string? username, string code, int minutes, bool confirmation)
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
            "Это автоматическое письмо, отвечать на него не нужно.");
    }

    internal static string BuildHtmlBody(string? username, string code, int minutes, bool confirmation)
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
