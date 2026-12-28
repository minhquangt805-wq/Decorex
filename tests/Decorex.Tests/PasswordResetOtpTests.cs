using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Services;
using Decorex.Api.Shared.Adapters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class PasswordResetOtpTests(DecorexApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string Base = "/api/v1/auth/password-reset";

    [Fact]
    public async Task PasswordResetOtp_SecureResend_InvalidAttemptLimit_Expiry_AndSingleUseGrant_RevokeSessions()
    {
        var guest = factory.CreateClient();
        var email = DevelopmentDataSeeder.Customer1Email;
        var login = (await (await guest.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest(email, DevelopmentDataSeeder.DevPassword, false))).Content.ReadFromJsonAsync<AuthResponse>(Json))!;
        using var session = factory.CreateClient();
        session.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        async Task<RequestPasswordResetOtpResponse> Request(string target, string route = "request")
        {
            var response = await guest.PostAsJsonAsync($"{Base}/{route}", new RequestPasswordResetOtpRequest(target));
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<RequestPasswordResetOtpResponse>(Json))!;
        }
        Task<HttpResponseMessage> Verify(string code, string? target = null) =>
            guest.PostAsJsonAsync($"{Base}/verify", new VerifyPasswordResetOtpRequest(target ?? email, code));
        async Task Backdate(bool expire)
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var latest = await db.EmailVerificationTokens.Where(t => t.Email == email && t.Purpose == "PasswordReset")
                .OrderByDescending(t => t.CreatedAtUtc).FirstAsync();
            latest.LastSentAtUtc = DateTimeOffset.UtcNow.AddMinutes(-2);
            if (expire) latest.ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
        }
        var first = await Request(email);
        Assert.True(first.Sent);
        Assert.Matches("^[0-9]{6}$", first.DevOtp!);
        var unknown = await Request("not-an-account@example.invalid");
        Assert.True(unknown.Sent);
        Assert.Null(unknown.DevOtp);
        Assert.True(unknown.OtpExpiresAtUtc > DateTimeOffset.UtcNow);
        Assert.True(unknown.NextResendAtUtc > DateTimeOffset.UtcNow);
        var cooldown = await Request(email, "resend");
        Assert.True(cooldown.Sent);
        Assert.Null(cooldown.DevOtp);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = Assert.Single(await db.EmailVerificationTokens.Where(t => t.Email == email && t.Purpose == "PasswordReset").ToListAsync());
            Assert.NotEqual(first.DevOtp, row.CodeHash);
            Assert.Equal(64, row.CodeHash.Length);
            var outbox = await db.OutboxMessages.SingleAsync(m => m.DedupeKey == $"otp:{row.Id:N}");
            Assert.DoesNotContain(first.DevOtp!, outbox.PayloadJson);
        }
        var wrong = first.DevOtp == "000000" ? "111111" : "000000";
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.BadRequest, (await Verify(wrong)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Verify(first.DevOtp!)).StatusCode);
        await Backdate(expire: true);
        var second = await Request(email, "resend");
        Assert.NotEqual(first.DevOtp, second.DevOtp);
        Assert.Equal(HttpStatusCode.BadRequest, (await Verify(first.DevOtp!)).StatusCode);
        await Backdate(expire: true);
        Assert.Equal(HttpStatusCode.BadRequest, (await Verify(second.DevOtp!)).StatusCode);
        var third = await Request(email, "resend");
        Assert.NotNull(third.DevOtp);
        using (var scope = factory.Services.CreateScope())
        {
            var worker = scope.ServiceProvider.GetRequiredService<OperationalMaintenanceService>();
            await worker.DispatchPendingOutboxMessagesAsync(default(CancellationToken));
            var sink = scope.ServiceProvider.GetRequiredService<IEmailSender>();
            var sent = Assert.Single(sink.GetSentEmailsForDevelopment(), m => m.To == email && m.Subject.Contains("password reset verification"));
            Assert.Contains(third.DevOtp!, sent.Body);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await Verify(third.DevOtp!, "not-an-account@example.invalid")).StatusCode);
        var verified = await Verify(third.DevOtp!);
        verified.EnsureSuccessStatusCode();
        var grant = (await verified.Content.ReadFromJsonAsync<VerifyPasswordResetOtpResponse>(Json))!;
        Assert.False(string.IsNullOrWhiteSpace(grant.ResetToken));
        Assert.True(grant.ExpiresAtUtc > DateTimeOffset.UtcNow);
        Assert.Equal(HttpStatusCode.BadRequest, (await Verify(third.DevOtp!)).StatusCode);
        var body = new CompletePasswordResetOtpRequest(email, grant.ResetToken, "NewStrongOtpPass123");
        Assert.Equal(HttpStatusCode.NoContent, (await guest.PostAsJsonAsync($"{Base}/complete", body)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await guest.PostAsJsonAsync($"{Base}/complete", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await session.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest(email, DevelopmentDataSeeder.DevPassword, false))).StatusCode);
        (await guest.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, body.NewPassword, false))).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task PasswordResetOtp_ResendInvalidatesPriorVerifiedGrant_AndWrongAccountDenied()
    {
        var guest = factory.CreateClient();
        var email = DevelopmentDataSeeder.Customer2Email;
        var requested = (await (await guest.PostAsJsonAsync($"{Base}/request", new RequestPasswordResetOtpRequest(email)))
            .Content.ReadFromJsonAsync<RequestPasswordResetOtpResponse>(Json))!;
        var grant = (await (await guest.PostAsJsonAsync($"{Base}/verify", new VerifyPasswordResetOtpRequest(email, requested.DevOtp!)))
            .Content.ReadFromJsonAsync<VerifyPasswordResetOtpResponse>(Json))!;
        Assert.Equal(HttpStatusCode.BadRequest, (await guest.PostAsJsonAsync($"{Base}/complete",
            new CompletePasswordResetOtpRequest(DevelopmentDataSeeder.Customer1Email, grant.ResetToken, "NewPassword123"))).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.EmailVerificationTokens.SingleAsync(t => t.Email == email && t.Purpose == "PasswordReset");
            row.LastSentAtUtc = DateTimeOffset.UtcNow.AddMinutes(-2);
            await db.SaveChangesAsync();
        }
        var resent = (await (await guest.PostAsJsonAsync($"{Base}/resend", new RequestPasswordResetOtpRequest(email)))
            .Content.ReadFromJsonAsync<RequestPasswordResetOtpResponse>(Json))!;
        Assert.NotNull(resent.DevOtp);
        Assert.Equal(HttpStatusCode.BadRequest, (await guest.PostAsJsonAsync($"{Base}/complete",
            new CompletePasswordResetOtpRequest(email, grant.ResetToken, "NewPassword123"))).StatusCode);
    }
}
