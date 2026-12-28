using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Shared.Adapters;
using Decorex.Api.Shared.Hubs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class Wave3D_SignalRHandshakeRevokeRaceTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _guest;
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public Wave3D_SignalRHandshakeRevokeRaceTests(DecorexApiFactory factory)
    {
        _factory = factory;
        _guest = factory.CreateClient();
    }

    private async Task<(HttpClient Client, AuthResponse Auth)> LoginJwtAsync(string email)
    {
        var resp = await _guest.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, DevelopmentDataSeeder.DevPassword, false));
        resp.EnsureSuccessStatusCode();
        var auth = (await resp.Content.ReadFromJsonAsync<AuthResponse>(JsonOpts))!;
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return (client, auth);
    }

    [Fact]
    public async Task Wave3D_SignalR_RevokeLandingBetweenInitialCheckAndRegister_AbortsViaPostJoinRecheckWithZeroLeak()
    {
        var registry = _factory.Services.GetRequiredService<ActiveHubConnectionRegistry>();
        var (seller, _) = await LoginJwtAsync(DevelopmentDataSeeder.SellerEmail);
        var (customer1, auth1) = await LoginJwtAsync(DevelopmentDataSeeder.Customer1Email);
        var conv = await customer1.GetFromJsonAsync<SupportConversationDto>("/api/v1/support/my-conversation", JsonOpts);
        var sessions = await customer1.GetFromJsonAsync<List<UserSessionDto>>("/api/v1/auth/sessions", JsonOpts);
        var currentSid = sessions!.First(s => s.IsCurrent).SessionId;

        var reachedBeforeRegister = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseHandshake = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        registry.OnBeforeRegisterTestHook = async ct =>
        {
            reachedBeforeRegister.TrySetResult();
            await releaseHandshake.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        };

        try
        {
            var wsClient = _factory.Server.CreateWebSocketClient();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var ws = await wsClient.ConnectAsync(
                new Uri($"ws://localhost/hubs/commerce?access_token={Uri.EscapeDataString(auth1.AccessToken)}"), cts.Token);

            // Start SignalR handshake (triggers OnConnectedAsync, which pauses right BEFORE Register!)
            var handshakeBytes = Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}\u001e");
            await ws.SendAsync(handshakeBytes, WebSocketMessageType.Text, true, cts.Token);

            // Wait until OnConnectedAsync has passed initial validation and is paused before Register
            await reachedBeforeRegister.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // Fire RevokeSession NOW — while connection is NOT YET in ActiveHubConnectionRegistry!
            (await customer1.PostAsync($"/api/v1/auth/sessions/{currentSid}/revoke", null)).EnsureSuccessStatusCode();

            // Release handshake -> post-join recheck MUST detect revocation and abort immediately!
            releaseHandshake.TrySetResult();

            // Give server a moment to complete post-join abort, then Seller sends a private support message
            await Task.Delay(150);
            (await seller.PostAsJsonAsync($"/api/v1/support/conversations/{conv!.Id}/messages",
                new SendSupportMessageRequest("SECRET-MID-HANDSHAKE-REVOKE", null, $"w3d-{Guid.NewGuid():N}")))
                .EnsureSuccessStatusCode();

            // Read from WebSocket: MUST close/abort and NEVER receive SECRET-MID-HANDSHAKE-REVOKE!
            var buf = new byte[4096];
            var received = new StringBuilder();
            using var readCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(800));
            try
            {
                while (!readCts.IsCancellationRequested && ws.State == WebSocketState.Open)
                {
                    var res = await ws.ReceiveAsync(buf, readCts.Token);
                    if (res.MessageType == WebSocketMessageType.Close) break;
                    received.Append(Encoding.UTF8.GetString(buf, 0, res.Count));
                }
            }
            catch (OperationCanceledException) { }
            catch (WebSocketException) { }

            Assert.DoesNotContain("SECRET-MID-HANDSHAKE-REVOKE", received.ToString());
        }
        finally
        {
            registry.OnBeforeRegisterTestHook = null;
        }
    }

    [Fact]
    public void Wave3D_ProductionSafetyGuard_FailsClosed_WithoutExplicitSingleInstanceSignalRTopology()
    {
        var prodEnv = new FakeProdEnv();
        var missingTopologyConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DevSeed:Enabled"] = "false",
            ["Providers:PaymentMode"] = "SePay",
            ["Providers:ShippingMode"] = "Ghn",
            ["Providers:EmailMode"] = "Smtp",
            ["Providers:AiMode"] = "Disabled",
            ["Jwt:SigningKey"] = "prod-strong-random-signing-key-at-least-64-bytes-long-0123456789"
        }).Build();

        var ex = Assert.Throws<InvalidOperationException>(() => ProductionSafetyGuard.EnforceOrThrow(prodEnv, missingTopologyConfig));
        Assert.Contains("SingleInstance", ex.Message);

        var singleInstanceConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DevSeed:Enabled"] = "false",
            ["Providers:PaymentMode"] = "SePay",
            ["Providers:ShippingMode"] = "Ghn",
            ["Providers:EmailMode"] = "Smtp",
            ["Providers:AiMode"] = "Disabled",
            ["Jwt:SigningKey"] = "prod-strong-random-signing-key-at-least-64-bytes-long-0123456789",
            ["SignalR:DeploymentTopology"] = "SingleInstance",
            ["Providers:SePayWebhookSecret"] = "synthetic-only-strong-webhook-key",
            ["LiveProviders:SePayBankAccountNumber"] = "0000000000",
            ["LiveProviders:SePayBankCode"] = "Synthetic",
            ["LiveProviders:GhnApiToken"] = "synthetic-only-ghn",
            ["LiveProviders:GhnShopId"] = "12345",
            ["LiveProviders:GhnBaseUrl"] = "https://online-gateway.ghn.vn",
            ["LiveProviders:SmtpHost"] = "smtp.synthetic.invalid",
            ["LiveProviders:SmtpUsername"] = "synthetic@example.invalid",
            ["LiveProviders:SmtpPassword"] = "synthetic-only-password",
            ["LiveProviders:SmtpFromAddress"] = "synthetic@example.invalid",
            ["LiveProviders:SmtpIntegrationVerified"] = "true"
        }).Build();

        ProductionSafetyGuard.EnforceOrThrow(prodEnv, singleInstanceConfig);
        singleInstanceConfig["LiveProviders:SmtpIntegrationVerified"] = "false";
        Assert.Throws<InvalidOperationException>(() => ProductionSafetyGuard.EnforceOrThrow(prodEnv, singleInstanceConfig));
        singleInstanceConfig["LiveProviders:SmtpIntegrationVerified"] = "true";
        singleInstanceConfig["Providers:ShippingMode"] = "GhN_typo";
        Assert.Throws<InvalidOperationException>(() => ProductionSafetyGuard.EnforceOrThrow(prodEnv, singleInstanceConfig));
        singleInstanceConfig["Providers:ShippingMode"] = "Ghn";
        singleInstanceConfig["LiveProviders:GhnApiToken"] = "";
        Assert.Throws<InvalidOperationException>(() => ProductionSafetyGuard.EnforceOrThrow(prodEnv, singleInstanceConfig));
        singleInstanceConfig["Providers:ShippingMode"] = "Disabled";
        singleInstanceConfig["LiveProviders:GhnShopId"] = "";
        singleInstanceConfig["LiveProviders:GhnBaseUrl"] = "";
        ProductionSafetyGuard.EnforceOrThrow(prodEnv, singleInstanceConfig);
        singleInstanceConfig["Providers:ShippingMode"] = "LocalSimulation";
        Assert.Throws<InvalidOperationException>(() => ProductionSafetyGuard.EnforceOrThrow(prodEnv, singleInstanceConfig));

    }

    private sealed class FakeProdEnv : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "Decorex.Api";
        public string ContentRootPath { get; set; } = ".";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
