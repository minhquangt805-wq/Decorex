using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Services;
using Decorex.Api.Shared.Adapters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class Wave3C_OutboxTwoWorkerLeaseAndPeriodReplayTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private readonly DecorexApiFactory _factory;

    public Wave3C_OutboxTwoWorkerLeaseAndPeriodReplayTests(DecorexApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Wave3C_TwoConcurrentOutboxWorkers_WithBarrier_ClaimDisjointRows_ZeroDuplicateDelivery()
    {
        var emailSink = _factory.Services.GetRequiredService<IEmailSender>();
        var batchTag = $"W3C-BARRIER-{Guid.NewGuid():N}"[..20];
        var ids = new List<Guid>();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            for (int i = 0; i < 10; i++)
            {
                var msg = new OutboxMessage
                {
                    EventType = "Wave3CConcurrentTest",
                    RecipientEmail = $"w3c_{i}@example.invalid",
                    Subject = $"{batchTag}-ITEM-{i}",
                    BodyText = $"Synthetic concurrent test #{i}",
                    DedupeKey = $"{batchTag}:key:{i}",
                    Status = OutboxStatus.Pending
                };
                db.OutboxMessages.Add(msg);
                ids.Add(msg.Id);
            }
            await db.SaveChangesAsync();
        }

        // Synchronized barrier across TWO independent DI scopes & PostgreSQL connections!
        using var barrier = new Barrier(2);
        var t1 = Task.Run(async () =>
        {
            using var s1 = _factory.Services.CreateScope();
            var ops1 = s1.ServiceProvider.GetRequiredService<OperationalMaintenanceService>();
            barrier.SignalAndWait(TimeSpan.FromSeconds(5));
            return await ops1.DispatchPendingOutboxMessagesAsync("worker-A", null, CancellationToken.None);
        });
        var t2 = Task.Run(async () =>
        {
            using var s2 = _factory.Services.CreateScope();
            var ops2 = s2.ServiceProvider.GetRequiredService<OperationalMaintenanceService>();
            barrier.SignalAndWait(TimeSpan.FromSeconds(5));
            return await ops2.DispatchPendingOutboxMessagesAsync("worker-B", null, CancellationToken.None);
        });

        var counts = await Task.WhenAll(t1, t2);
        Assert.True(counts[0] + counts[1] >= 10);

        // Verify in independent sink: EVERY one of the 10 subjects delivered EXACTLY ONCE (no double send!)
        var delivered = emailSink.GetSentEmailsForDevelopment().Where(e => e.Subject.StartsWith(batchTag, StringComparison.Ordinal)).ToList();
        Assert.Equal(10, delivered.Count);
        Assert.Equal(10, delivered.Select(e => e.Subject).Distinct().Count());

        // Verify DB rows all Dispatched with FencingToken == 1
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var rows = await db.OutboxMessages.Where(m => ids.Contains(m.Id)).ToListAsync();
            Assert.All(rows, r =>
            {
                Assert.True(r.Dispatched);
                Assert.Equal(OutboxStatus.Dispatched, r.Status);
                Assert.Equal(1, r.FencingToken);
            });
        }
    }

    [Fact]
    public async Task Wave3C_OutboxConsentSuppression_And_AmbiguousExternalRedaction_Enforced()
    {
        var faults = _factory.Services.GetRequiredService<SimulationFaultInjector>();
        var emailSink = _factory.Services.GetRequiredService<IEmailSender>();
        faults.Reset();

        try
        {
            var tag = $"W3C-CONSENT-{Guid.NewGuid():N}"[..20];
            Guid suppressedId;
            Guid ambiguousId;

            using (var scope = _factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var c2 = await db.Users.FirstAsync(u => u.Email == DevelopmentDataSeeder.Customer2Email);
                c2.MarketingOptIn = false;

                var mkt = new OutboxMessage
                {
                    EventType = "MarketingPromo",
                    RecipientUserId = c2.Id,
                    Subject = $"{tag}-SUPPRESSED",
                    BodyText = "Promo email",
                    IsMarketing = true,
                    DedupeKey = $"{tag}:mkt",
                    Status = OutboxStatus.Pending
                };
                var amb = new OutboxMessage
                {
                    EventType = "OrderReceipt",
                    RecipientEmail = "ambiguous.pii@example.invalid",
                    Subject = $"{tag}-AMBIGUOUS",
                    BodyText = "Order receipt",
                    IsMarketing = false,
                    DedupeKey = $"{tag}:amb",
                    Status = OutboxStatus.Pending
                };
                db.OutboxMessages.AddRange(mkt, amb);
                await db.SaveChangesAsync();
                suppressedId = mkt.Id;
                ambiguousId = amb.Id;
            }

            // Inject ambiguous external SMTP timeout after sink accept
            faults.FailEmailAfterExternalAccept = true;
            using (var scope = _factory.Services.CreateScope())
            {
                var ops = scope.ServiceProvider.GetRequiredService<OperationalMaintenanceService>();
                await ops.DispatchPendingOutboxMessagesAsync("worker-amb", null, CancellationToken.None);
            }

            // Opted-out marketing email MUST be Suppressed with ZERO sink delivery!
            Assert.DoesNotContain(emailSink.GetSentEmailsForDevelopment(), e => e.Subject == $"{tag}-SUPPRESSED");

            using (var scope = _factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var supRow = await db.OutboxMessages.FindAsync(suppressedId);
                Assert.Equal(OutboxStatus.Suppressed, supRow!.Status);
                Assert.True(supRow.DeadLettered);

                var ambRow = await db.OutboxMessages.FindAsync(ambiguousId);
                Assert.Equal(OutboxStatus.AmbiguousExternal, ambRow!.Status);
                Assert.False(ambRow.Dispatched);
                Assert.NotNull(ambRow.NextAttemptAtUtc);
                Assert.DoesNotContain("ambiguous.pii@example.invalid", ambRow.LastError ?? string.Empty);
            }
        }
        finally
        {
            faults.Reset();
        }
    }

    [Fact]
    public async Task Wave3C_DurablePeriodCursor_ReplaysMultipleMissedEndedMonthsIdempotently()
    {
        string c1Id;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            c1Id = (await db.Users.FirstAsync(u => u.Email == DevelopmentDataSeeder.Customer1Email)).Id;

            // Reset historical synthetic periods 2024-02 & 2024-03 and pin cursor at 2024-01 (simulating 2+ months offline!)
            var oldHeaders = await db.LeaderboardPeriodHeaders.Where(h => h.PeriodKey == "2024-02" || h.PeriodKey == "2024-03").ToListAsync();
            db.LeaderboardPeriodHeaders.RemoveRange(oldHeaders);
            var oldSnaps = await db.MembershipSnapshots.Where(s => s.YearMonth == "2024-02" || s.YearMonth == "2024-03").ToListAsync();
            db.MembershipSnapshots.RemoveRange(oldSnaps);

            foreach (var jobKey in new[] { "J10:MonthlyLeaderboard", "J11:MonthlyMembership" })
            {
                var st = await db.ScheduledJobStates.FindAsync(jobKey);
                if (st is null) db.ScheduledJobStates.Add(new ScheduledJobState { JobKey = jobKey, LastProcessedPeriodKey = "2024-01" });
                else st.LastProcessedPeriodKey = "2024-01";
            }

            db.SpendLedgerEntries.Add(new SpendLedgerEntry
            {
                CustomerId = c1Id,
                SignedAmountVnd = 1_200_000,
                PeriodWeekKey = "2024-W07",
                PeriodMonthKey = "2024-02",
                Reason = "W3C offline replay Feb",
                IdempotencyKey = $"w3c-feb:{Guid.NewGuid():N}",
                OccurredAtUtc = new DateTimeOffset(2024, 2, 15, 5, 0, 0, TimeSpan.Zero)
            });
            db.SpendLedgerEntries.Add(new SpendLedgerEntry
            {
                CustomerId = c1Id,
                SignedAmountVnd = 2_600_000,
                PeriodWeekKey = "2024-W11",
                PeriodMonthKey = "2024-03",
                Reason = "W3C offline replay Mar",
                IdempotencyKey = $"w3c-mar:{Guid.NewGuid():N}",
                OccurredAtUtc = new DateTimeOffset(2024, 3, 15, 5, 0, 0, TimeSpan.Zero)
            });
            await db.SaveChangesAsync();
        }

        // Fake clock at 2024-04-02 VN -> replays BOTH missed ended months 2024-02 and 2024-03 in chronological order!
        var fakeNowUtc = new DateTimeOffset(2024, 4, 2, 2, 0, 0, TimeSpan.Zero);
        using (var scope = _factory.Services.CreateScope())
        {
            var ops = scope.ServiceProvider.GetRequiredService<OperationalMaintenanceService>();
            var count1 = await ops.ReplayEndedPeriodsAsync(fakeNowUtc, CancellationToken.None);
            Assert.True(count1 >= 4); // 2 months x (J10 + J11)

            // Re-running with same clock is strictly idempotent (0 new monthly periods processed)
            var count2 = await ops.ReplayEndedPeriodsAsync(fakeNowUtc, CancellationToken.None);
            Assert.Equal(0, count2);

            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.True(await db.LeaderboardPeriodHeaders.AnyAsync(h => h.PeriodType == LeaderboardPeriodType.Monthly && h.PeriodKey == "2024-02" && h.IsFinalized));
            Assert.True(await db.LeaderboardPeriodHeaders.AnyAsync(h => h.PeriodType == LeaderboardPeriodType.Monthly && h.PeriodKey == "2024-03" && h.IsFinalized));
            Assert.True(await db.MembershipSnapshots.AnyAsync(s => s.CustomerId == c1Id && s.YearMonth == "2024-02"));
            Assert.True(await db.MembershipSnapshots.AnyAsync(s => s.CustomerId == c1Id && s.YearMonth == "2024-03"));
            Assert.Equal("2024-03", (await db.ScheduledJobStates.FindAsync("J10:MonthlyLeaderboard"))!.LastProcessedPeriodKey);
            Assert.Equal("2024-03", (await db.ScheduledJobStates.FindAsync("J11:MonthlyMembership"))!.LastProcessedPeriodKey);
        }
    }
}
