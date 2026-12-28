using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class Wave2B_SessionCookieAndSignalRRevocationTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _guest;

    public Wave2B_SessionCookieAndSignalRRevocationTests(DecorexApiFactory factory)
    {
        _factory = factory;
        _guest = factory.CreateClient();
    }

    private async Task<(HttpClient Client, AuthResponse Auth)> LoginJwtAsync(string email)
    {
        var resp = await _guest.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, DevelopmentDataSeeder.DevPassword, false));
        resp.EnsureSuccessStatusCode();
        var auth = await resp.Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return (client, auth);
    }

    private static async Task SendSignalRAsync(WebSocket ws, object payload, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(payload) + "\u001e";
        var bytes = Encoding.UTF8.GetBytes(json);
        await ws.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);
    }

    private static async Task<string?> ReceiveSignalRFrameAsync(WebSocket ws, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        var buf = new byte[8192];
        var sb = new StringBuilder();
        try
        {
            while (!cts.IsCancellationRequested)
            {
                var res = await ws.ReceiveAsync(buf, cts.Token);
                if (res.MessageType == WebSocketMessageType.Close) return null;
                sb.Append(Encoding.UTF8.GetString(buf, 0, res.Count));
                if (sb.ToString().Contains('\u001e')) return sb.ToString();
            }
        }
        catch (OperationCanceledException) { return null; }
        catch (WebSocketException) { return null; }
        return null;
    }

    [Fact]
    public async Task Wave2B_CookieSession_RevokesImmediately_And_MissingSidJwtFailsClosed()
    {
        // 1. Cookie session revoked immediately when its sid is revoked (NO 30-min SecurityStamp delay!)
        var cookieClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var loginResp = await cookieClient.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest(DevelopmentDataSeeder.Customer2Email, DevelopmentDataSeeder.DevPassword, IssueCookie: true));
        loginResp.EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await cookieClient.GetAsync("/api/v1/auth/me")).StatusCode);

        // Fetch CSRF token & revoke current session via cookie
        var sessions = await cookieClient.GetFromJsonAsync<List<UserSessionDto>>("/api/v1/auth/sessions", JsonOpts);
        var currentSession = sessions!.First(s => s.IsCurrent);
        var csrf = await cookieClient.GetFromJsonAsync<CsrfTokenResponse>("/api/v1/auth/csrf-token", JsonOpts);

        using var revReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/auth/sessions/{currentSession.SessionId}/revoke");
        revReq.Headers.Add(csrf!.HeaderName, csrf.Token);
        (await cookieClient.SendAsync(revReq)).EnsureSuccessStatusCode();

        // Cookie MUST IMMEDIATELY fail with 401!
        Assert.Equal(HttpStatusCode.Unauthorized, (await cookieClient.GetAsync("/api/v1/auth/me")).StatusCode);

        // 2. JWT missing `sid` claim MUST fail closed (401)!
        var (_, validAuth) = await LoginJwtAsync(DevelopmentDataSeeder.Customer1Email);
        var handler = new JwtSecurityTokenHandler();
        var parsed = handler.ReadJwtToken(validAuth.AccessToken);
        var claimsWithoutSid = parsed.Claims.Where(c => c.Type != "sid").ToList();
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes("dev-only-jwt-signing-key-replace-in-production-32chars!"));
        var noSidToken = handler.WriteToken(new JwtSecurityToken(
            issuer: parsed.Issuer,
            audience: parsed.Audiences.First(),
            claims: claimsWithoutSid,
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256)));

        var noSidClient = _factory.CreateClient();
        noSidClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", noSidToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await noSidClient.GetAsync("/api/v1/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Wave2B_ActiveSignalRCircuit_ReceivesBeforeRevoke_And_AbortsImmediatelyWithoutLeakAfterRevoke()
    {
        var (seller, _) = await LoginJwtAsync(DevelopmentDataSeeder.SellerEmail);
        var (customer1, auth1) = await LoginJwtAsync(DevelopmentDataSeeder.Customer1Email);
        var conv = await customer1.GetFromJsonAsync<SupportConversationDto>("/api/v1/support/my-conversation", JsonOpts);

        // Connect a REAL SignalR WebSocket client to /hubs/commerce
        var wsClient = _factory.Server.CreateWebSocketClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var ws = await wsClient.ConnectAsync(
            new Uri($"ws://localhost/hubs/commerce?access_token={Uri.EscapeDataString(auth1.AccessToken)}"), cts.Token);

        // SignalR JSON protocol handshake
        await SendSignalRAsync(ws, new { protocol = "json", version = 1 }, cts.Token);
        var handshake = await ReceiveSignalRFrameAsync(ws, TimeSpan.FromSeconds(3));
        Assert.NotNull(handshake);

        // Join private support conversation group
        await SendSignalRAsync(ws, new { type = 1, invocationId = "1", target = "JoinSupportConversationGroup", arguments = new[] { conv!.Id.ToString() } }, cts.Token);
        var joinAck = await ReceiveSignalRFrameAsync(ws, TimeSpan.FromSeconds(3));
        Assert.NotNull(joinAck);

        // Seller sends message #1 -> active circuit MUST receive it!
        (await seller.PostAsJsonAsync($"/api/v1/support/conversations/{conv.Id}/messages",
            new SendSupportMessageRequest("HELLO-BEFORE-REVOKE", null, $"sr-1-{Guid.NewGuid():N}"))).EnsureSuccessStatusCode();
        var msg1Frame = await ReceiveSignalRFrameAsync(ws, TimeSpan.FromSeconds(3));
        Assert.NotNull(msg1Frame);
        Assert.Contains("HELLO-BEFORE-REVOKE", msg1Frame!);

        // Revoke Customer1's active session!
        var sessions = await customer1.GetFromJsonAsync<List<UserSessionDto>>("/api/v1/auth/sessions", JsonOpts);
        var currentSid = sessions!.First(s => s.IsCurrent).SessionId;
        (await customer1.PostAsync($"/api/v1/auth/sessions/{currentSid}/revoke", null)).EnsureSuccessStatusCode();

        // Seller sends message #2 AFTER revoke -> revoked circuit MUST NOT receive it!
        (await seller.PostAsJsonAsync($"/api/v1/support/conversations/{conv.Id}/messages",
            new SendSupportMessageRequest("SECRET-AFTER-REVOKE", null, $"sr-2-{Guid.NewGuid():N}"))).EnsureSuccessStatusCode();

        var leakedFrame = await ReceiveSignalRFrameAsync(ws, TimeSpan.FromMilliseconds(800));
        Assert.True(leakedFrame is null || !leakedFrame.Contains("SECRET-AFTER-REVOKE"),
            $"Revoked SignalR connection leaked private message: {leakedFrame}");
    }
}
