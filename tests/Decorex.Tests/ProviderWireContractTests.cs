using System.Net;
using System.Net.Http.Json;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using Decorex.Api.Contracts;
using Decorex.Api.Shared.Adapters;
using Microsoft.Extensions.Options;

namespace Decorex.Tests;

public sealed class SmtpWireContractTests
{
    private sealed class CaptureWire : ISmtpWireSender
    {
        public int Calls { get; private set; }
        public bool FailAmbiguous { get; set; }
        public Task SendAsync(SmtpClient client, MailMessage message, CancellationToken ct)
        {
            Calls++;
            Assert.True(client.EnableSsl);
            Assert.False(client.UseDefaultCredentials);
            Assert.Equal("smtp.synthetic.invalid", client.Host);
            Assert.Equal(587, client.Port);
            Assert.Equal("synthetic-smtp@example.invalid", ((NetworkCredential)client.Credentials!).UserName);
            Assert.Equal("synthetic-sender@example.invalid", message.From!.Address);
            Assert.Equal("synthetic-recipient@example.invalid", Assert.Single(message.To).Address);
            Assert.Contains("123456", message.Body);
            Assert.Equal("Mã xác nhận", message.Subject);
            Assert.False(message.IsBodyHtml);
            if (FailAmbiguous) throw new SmtpException(SmtpStatusCode.GeneralFailure);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Smtp_ExplicitStartTls_RecipientUtf8_AndAmbiguousOutcome()
    {
        var fake = new CaptureWire();
        var cfg = new LiveProviderSettings { SmtpHost = "smtp.synthetic.invalid", SmtpPort = 587,
            SmtpUsername = "synthetic-smtp@example.invalid", SmtpPassword = "synthetic-only",
            SmtpFromAddress = "synthetic-sender@example.invalid" };
        var adapter = new SmtpEmailAdapter(Options.Create(cfg), fake);
        await adapter.SendAsync("synthetic-recipient@example.invalid", "Mã xác nhận", "Mã thử nghiệm 123456", default);
        Assert.Equal(1, fake.Calls);
        fake.FailAmbiguous = true;
        await Assert.ThrowsAsync<EmailDeliveryUnknownException>(() => adapter.SendAsync("synthetic-recipient@example.invalid", "Mã xác nhận", "Mã thử nghiệm 123456", default));
        cfg.SmtpPassword = "";
        await Assert.ThrowsAsync<Decorex.Api.Shared.ExternalProviderException>(() => adapter.SendAsync("synthetic-recipient@example.invalid", "Mã xác nhận", "Mã thử nghiệm 123456", default));
        Assert.Equal(2, fake.Calls);
    }
    [Fact]
    public async Task RealSmtpTransport_RefusesNonTlsLoopbackServerWithoutSendingCredentialsOrMessage()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transcript = new List<string>();
        var sink = Task.Run(async () =>
        {
            using var peer = await listener.AcceptTcpClientAsync(timeout.Token);
            using var stream = peer.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            using var writer = new StreamWriter(stream, Encoding.ASCII, leaveOpen: true) { NewLine = "\r\n", AutoFlush = true };
            await writer.WriteLineAsync("220 synthetic-loopback ESMTP");
            var command = await reader.ReadLineAsync(timeout.Token);
            if (command is not null) transcript.Add(command);
            // Do not advertise STARTTLS: a correct TLS-required client cannot authenticate or send a body.
            await writer.WriteLineAsync("250 synthetic-loopback");
            try
            {
                while ((command = await reader.ReadLineAsync(timeout.Token)) is not null)
                {
                    transcript.Add(command);
                    if (command.StartsWith("QUIT", StringComparison.OrdinalIgnoreCase)) { await writer.WriteLineAsync("221 bye"); break; }
                    await writer.WriteLineAsync("500 command unsupported");
                }
            }
            catch (IOException ex) when (ex.InnerException is System.Net.Sockets.SocketException { SocketErrorCode: System.Net.Sockets.SocketError.ConnectionReset })
            { /* A TLS-required SMTP client may abort the connection instead of sending QUIT. */ }
        }, timeout.Token);
        var adapter = new SmtpEmailAdapter(Options.Create(new LiveProviderSettings
        { SmtpHost = "127.0.0.1", SmtpPort = port, SmtpUsername = "synthetic-user", SmtpPassword = "synthetic-only", SmtpFromAddress = "synthetic-sender@example.invalid" }));
        await Assert.ThrowsAnyAsync<Decorex.Api.Shared.ExternalProviderException>(() => adapter.SendAsync("synthetic-recipient@example.invalid", "Synthetic", "Do not transmit before TLS", timeout.Token));
        try { await sink.WaitAsync(TimeSpan.FromSeconds(2)); } catch (TimeoutException) { timeout.Cancel(); try { await sink; } catch (OperationCanceledException) { } }
        Assert.Contains(transcript, line => line.StartsWith("EHLO", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(transcript, line => line.StartsWith("AUTH", StringComparison.OrdinalIgnoreCase) || line.StartsWith("MAIL FROM", StringComparison.OrdinalIgnoreCase) || line.StartsWith("DATA", StringComparison.OrdinalIgnoreCase));
    }

}

[Collection("DecorexPostgres")]
public sealed class ProviderWireContractTests(DecorexApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task SePay_DocumentedNumericId_SuccessAck_AndReplay()
    {
        var guest = factory.CreateClient();
        const string body = """{"id":92704,"gateway":"Synthetic","transactionDate":"2026-12-28 10:00:00","accountNumber":"0000000000","subAccount":"","code":"UNMATCHED-FIXTURE","content":"UNMATCHED-FIXTURE","transferType":"in","description":"synthetic","transferAmount":10000,"referenceCode":"FIXTURE"}""";
        async Task<JsonDocument> Send(string payload)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay") { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
            request.Headers.Add("Authorization", "Apikey test-sepay-secret-123");
            var response = await guest.SendAsync(request); response.EnsureSuccessStatusCode();
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        }
        using var first = await Send(body);
        Assert.True(first.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("PreservedAsUnmatched", first.RootElement.GetProperty("status").GetString());
        using var second = await Send(body.Replace("92704", "\"92704\""));
        Assert.True(second.RootElement.GetProperty("success").GetBoolean());
        Assert.True(second.RootElement.GetProperty("duplicateIgnored").GetBoolean());
        var realAdapter = new SePayPaymentAdapter(Options.Create(new ProviderOptions { SePayWebhookSecret = "synthetic-test-secret-only" }),
            Options.Create(new LiveProviderSettings { SePayBankAccountNumber = "0000000000", SePayBankCode = "Synthetic" }));
        Assert.True(realAdapter.VerifyRecipientAccount("0000000000"));
        Assert.False(realAdapter.VerifyRecipientAccount("9999999999"));
        Assert.False(realAdapter.VerifyRecipientAccount(null));
    }
}
