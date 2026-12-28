using System.Net;
using System.Text;
using System.Text.Json;
using Decorex.Api.Shared;
using Decorex.Api.Shared.Adapters;
using Microsoft.Extensions.Options;
using Xunit;

namespace Decorex.Tests;

public sealed class CloudflareWorkersAiFreeAdapterTests
{
    private static CloudflareWorkersAiOptions Ready() => new()
    {
        Enabled = true, FreePlanVerified = true, AccountId = new string('a', 32), ApiToken = "fake_unit_test_value", DailyNeuronBudget = 8000
    };

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 28, 8, 0, 0, TimeSpan.Zero);
    }

    private sealed class BudgetStub(bool denied = false) : ICloudflareAiBudgetStore
    {
        public List<CloudflareAiReservation> Reserved { get; } = new();
        public List<int> Actual { get; } = new();
        public Task<CloudflareAiReservation?> TryReserveAsync(DateTimeOffset nowUtc, int neurons, int dailyLimit, CancellationToken ct)
        {
            Assert.Equal(8000, dailyLimit);
            if (denied) return Task.FromResult<CloudflareAiReservation?>(null);
            var reservation = new CloudflareAiReservation(Guid.NewGuid(), DateOnly.FromDateTime(nowUtc.UtcDateTime), neurons);
            Reserved.Add(reservation);
            return Task.FromResult<CloudflareAiReservation?>(reservation);
        }
        public Task SettleVerifiedUsageAsync(CloudflareAiReservation reservation, int actualNeurons, CancellationToken ct)
        { Assert.Contains(reservation, Reserved); Actual.Add(actualNeurons); return Task.CompletedTask; }
    }
    private sealed class HandlerStub(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> callback) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        { Calls++; return callback(request, cancellationToken); }
    }
    private static HttpResponseMessage Answer(bool validUsage = true) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(new
        {
            model = CloudflareWorkersAiFreeAdapter.Model,
            usage = new { prompt_tokens = 100, completion_tokens = 10, total_tokens = validUsage ? 110 : 999 },
            choices = new[] { new { message = new { role = "assistant", content = "Public answer" } } }
        }), Encoding.UTF8, "application/json")
    };

    [Fact]
    public async Task CloudflareAdapter_ReservesBeforeFixedRequest_AndSettlesVerifiedUsage()
    {
        var budget = new BudgetStub();
        var handler = new HandlerStub(async (request, ct) =>
        {
            Assert.Single(budget.Reserved);
            Assert.Empty(budget.Actual);
            Assert.Equal($"https://api.cloudflare.com/client/v4/accounts/{new string('a', 32)}/ai/v1/chat/completions", request.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal("fake_unit_test_value", request.Headers.Authorization?.Parameter);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var root = json.RootElement;
            Assert.Equal(CloudflareWorkersAiFreeAdapter.Model, root.GetProperty("model").GetString());
            Assert.Equal(200, root.GetProperty("max_completion_tokens").GetInt32());
            Assert.False(root.GetProperty("chat_template_kwargs").GetProperty("enable_thinking").GetBoolean());
            Assert.True(root.GetProperty("options").GetProperty("rejectIfBusy").GetBoolean());
            Assert.False(root.GetProperty("store").GetBoolean());
            Assert.False(root.GetProperty("stream").GetBoolean());
            Assert.False(root.TryGetProperty("tools", out _));
            return Answer();
        });
        using var http = new HttpClient(handler);
        var adapter = new CloudflareWorkersAiFreeAdapter(http, Options.Create(Ready()), budget, new FixedClock());
        var answer = await adapter.AnswerCustomerQuestionAsync("Do you offer handmade goods?", "en", new[] { "Published public catalogue" }, default);
        Assert.Equal("Public answer", answer.Answer);
        Assert.True(answer.IsReadOnly);
        Assert.False(answer.IsSimulated);
        Assert.Equal(1, handler.Calls);
        Assert.Equal(new DateOnly(2026, 12, 28), budget.Reserved[0].DayUtc);
        Assert.Equal(CloudflareWorkersAiFreeAdapter.CalculateNeurons(100, 10), Assert.Single(budget.Actual));
        Assert.True(budget.Reserved[0].ReservedNeurons > budget.Actual[0]);
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    public async Task CloudflareAdapter_FailsClosedWithoutVerifiedFreePlanAndBudget(int condition)
    {
        var options = Ready();
        if (condition == 1) options.Enabled = false;
        if (condition == 2) options.FreePlanVerified = false;
        if (condition == 3) options.AccountId = "../unauthorized";
        if (condition == 4) options.DailyNeuronBudget = 8001;
        var budget = new BudgetStub(denied: condition == 5);
        var handler = new HandlerStub((_, _) => Task.FromResult(Answer()));
        using var http = new HttpClient(handler);
        var adapter = new CloudflareWorkersAiFreeAdapter(http, Options.Create(options), budget, new FixedClock());
        await Assert.ThrowsAsync<ExternalProviderException>(() => adapter.AnswerCustomerQuestionAsync("Public question", "vi", Array.Empty<string>(), default));
        Assert.Equal(0, handler.Calls);
        Assert.Empty(budget.Reserved);
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task CloudflareAdapter_UnknownOrUnverifiedUsageKeepsReservationAndNeverRetries(bool busy)
    {
        var budget = new BudgetStub();
        var handler = new HandlerStub((_, _) => Task.FromResult(busy ? new HttpResponseMessage(HttpStatusCode.TooManyRequests) : Answer(validUsage: false)));
        using var http = new HttpClient(handler);
        var adapter = new CloudflareWorkersAiFreeAdapter(http, Options.Create(Ready()), budget, new FixedClock());
        await Assert.ThrowsAsync<ExternalProviderException>(() => adapter.AnswerCustomerQuestionAsync("Public question", "vi", Array.Empty<string>(), default));
        Assert.Single(budget.Reserved);
        Assert.Empty(budget.Actual);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task CloudflareAdapter_EmptyCompletionSettlesVerifiedUsageAndNeverReturnsReasoning()
    {
        var budget = new BudgetStub();
        var handler = new HandlerStub((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new {
                model = CloudflareWorkersAiFreeAdapter.Model,
                usage = new { prompt_tokens = 100, completion_tokens = 200, total_tokens = 300 },
                choices = new[] { new { finish_reason = "length", message = new { role = "assistant", content = "", reasoning_content = "not a customer answer" } } }
            }), Encoding.UTF8, "application/json")
        }));
        using var http = new HttpClient(handler);
        var adapter = new CloudflareWorkersAiFreeAdapter(http, Options.Create(Ready()), budget, new FixedClock());
        await Assert.ThrowsAsync<ExternalProviderException>(() => adapter.AnswerCustomerQuestionAsync("Public question", "vi", Array.Empty<string>(), default));
        Assert.Equal(1, handler.Calls);
        Assert.Equal(CloudflareWorkersAiFreeAdapter.CalculateNeurons(100, 200), Assert.Single(budget.Actual));
    }
}
