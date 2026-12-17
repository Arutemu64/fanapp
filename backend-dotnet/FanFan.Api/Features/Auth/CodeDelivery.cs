using System.Net;
using System.Net.Mail;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Features.Auth;

public interface ICodeDelivery
{
    Task SendAsync(string email, string code, bool confirmation, CancellationToken cancellationToken);
}

internal sealed partial class CodeDelivery(IOptions<FanFanOptions> options, IWebHostEnvironment host,
    ILogger<CodeDelivery> logger) : ICodeDelivery
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Development login code {Code}")]
    private partial void DevelopmentCode(string code);

    public async Task SendAsync(string email, string code, bool confirmation, CancellationToken cancellationToken)
    {
        var mail = options.Value.Mail;
        if (host.IsDevelopment() && !mail.IsConfigured)
        {
            DevelopmentCode(code);
            return;
        }
        using var relay = new SmtpClient(mail.Host, mail.Port)
        {
            EnableSsl = true,
            Credentials = new NetworkCredential(mail.Username, mail.Password)
        };
        var subject = confirmation ? "подтвердите почту в ФАН ФАН" : "код входа в ФАН ФАН";
        var purpose = confirmation ? "для подтверждения почты" : "для входа";
        var minutes = confirmation ? 60 : 15;
        var body = $"Код {purpose} в приложении ФАН ФАН — {code}.\n\n" +
            $"Код действует {minutes} минут. Никому не сообщай его.\n\n" +
            "Если письмо пришло по ошибке, просто проигнорируй его.";
        using var message = new MailMessage(mail.Sender, email, $"{code} — {subject}", body);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(mail.Timeout));
        try
        {
            await relay.SendMailAsync(message, timeout.Token);
        }
        catch (Exception e) when (e is SmtpException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new UpstreamServiceException("EMAIL_DELIVERY_FAILED");
        }
    }
}
