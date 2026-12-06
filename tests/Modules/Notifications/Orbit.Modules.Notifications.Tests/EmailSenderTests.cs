using System.Net;
using System.Net.Mail;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Orbit.Modules.Notifications.Channels;

namespace Orbit.Modules.Notifications.Tests;

public sealed class EmailSenderTests
{
    [Fact]
    public async Task SmtpEmailSender_ClassifiesTransientAndPermanentSmtpFailures()
    {
        EmailOptions options = new()
        {
            Provider = EmailProviderKind.Smtp,
            FromAddress = "no-reply@orbit.example",
            FromName = "Orbit Market",
            SmtpHost = "smtp.local",
            SmtpPort = 587,
        };
        EmailMessage message = new("user@example.com", "Verify", "<p>Hi</p>", "en", Guid.CreateVersion7());

        FakeSmtpTransport transientTransport = new(_ => throw new SmtpException(SmtpStatusCode.ServiceNotAvailable, "421 Try again later"));
        EmailSender transientSender = CreateSender(options, transientTransport, new StubHttpHandler(HttpStatusCode.OK));

        EmailSendResult transientResult = await transientSender.SendAsync(message, TestContext.Current.CancellationToken);
        Assert.Equal(EmailDeliveryOutcome.TransientFailure, transientResult.Outcome);

        FakeSmtpTransport permanentTransport = new(_ => throw new SmtpException(SmtpStatusCode.MailboxUnavailable, "550 User unknown"));
        EmailSender permanentSender = CreateSender(options, permanentTransport, new StubHttpHandler(HttpStatusCode.OK));

        EmailSendResult permanentResult = await permanentSender.SendAsync(message, TestContext.Current.CancellationToken);
        Assert.Equal(EmailDeliveryOutcome.PermanentFailure, permanentResult.Outcome);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, nameof(EmailDeliveryOutcome.Sent))]
    [InlineData(HttpStatusCode.TooManyRequests, nameof(EmailDeliveryOutcome.TransientFailure))]
    [InlineData(HttpStatusCode.ServiceUnavailable, nameof(EmailDeliveryOutcome.TransientFailure))]
    [InlineData(HttpStatusCode.BadRequest, nameof(EmailDeliveryOutcome.PermanentFailure))]
    public async Task SesEmailSender_MapsHttpStatusToDeliveryOutcome(
        HttpStatusCode statusCode,
        string expectedOutcomeName)
    {
        EmailDeliveryOutcome expectedOutcome = Enum.Parse<EmailDeliveryOutcome>(expectedOutcomeName);
        EmailOptions options = new()
        {
            Provider = EmailProviderKind.Ses,
            FromAddress = "no-reply@orbit.example",
            FromName = "Orbit Market",
            SesEndpoint = "https://email.me-central-1.amazonaws.com",
            SesRegion = "me-central-1",
        };
        StubHttpHandler handler = new(statusCode);
        EmailSender sender = CreateSender(options, new FakeSmtpTransport(_ => Task.CompletedTask), handler);
        EmailMessage message = new("vendor@example.com", "طلبك قيد المراجعة", "<div dir=\"rtl\">مرحبا</div>", "ar", Guid.CreateVersion7());

        EmailSendResult result = await sender.SendAsync(message, TestContext.Current.CancellationToken);

        Assert.Equal(expectedOutcome, result.Outcome);
        Assert.Equal(1, handler.CallCount);
        Assert.EndsWith("/v2/email/outbound-emails", handler.LastRequestUri?.AbsolutePath, StringComparison.Ordinal);
    }

    private static EmailSender CreateSender(EmailOptions options, ISmtpTransport smtpTransport, HttpMessageHandler httpHandler)
    {
        IOptions<EmailOptions> wrapped = Options.Create(options);
        SmtpEmailSender smtp = new(smtpTransport, wrapped);
        SesEmailSender ses = new(new HttpClient(httpHandler), wrapped);
        return new EmailSender(smtp, ses, wrapped, NullLogger<EmailSender>.Instance);
    }

    private sealed class FakeSmtpTransport(Func<MailMessage, Task> onSend) : ISmtpTransport
    {
        public Task SendAsync(MailMessage message, EmailOptions options, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return onSend(message);
        }
    }

    private sealed class StubHttpHandler(HttpStatusCode statusCode) : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        public Uri? LastRequestUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            LastRequestUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(statusCode)
            {
                Content = new StringContent("{\"MessageId\":\"ses-123\"}", Encoding.UTF8, "application/json"),
            });
        }
    }
}
