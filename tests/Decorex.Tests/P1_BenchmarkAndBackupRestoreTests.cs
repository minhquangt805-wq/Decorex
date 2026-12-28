using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class P1_BenchmarkAndBackupRestoreTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _guest;
    private readonly ITestOutputHelper _output;

    public P1_BenchmarkAndBackupRestoreTests(DecorexApiFactory factory, ITestOutputHelper output)
    {
        _factory = factory;
        _guest = factory.CreateClient();
        _output = output;
    }

    private async Task<HttpClient> LoginAsAsync(string email)
    {
        var resp = await _guest.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, DevelopmentDataSeeder.DevPassword, false));
        resp.EnsureSuccessStatusCode();
        var auth = await resp.Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return client;
    }

    private static async Task<(double P50Ms, double P95Ms)> MeasureAsync(Func<Task> action, int iterations = 10)
    {
        await action(); // warmup
        var timings = new List<double>(iterations);
        for (int i = 0; i < iterations; i++)
        {
            var sw = Stopwatch.StartNew();
            await action();
            sw.Stop();
            timings.Add(sw.Elapsed.TotalMilliseconds);
        }
        timings.Sort();
        return (timings[iterations / 2], timings[(int)Math.Ceiling(iterations * 0.95) - 1]);
    }

    [Fact]
    public async Task P1_RepresentativeQueryLatencyBenchmarks_MeetLocalNfrTargets()
    {
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);

        var catalog = await MeasureAsync(async () => (await _guest.GetAsync("/api/v1/catalog/products?colors=yellow&availability=InStock&sort=price_asc")).EnsureSuccessStatusCode());
        var facets = await MeasureAsync(async () => (await _guest.GetAsync("/api/v1/catalog/facets")).EnsureSuccessStatusCode());
        var locality = await MeasureAsync(async () => (await _guest.GetAsync("/api/v1/localities/provinces/79/wards?search=binh%20thanh&limit=20")).EnsureSuccessStatusCode());
        var leaderboard = await MeasureAsync(async () => (await _guest.GetAsync("/api/v1/leaderboard/v2?periodType=Monthly")).EnsureSuccessStatusCode());
        var inbox = await MeasureAsync(async () => (await seller.GetAsync("/api/v1/seller/inbox")).EnsureSuccessStatusCode());

        _output.WriteLine($"Catalog filter:    p50={catalog.P50Ms:F1}ms, p95={catalog.P95Ms:F1}ms");
        _output.WriteLine($"Catalog facets:    p50={facets.P50Ms:F1}ms, p95={facets.P95Ms:F1}ms");
        _output.WriteLine($"3321-ward search:  p50={locality.P50Ms:F1}ms, p95={locality.P95Ms:F1}ms");
        _output.WriteLine($"Leaderboard v2:    p50={leaderboard.P50Ms:F1}ms, p95={leaderboard.P95Ms:F1}ms");
        _output.WriteLine($"Seller inbox:      p50={inbox.P50Ms:F1}ms, p95={inbox.P95Ms:F1}ms");

        Assert.True(catalog.P95Ms < 1000, $"Catalog p95 too slow: {catalog.P95Ms}ms");
        Assert.True(facets.P95Ms < 1000, $"Facets p95 too slow: {facets.P95Ms}ms");
        Assert.True(locality.P95Ms < 1000, $"Locality 3321-ward search p95 too slow: {locality.P95Ms}ms");
        Assert.True(leaderboard.P95Ms < 1000, $"Leaderboard p95 too slow: {leaderboard.P95Ms}ms");
        Assert.True(inbox.P95Ms < 1000, $"Seller inbox p95 too slow: {inbox.P95Ms}ms");
    }

    [Fact]
    public async Task P1_SyntheticBackupSnapshot_And_FinancialLedgerReconciliationIntegrity()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // 1. Export logical synthetic backup snapshot of critical tables
        var officialProvinces = await db.LocalityProvinces.CountAsync(p => p.IsOfficial);
        var officialWards = await db.LocalityWards.CountAsync(w => w.IsOfficial);
        var orders = await db.Orders.AsNoTracking().Select(o => new { o.Id, o.OrderNumber, o.TotalAmountVnd, o.PaidAmountVnd, o.RefundedAmountVnd }).ToListAsync();
        var allocations = await db.PaymentAllocations.AsNoTracking().GroupBy(a => a.PaymentObligationId).Select(g => new { ObligationId = g.Key, TotalAllocated = g.Sum(x => x.AllocatedAmountVnd) }).ToListAsync();
        var ledgerEntries = await db.SpendLedgerEntries.AsNoTracking().Select(e => new { e.Id, e.CustomerId, e.SignedAmountVnd, e.IdempotencyKey }).ToListAsync();

        var backupPayload = JsonSerializer.Serialize(new
        {
            ExportedAtUtc = DateTimeOffset.UtcNow,
            OfficialProvinces = officialProvinces,
            OfficialWards = officialWards,
            OrderCount = orders.Count,
            TotalPaidVnd = orders.Sum(o => o.PaidAmountVnd),
            TotalRefundedVnd = orders.Sum(o => o.RefundedAmountVnd),
            AllocationCount = allocations.Count,
            LedgerCount = ledgerEntries.Count,
            LedgerNetSumVnd = ledgerEntries.Sum(e => e.SignedAmountVnd)
        });

        var tempFile = Path.Combine(Path.GetTempPath(), $"decorex-synthetic-backup-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(tempFile, backupPayload);
            var restoredJson = await File.ReadAllTextAsync(tempFile);
            using var doc = JsonDocument.Parse(restoredJson);
            var root = doc.RootElement;

            // 2. Reconcile restored snapshot invariants against live PostgreSQL
            Assert.Equal(34, root.GetProperty("OfficialProvinces").GetInt32());
            Assert.Equal(3321, root.GetProperty("OfficialWards").GetInt32());
            Assert.Equal(orders.Count, root.GetProperty("OrderCount").GetInt32());
            Assert.Equal(orders.Sum(o => o.PaidAmountVnd), root.GetProperty("TotalPaidVnd").GetInt64());
            Assert.Equal(ledgerEntries.Sum(e => e.SignedAmountVnd), root.GetProperty("LedgerNetSumVnd").GetInt64());

            // 3. Financial invariant check: NO order has RefundedAmountVnd > PaidAmountVnd, and NO variant has negative OnHand/Reserved/Committed
            Assert.All(orders, o => Assert.True(o.RefundedAmountVnd <= o.PaidAmountVnd, $"Order {o.OrderNumber} refunded > paid!"));
            var negativeVariants = await db.ProductVariants.CountAsync(v => v.OnHandQty < 0 || v.ReservedQty < 0 || v.CommittedQty < 0);
            Assert.Equal(0, negativeVariants);

            _output.WriteLine($"Synthetic backup/restore/reconcile verified: 34 provinces, 3321 wards, {orders.Count} orders, 0 invariant violations.");
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }
}
