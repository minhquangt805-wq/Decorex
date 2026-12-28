using Decorex.Api.Data;
using Decorex.Api.Shared.Adapters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class CloudflareAiBudgetConcurrencyTests(DecorexApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task CloudflareBudget_ConcurrentScopesCannotExceedDay_AndVerifiedSettlementIsIdempotent()
    {
        var time = new DateTimeOffset(2040, 4, 5, 23, 0, 0, TimeSpan.Zero);
        var day = DateOnly.FromDateTime(time.UtcDateTime);
        async Task<CloudflareAiReservation?> Reserve(DateTimeOffset at, int requested)
        {
            using var scope = factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<ICloudflareAiBudgetStore>().TryReserveAsync(at, requested, 8000, default);
        }
        var claims = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Reserve(time, 1000)));
        Assert.Equal(8, claims.Count(c => c is not null));
        Assert.Null(await Reserve(time, 1));
        var claim = claims.First(c => c is not null)!;
        using (var scope = factory.Services.CreateScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<ICloudflareAiBudgetStore>();
            await store.SettleVerifiedUsageAsync(claim, 100, default);
            await store.SettleVerifiedUsageAsync(claim, 100, default);
        }
        Assert.NotNull(await Reserve(time, 900));
        Assert.Null(await Reserve(time, 1));
        Assert.NotNull(await Reserve(time.AddDays(1), 8000));
        using var inspect = factory.Services.CreateScope();
        var db = inspect.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(8000, (await db.CloudflareAiDailyBudgets.AsNoTracking().SingleAsync(b => b.DayUtc == day)).ChargedNeurons);
        Assert.Equal(8000, (await db.CloudflareAiDailyBudgets.AsNoTracking().SingleAsync(b => b.DayUtc == day.AddDays(1))).ChargedNeurons);
        Assert.Equal(100, (await db.CloudflareAiBudgetReservations.AsNoTracking().SingleAsync(r => r.Id == claim.Id)).ActualNeurons);
    }
}
