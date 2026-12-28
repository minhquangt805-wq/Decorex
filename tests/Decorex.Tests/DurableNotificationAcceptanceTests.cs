using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Services;
using Decorex.Api.Shared.Adapters;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Microsoft.Extensions.DependencyInjection;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class DurableNotificationAcceptanceTests(DecorexApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };
    public Task InitializeAsync() => factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<(HttpClient Client, AuthResponse Auth)> Login(string email)
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, DevelopmentDataSeeder.DevPassword));
        response.EnsureSuccessStatusCode();
        var auth = (await response.Content.ReadFromJsonAsync<AuthResponse>(Json))!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return (client, auth);
    }

    [Fact]
    public async Task N04_SupportMessage_CommitAndRetry_RecipientIsolation_ConsentRevokedBeforeDelivery()
    {
        var (customer, buyer) = await Login(DevelopmentDataSeeder.Customer1Email);
        var (seller, shop) = await Login(DevelopmentDataSeeder.SellerEmail);
        var (other, _) = await Login(DevelopmentDataSeeder.Customer2Email);
        var (owner, _) = await Login(DevelopmentDataSeeder.OwnerEmail);
        var profile = await seller.PutAsJsonAsync("/api/v1/auth/me", new UpdateProfileRequest(shop.User.FullName, "vi", TransactionalEmailOptIn: true));
        profile.EnsureSuccessStatusCode();
        var conversation = (await customer.GetFromJsonAsync<SupportConversationDto>("/api/v1/support/my-conversation", Json))!;
        var payload = new SendSupportMessageRequest("PRIVATE_CONTENT_MUST_NOT_BE_EMAIL", ClientMessageId: "n04-retry");
        var route = $"/api/v1/support/conversations/{conversation.Id}/messages";
        var first = await customer.PostAsJsonAsync(route, payload);
        first.EnsureSuccessStatusCode();
        var message = (await first.Content.ReadFromJsonAsync<SupportMessageDto>(Json))!;
        var retry = await customer.PostAsJsonAsync(route, payload);
        retry.EnsureSuccessStatusCode();
        Assert.Equal(message.Id, (await retry.Content.ReadFromJsonAsync<SupportMessageDto>(Json))!.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync(route, payload)).StatusCode);
        var notices = (await seller.GetFromJsonAsync<List<NotificationDto>>("/api/v1/notifications", Json))!;
        Assert.Single(notices, n => n.Category == "N04");
        var ownerNotices = (await owner.GetFromJsonAsync<List<NotificationDto>>("/api/v1/notifications", Json))!;
        Assert.DoesNotContain(ownerNotices, n => n.Category == "N04");
        var otherNotices = (await other.GetFromJsonAsync<List<NotificationDto>>("/api/v1/notifications", Json))!;
        Assert.DoesNotContain(otherNotices, n => n.Category == "N04");
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var notice = await db.Notifications.SingleAsync(n => n.Category == "N04");
        Assert.Equal(shop.User.Id, notice.RecipientUserId);
        Assert.Equal(message.Id.ToString(), notice.SourceEventId);
        var outbox = await db.OutboxMessages.SingleAsync(n => n.NotificationId == notice.Id);
        Assert.True(outbox.RequiresTransactionalEmailConsent);
        Assert.DoesNotContain(payload.Body, outbox.BodyText!);
        Assert.DoesNotContain(payload.Body, notice.BodyVi);
        (await seller.PutAsJsonAsync("/api/v1/auth/me", new UpdateProfileRequest(shop.User.FullName, "vi", TransactionalEmailOptIn: false))).EnsureSuccessStatusCode();
        await scope.ServiceProvider.GetRequiredService<OperationalMaintenanceService>().DispatchPendingOutboxMessagesAsync(default(CancellationToken));
        await db.Entry(outbox).ReloadAsync();
        Assert.Equal(OutboxStatus.Suppressed, outbox.Status);
        Assert.False(outbox.Dispatched);
        var customerNotice = (await customer.GetFromJsonAsync<List<NotificationDto>>("/api/v1/notifications", Json))!;
        Assert.DoesNotContain(customerNotice, n => n.Category == "N04");
    }

    [Fact]
    public async Task N05_N06_N07_CustomRequestAndRevision_OnlyAuthorizedRecipients_NoEmailWithoutOptIn()
    {
        var (customer, buyer) = await Login(DevelopmentDataSeeder.Customer1Email);
        var (seller, shop) = await Login(DevelopmentDataSeeder.SellerEmail);
        var (other, _) = await Login(DevelopmentDataSeeder.Customer2Email);
        var creation = await customer.PostAsJsonAsync("/api/v1/custom-requests", new CreateCustomRequestDto("Notification fixture", "Private brief", 500_000, null, null));
        creation.EnsureSuccessStatusCode();
        var request = (await creation.Content.ReadFromJsonAsync<CustomRequestDetailDto>(Json))!;
        var path = $"/api/v1/custom-requests/{request.Id}";
        var chat = new SendCustomMessageRequest("Secret message", null, "n05-retry");
        (await customer.PostAsJsonAsync($"{path}/messages", chat)).EnsureSuccessStatusCode();
        (await customer.PostAsJsonAsync($"{path}/messages", chat)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync($"{path}/messages", chat)).StatusCode);
        (await seller.PostAsJsonAsync($"{path}/revisions", new ProposeDesignRevisionRequest("Sketch v1", null))).EnsureSuccessStatusCode();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var notices = await db.Notifications.Where(n => n.Category == "N05" || n.Category == "N06" || n.Category == "N07").ToListAsync();
        Assert.Equal(3, notices.Count);
        Assert.Equal(shop.User.Id, notices.Single(n => n.Category == "N05").RecipientUserId);
        Assert.Equal(shop.User.Id, notices.Single(n => n.Category == "N06").RecipientUserId);
        Assert.Equal(buyer.User.Id, notices.Single(n => n.Category == "N07").RecipientUserId);
        Assert.Empty(await db.OutboxMessages.Where(n => n.EventType == "N05" || n.EventType == "N06" || n.EventType == "N07").ToListAsync());
    }
    [Fact]
    public async Task N02_SecurityRevocation_OnlyAccountRecipient_EssentialEvenWithoutOptionalConsent()
    {
        var (deviceA, buyer) = await Login(DevelopmentDataSeeder.Customer1Email);
        var (deviceB, _) = await Login(DevelopmentDataSeeder.Customer1Email);
        var (other, _) = await Login(DevelopmentDataSeeder.Customer2Email);
        var sessions = (await deviceA.GetFromJsonAsync<List<UserSessionDto>>("/api/v1/auth/sessions", Json))!;
        var current = sessions.Single(x => x.IsCurrent);
        (await deviceA.PostAsync($"/api/v1/auth/sessions/{current.SessionId}/revoke", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await deviceA.GetAsync("/api/v1/auth/me")).StatusCode);
        var notices = (await deviceB.GetFromJsonAsync<List<NotificationDto>>("/api/v1/notifications", Json))!;
        Assert.Single(notices, n => n.Category == "N02");
        var otherNotices = (await other.GetFromJsonAsync<List<NotificationDto>>("/api/v1/notifications", Json))!;
        Assert.DoesNotContain(otherNotices, n => n.Category == "N02");
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var notice = await db.Notifications.SingleAsync(n => n.Category == "N02");
        Assert.Equal(buyer.User.Id, notice.RecipientUserId);
        var mail = await db.OutboxMessages.SingleAsync(n => n.NotificationId == notice.Id);
        Assert.False(mail.RequiresTransactionalEmailConsent);
        Assert.DoesNotContain(buyer.AccessToken, mail.BodyText!);
        await scope.ServiceProvider.GetRequiredService<OperationalMaintenanceService>().DispatchPendingOutboxMessagesAsync(default(CancellationToken));
        await db.Entry(mail).ReloadAsync();
        Assert.True(mail.Dispatched);
    }

    [Fact]
    public async Task Jobs_DueQuoteProofAndPayment_RepeatDoesNotDuplicate_NeverAutoApprove()
    {
        var (_, buyer) = await Login(DevelopmentDataSeeder.Customer1Email);
        var (_, shop) = await Login(DevelopmentDataSeeder.SellerEmail);
        var now = DateTimeOffset.UtcNow;
        var quoted = new CustomDesignRequest { CustomerId = buyer.User.Id, Title = "Quote fixture", BriefDescription = "Private", Status = CustomRequestStatus.Quoted };
        var proofRequest = new CustomDesignRequest { CustomerId = buyer.User.Id, Title = "Proof fixture", BriefDescription = "Private", Status = CustomRequestStatus.ProofSubmitted, UpdatedAtUtc = now.AddDays(-3) };
        var oldQuote = new CustomQuote { CustomRequestId = quoted.Id, VersionNumber = 1, ItemPriceVnd = 500_000, ExpiresAtUtc = now.AddDays(-1) };
        var newQuote = new CustomQuote { CustomRequestId = quoted.Id, VersionNumber = 2, ItemPriceVnd = 510_000, ExpiresAtUtc = now.AddHours(1) };
        var proof = new FinishedProductProof { CustomRequestId = proofRequest.Id, VersionNumber = 1, Notes = "Private proof" };
        var order = new Order { CustomerId = buyer.User.Id, OrderNumber = $"JOB-{Guid.NewGuid():N}"[..20], RecipientName = "Fixture", RecipientPhone = "0900000001", ProvinceCode = "79", WardCode = "26734", StreetLineSnapshot = "Fixture street", TotalAmountVnd = 500_000, SubtotalVnd = 500_000, Status = OrderStatus.PendingPayment };
        var due = new PaymentObligation { OrderId = order.Id, AmountVnd = 500_000, Status = ObligationStatus.Pending, PaymentReference = $"DUE-{Guid.NewGuid():N}", ExpiresAtUtc = now.AddHours(2) };
        using (var setup = factory.Services.CreateScope())
        {
            var db = setup.ServiceProvider.GetRequiredService<AppDbContext>();
            db.CustomDesignRequests.AddRange(quoted, proofRequest);
            db.CustomQuotes.AddRange(oldQuote, newQuote);
            db.FinishedProductProofs.Add(proof);
            db.Orders.Add(order);
            db.PaymentObligations.Add(due);
            await db.SaveChangesAsync();
        }
        for (int i = 0; i < 2; i++)
        {
            using var worker = factory.Services.CreateScope();
            await worker.ServiceProvider.GetRequiredService<OperationalMaintenanceService>().RunCustomRemindersAndDelayDetectionAsync(now, default);
        }
        using var read = factory.Services.CreateScope();
        var check = read.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Single(await check.Notifications.Where(n => n.Category == "N11" && n.RecipientUserId == buyer.User.Id && n.SourceEventId == $"{newQuote.Id}:expiring").ToListAsync());
        Assert.False(await check.Notifications.AnyAsync(n => n.Category == "N11" && n.ResourceId == oldQuote.Id.ToString()));
        Assert.Single(await check.Notifications.Where(n => n.Category == "N15" && n.ResourceId == due.Id.ToString()).ToListAsync());
        Assert.Equal(2, await check.Notifications.CountAsync(n => n.Category == "N20" && n.ResourceId == proof.Id.ToString()));
        Assert.True(await check.Notifications.AnyAsync(n => n.Category == "N20" && n.RecipientUserId == shop.User.Id));
        Assert.Equal(1, (await check.CustomDesignRequests.FindAsync(proofRequest.Id))!.ReminderCount);
        Assert.False((await check.FinishedProductProofs.FindAsync(proof.Id))!.IsApprovedByCustomer);
        Assert.False((await check.CustomQuotes.FindAsync(newQuote.Id))!.IsAcceptedByCustomer);
        Assert.Empty(await check.OutboxMessages.Where(n => n.EventType == "N11" || n.EventType == "N15" || n.EventType == "N20").ToListAsync());
    }

    [Fact]
    public async Task N08_ChangeRequests_PersistExactVersion_StaleApprovalsRejected()
    {
        var (customer, _) = await Login(DevelopmentDataSeeder.Customer1Email);
        var (seller, _) = await Login(DevelopmentDataSeeder.SellerEmail);
        var (other, _) = await Login(DevelopmentDataSeeder.Customer2Email);
        var creation = await customer.PostAsJsonAsync("/api/v1/custom-requests", new CreateCustomRequestDto("Version fixture", "Private", 600_000, null, null));
        creation.EnsureSuccessStatusCode();
        var req = (await creation.Content.ReadFromJsonAsync<CustomRequestDetailDto>(Json))!;
        var path = $"/api/v1/custom-requests/{req.Id}";
        var rev1Response = await seller.PostAsJsonAsync($"{path}/revisions", new ProposeDesignRevisionRequest("Version one", null));
        rev1Response.EnsureSuccessStatusCode();
        var rev1 = (await rev1Response.Content.ReadFromJsonAsync<CustomDesignRevisionDto>(Json))!;
        var change = new RequestCustomVersionChanges("Add a ribbon");
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync($"{path}/revisions/{rev1.Id}/request-changes", change)).StatusCode);
        (await customer.PostAsJsonAsync($"{path}/revisions/{rev1.Id}/request-changes", change)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await customer.PostAsync($"{path}/revisions/{rev1.Id}/approve", null)).StatusCode);
        var rev2Response = await seller.PostAsJsonAsync($"{path}/revisions", new ProposeDesignRevisionRequest("Version two", null));
        rev2Response.EnsureSuccessStatusCode();
        var rev2 = (await rev2Response.Content.ReadFromJsonAsync<CustomDesignRevisionDto>(Json))!;
        Assert.Equal(2, rev2.VersionNumber);
        (await customer.PostAsync($"{path}/revisions/{rev2.Id}/approve", null)).EnsureSuccessStatusCode();
        var loaded = (await customer.GetFromJsonAsync<CustomRequestDetailDto>(path, Json))!;
        Assert.Equal(2, loaded.Revisions.Count);
        Assert.Equal("Add a ribbon", loaded.Revisions.Single(x => x.Id == rev1.Id).ChangeRequestReason);
        Assert.True(loaded.Revisions.Single(x => x.Id == rev2.Id).IsApprovedByCustomer);
        var sellerNotices = (await seller.GetFromJsonAsync<List<NotificationDto>>("/api/v1/notifications", Json))!;
        Assert.Single(sellerNotices, n => n.Category == "N08");
    }

    [Fact]
    public async Task CanonicalRelationshipMigration_BackfillsOnlyEmptyKey_RejectsConflictingNonemptyHistory()
    {
        var settings = new NpgsqlConnectionStringBuilder(DecorexApiFactory.TestConnectionString) { Database = "decorex_migration_test" };
        DecorexApiFactory.EnsureDisposableTestDatabaseOrThrow(settings.ConnectionString);
        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(settings.ConnectionString).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureDeletedAsync();
        try
        {
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync("20261228024044_017_DurableNotificationSourcesAndConsent");
            var requestA = new CustomDesignRequest { CustomerId = "migration-fixture", Title = "A", BriefDescription = "A" };
            var requestB = new CustomDesignRequest { CustomerId = "migration-fixture", Title = "B", BriefDescription = "B" };
            // Seed the *historical* migration 017 schema, not the current EF entity mapping.
            // New nullable columns (such as the commitment clock in migration 028) do not exist yet.
            foreach (var request in new[] { requestA, requestB })
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO "CustomDesignRequests" ("Id", "CustomerId", "Title", "BriefDescription", "Quantity", "Status",
                        "PausedForAmendment", "ReminderCount", "CreatedAtUtc", "UpdatedAtUtc")
                    VALUES ({request.Id}, {request.CustomerId}, {request.Title}, {request.BriefDescription}, {request.Quantity},
                        {(int)request.Status}, {request.PausedForAmendment}, {request.ReminderCount}, {request.CreatedAtUtc}, {request.UpdatedAtUtc});
                    """);
            var seedMessageId = Guid.NewGuid();
            var conflictingId = Guid.NewGuid();
            var timestamp = DateTimeOffset.UtcNow;
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "CustomDesignMessages" ("Id", "CustomRequestId", "CustomDesignRequestId", "SenderUserId", "SenderRole", "Body", "SentAtUtc")
                VALUES ({seedMessageId}, {Guid.Empty}, {requestA.Id}, {'x'.ToString()}, {"Customer"}, {"Seed message"}, {timestamp}),
                    ({conflictingId}, {requestA.Id}, {requestB.Id}, {'x'.ToString()}, {"Customer"}, {"Conflicting message"}, {timestamp});
                """);
            var error = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync());
            Assert.Contains("Conflicting canonical custom relationship", error.MessageText);
            // Failure rolled back the entire migration, including the backfill; explicitly remove the synthetic conflicting row only.
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"CustomDesignMessages\" WHERE \"Id\" = {conflictingId};");
            await migrator.MigrateAsync();
            db.ChangeTracker.Clear();
            var restored = await db.CustomDesignRequests.Include(r => r.Messages).SingleAsync(r => r.Id == requestA.Id);
            Assert.Equal(seedMessageId, Assert.Single(restored.Messages).Id);
            Assert.Equal(requestA.Id, restored.Messages.Single().CustomRequestId);
            Assert.Null(restored.CommitmentSatisfiedAtUtc);
            Assert.Null(restored.CommittedDeadlineUtc);
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }

    [Fact]
    public async Task N32_N33_ExpiryRestock_OnlyTransitionAndCurrentWishlistConsent()
    {
        var (watcher, watchedAccount) = await Login(DevelopmentDataSeeder.Customer1Email);
        var (buyer, _) = await Login(DevelopmentDataSeeder.Customer2Email);
        var (seller, shop) = await Login(DevelopmentDataSeeder.SellerEmail);
        var (_, owner) = await Login(DevelopmentDataSeeder.OwnerEmail);
        var categories = (await seller.GetFromJsonAsync<List<CategoryDto>>("/api/v1/catalog/categories", Json))!;
        var slug = $"expiry-wishlist-{Guid.NewGuid():N}"[..28];
        var create = await seller.PostAsJsonAsync("/api/v1/catalog/products", new CreateProductRequest(slug, "Fixture", "Fixture", "Desc", "Desc", categories[0].Id, null,
            ProductKind.Stocked, true, new List<CreateProductVariantRequest> { new($"STOCK-{Guid.NewGuid():N}"[..14], "Red", "Red", 200_000, 4, false, 0, 3, null) }));
        create.EnsureSuccessStatusCode();
        var product = (await create.Content.ReadFromJsonAsync<ProductDetailDto>(Json))!;
        var variant = product.Variants.Single().Id;
        (await watcher.PostAsJsonAsync("/api/v1/wishlist", new UpsertWishlistItemRequest(variant, true, true))).EnsureSuccessStatusCode();
        var addresses = (await buyer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", Json))!;
        var orderResponse = await buyer.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(addresses[0].Id, PreferCodForRemainingBalance: false, BuyNowItem: new BuyNowItemInput(variant, 4)));
        orderResponse.EnsureSuccessStatusCode();
        var order = (await orderResponse.Content.ReadFromJsonAsync<OrderDetailDto>(Json))!;
        Assert.Equal(OrderStatus.PendingPayment, order.Status);
        using (var seed = factory.Services.CreateScope())
        {
            var db = seed.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(2, await db.Notifications.CountAsync(n => n.Category == "N32" && n.ResourceId == variant.ToString()));
            Assert.True(await db.Notifications.AnyAsync(n => n.Category == "N32" && n.ResourceId == variant.ToString() && n.RecipientUserId == owner.User.Id));
            Assert.True(await db.Notifications.AnyAsync(n => n.Category == "N32" && n.ResourceId == variant.ToString() && n.RecipientUserId == shop.User.Id));
            var holds = await db.StockReservations.Where(r => r.OrderId == order.Id).ToListAsync();
            foreach (var h in holds) h.ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(-5);
            await db.SaveChangesAsync();
        }
        for (int i = 0; i < 2; i++)
        {
            using var ops = factory.Services.CreateScope();
            await ops.ServiceProvider.GetRequiredService<OperationalMaintenanceService>().ReleaseExpiredReservationsAsync(default);
        }
        (await seller.PatchAsJsonAsync($"/api/v1/catalog/variants/{variant}/inventory", new AdjustInventoryRequest(1, null, null, null, "Still available"))).EnsureSuccessStatusCode();
        using var verify = factory.Services.CreateScope();
        var check = verify.ServiceProvider.GetRequiredService<AppDbContext>();
        var restock = await check.Notifications.SingleAsync(n => n.Category == "Restock" && n.ResourceId == variant.ToString());
        Assert.Equal(watchedAccount.User.Id, restock.RecipientUserId);
        var mail = await check.OutboxMessages.SingleAsync(x => x.NotificationId == restock.Id);
        Assert.Equal(variant, mail.WishlistVariantId);
        (await watcher.PostAsJsonAsync("/api/v1/wishlist", new UpsertWishlistItemRequest(variant, true, false))).EnsureSuccessStatusCode();
        await verify.ServiceProvider.GetRequiredService<OperationalMaintenanceService>().DispatchPendingOutboxMessagesAsync(default(CancellationToken));
        await check.Entry(mail).ReloadAsync();
        Assert.Equal(OutboxStatus.Suppressed, mail.Status);
        Assert.False(mail.Dispatched);
    }

    [Fact]
    public async Task N35_PreCutoffProjectionIsRecomputedOnce_ClosedFinalAssignmentImmutable()
    {
        var (_, buyer) = await Login(DevelopmentDataSeeder.Customer1Email);
        var month = LoyaltyLeaderboardService.GetPreviousVietnamMonthKey(DateTimeOffset.UtcNow);
        var cutoff = LoyaltyLeaderboardService.GetPeriodEndUtc(LeaderboardPeriodType.Monthly, month);
        var occurred = cutoff.AddDays(-2);
        var (week, _) = LoyaltyLeaderboardService.GetVietnamPeriodKeys(occurred);
        using (var seed = factory.Services.CreateScope())
        {
            var db = seed.ServiceProvider.GetRequiredService<AppDbContext>();
            db.MembershipSnapshots.Add(new MembershipSnapshot { CustomerId = buyer.User.Id, YearMonth = month, TierCode = "BRONZE", QualifyingNetSpendVnd = 100_000, CalculatedAtUtc = cutoff.AddDays(-3) });
            db.SpendLedgerEntries.Add(new SpendLedgerEntry { CustomerId = buyer.User.Id, PeriodMonthKey = month, PeriodWeekKey = week, SignedAmountVnd = 5_000_000,
                OccurredAtUtc = occurred, IdempotencyKey = $"membership-fixture:{Guid.NewGuid():N}", Reason = "Qualifying spend fixture" });
            await db.SaveChangesAsync();
        }
        using (var worker = factory.Services.CreateScope())
        {
            var ops = worker.ServiceProvider.GetRequiredService<OperationalMaintenanceService>();
            await ops.RecalculateMonthlyMembershipSnapshotsAsync(month, default, cutoff.AddMinutes(30));
            var db = worker.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Empty(await db.Notifications.Where(n => n.Category == "N35" && n.RecipientUserId == buyer.User.Id).ToListAsync());
            await ops.RecalculateMonthlyMembershipSnapshotsAsync(month, default, cutoff.AddHours(2));
        }
        using (var read = factory.Services.CreateScope())
        {
            var db = read.ServiceProvider.GetRequiredService<AppDbContext>();
            var final = await db.MembershipSnapshots.SingleAsync(x => x.CustomerId == buyer.User.Id && x.YearMonth == month);
            Assert.Equal(5_000_000L, final.QualifyingNetSpendVnd);
            Assert.NotEqual("BRONZE", final.TierCode);
            Assert.Equal(cutoff.AddHours(2), final.CalculatedAtUtc);
            // A deliberately late historical ledger record cannot rewrite the finalized assignment.
            db.SpendLedgerEntries.Add(new SpendLedgerEntry { CustomerId = buyer.User.Id, PeriodMonthKey = month, PeriodWeekKey = week, SignedAmountVnd = -5_000_000,
                OccurredAtUtc = occurred, IdempotencyKey = $"late-fixture:{Guid.NewGuid():N}", Reason = "Late adjustment fixture" });
            await db.SaveChangesAsync();
        }
        using (var worker = factory.Services.CreateScope())
            await worker.ServiceProvider.GetRequiredService<OperationalMaintenanceService>().RecalculateMonthlyMembershipSnapshotsAsync(month, default, cutoff.AddHours(3));
        using var result = factory.Services.CreateScope();
        var check = result.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(5_000_000L, (await check.MembershipSnapshots.SingleAsync(x => x.CustomerId == buyer.User.Id && x.YearMonth == month)).QualifyingNetSpendVnd);
        Assert.Single(await check.Notifications.Where(n => n.Category == "N35" && n.RecipientUserId == buyer.User.Id && n.SourceEventId == $"{month}:{buyer.User.Id}").ToListAsync());
    }

    [Fact]
    public async Task J10_ZeroScoreInheritsPreviousRankButNeverOutranksPositiveSpend()
    {
        var (_, first) = await Login(DevelopmentDataSeeder.Customer1Email);
        var (_, second) = await Login(DevelopmentDataSeeder.Customer2Email);
        var now = DateTimeOffset.UtcNow;
        var (_, current) = LoyaltyLeaderboardService.GetVietnamPeriodKeys(now);
        var previous = LoyaltyLeaderboardService.GetPreviousVietnamMonthKey(now);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var cutoff = LoyaltyLeaderboardService.GetPeriodEndUtc(LeaderboardPeriodType.Monthly, previous);
        var priorAt = cutoff.AddDays(-2);
        db.SpendLedgerEntries.AddRange(
            new SpendLedgerEntry { CustomerId = first.User.Id, PeriodMonthKey = previous, PeriodWeekKey = LoyaltyLeaderboardService.GetVietnamPeriodKeys(priorAt).WeekKey, SignedAmountVnd = 100_000, OccurredAtUtc = priorAt, IdempotencyKey = $"zero-inherit-a:{Guid.NewGuid():N}" },
            new SpendLedgerEntry { CustomerId = second.User.Id, PeriodMonthKey = previous, PeriodWeekKey = LoyaltyLeaderboardService.GetVietnamPeriodKeys(priorAt).WeekKey, SignedAmountVnd = 50_000, OccurredAtUtc = priorAt, IdempotencyKey = $"zero-inherit-b:{Guid.NewGuid():N}" });
        await db.SaveChangesAsync();
        var loyalty = scope.ServiceProvider.GetRequiredService<LoyaltyLeaderboardService>();
        var initial = await loyalty.GetMyLeaderboardRankAsync(first.User.Id, LeaderboardPeriodType.Monthly, current, default);
        Assert.Equal(1, initial.RankPosition);
        Assert.Equal(0, initial.ClampedSpendVnd);
        Assert.False(initial.EligibleForReward);
        db.SpendLedgerEntries.Add(new SpendLedgerEntry { CustomerId = second.User.Id, PeriodMonthKey = current, PeriodWeekKey = LoyaltyLeaderboardService.GetVietnamPeriodKeys(now).WeekKey, SignedAmountVnd = 1, OccurredAtUtc = now, IdempotencyKey = $"zero-inherit-positive:{Guid.NewGuid():N}" });
        await db.SaveChangesAsync();
        Assert.Equal(1, (await loyalty.GetMyLeaderboardRankAsync(second.User.Id, LeaderboardPeriodType.Monthly, current, default)).RankPosition);
        Assert.Equal(2, (await loyalty.GetMyLeaderboardRankAsync(first.User.Id, LeaderboardPeriodType.Monthly, current, default)).RankPosition);
    }

    [Fact]
    public async Task J09_J11_LateReconciliationPreservesEffectiveTimeAndCreditsOpenPeriodsOnce()
    {
        var (_, buyer) = await Login(DevelopmentDataSeeder.Customer1Email);
        var (seller, _) = await Login(DevelopmentDataSeeder.SellerEmail);
        var effective = DateTimeOffset.UtcNow.AddMonths(-2);
        var order = new Order { CustomerId = buyer.User.Id, OrderNumber = $"OLD-{Guid.NewGuid():N}"[..19], RecipientName = "Fixture", RecipientPhone = "0900000001", ProvinceCode = "79", WardCode = "26734", StreetLineSnapshot = "Fixture", Status = OrderStatus.Completed, CreatedAtUtc = effective.AddDays(-2), UpdatedAtUtc = effective, SubtotalVnd = 150_000, VoucherDiscountVnd = 10_000, AgreedShippingFeeVnd = 20_000, TotalAmountVnd = 160_000, PaidAmountVnd = 160_000 };
        using (var seed = factory.Services.CreateScope())
        {
            var db = seed.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Orders.Add(order);
            await db.SaveChangesAsync();
        }
        var route = $"/api/v1/seller/spend-ledger/reconcile-order/{order.Id}";
        (await seller.PostAsync(route, null)).EnsureSuccessStatusCode();
        (await seller.PostAsync(route, null)).EnsureSuccessStatusCode();
        using var read = factory.Services.CreateScope();
        var check = read.ServiceProvider.GetRequiredService<AppDbContext>();
        var ledger = await check.SpendLedgerEntries.SingleAsync(e => e.OrderId == order.Id);
        Assert.Equal(140_000, ledger.SignedAmountVnd);
        Assert.Equal(effective.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss"), ledger.OccurredAtUtc.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss"));
        Assert.NotNull(ledger.RecordedAtUtc);
        var (week, month) = LoyaltyLeaderboardService.GetVietnamPeriodKeys(ledger.RecordedAtUtc!.Value);
        Assert.Equal(week, ledger.PeriodWeekKey);
        Assert.Equal(month, ledger.PeriodMonthKey);
    }

    [Fact]
    public async Task N38_J16_ScheduledLegalVersion_NoDraftLeak_ActualEffectivePointer_ExactAcceptanceRequiredForNewCheckout()
    {
        var (owner, _) = await Login(DevelopmentDataSeeder.OwnerEmail);
        var (buyer, buyerAuth) = await Login(DevelopmentDataSeeder.Customer1Email);
        var guest = factory.CreateClient();
        var old = (await guest.GetFromJsonAsync<List<PolicyDocumentDto>>("/api/v1/policies", Json))!.Single(p => p.Slug == "terms-of-service");
        var now = DateTimeOffset.UtcNow;
        var scheduledResponse = await owner.PutAsJsonAsync("/api/v1/policies/terms-of-service", new UpdatePolicyRequest("Điều khoản cập nhật", "Updated terms", "Nội dung mới", "New legal content", false, now.AddHours(1), true));
        scheduledResponse.EnsureSuccessStatusCode();
        var scheduled = (await scheduledResponse.Content.ReadFromJsonAsync<PolicyDocumentDto>(Json))!;
        Assert.False(scheduled.IsPublished);
        Assert.Equal(old.PublishedVersionNumber, scheduled.PublishedVersionNumber);
        using (var scope = factory.Services.CreateScope())
            Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<OperationalMaintenanceService>().PublishDuePoliciesAsync(now, default));
        Assert.Equal(old.PublishedVersionNumber, (await guest.GetFromJsonAsync<List<PolicyDocumentDto>>("/api/v1/policies", Json))!.Single(p => p.Slug == old.Slug).PublishedVersionNumber);
        using (var scope = factory.Services.CreateScope())
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<OperationalMaintenanceService>().PublishDuePoliciesAsync(now.AddHours(2), default));
        using (var scope = factory.Services.CreateScope())
            Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<OperationalMaintenanceService>().PublishDuePoliciesAsync(now.AddHours(2), default));
        var actual = (await guest.GetFromJsonAsync<List<PolicyDocumentDto>>("/api/v1/policies", Json))!.Single(p => p.Slug == old.Slug);
        Assert.Equal(scheduled.CurrentVersionNumber, actual.PublishedVersionNumber);
        Assert.True(actual.RequiresReacceptance);
        Assert.Equal(HttpStatusCode.Conflict, (await buyer.PostAsJsonAsync("/api/v1/policies/terms-of-service/accept", new AcceptPolicyVersionRequest(old.PublishedVersionNumber, old.ContentHashSha256))).StatusCode);
        var address = (await buyer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", Json))!.First();
        var product = (await guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", Json))!;
        var orderRequest = new PlaceOrderRequest(address.Id, BuyNowItem: new BuyNowItemInput(product.Variants[0].Id, 1));
        var blocked = await buyer.PostAsJsonAsync("/api/v1/orders", orderRequest);
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Contains("POLICY_ACCEPTANCE_REQUIRED", await blocked.Content.ReadAsStringAsync());
        (await buyer.PostAsJsonAsync("/api/v1/policies/terms-of-service/accept", new AcceptPolicyVersionRequest(actual.PublishedVersionNumber, actual.ContentHashSha256))).EnsureSuccessStatusCode();
        (await buyer.PostAsJsonAsync("/api/v1/policies/terms-of-service/accept", new AcceptPolicyVersionRequest(actual.PublishedVersionNumber, actual.ContentHashSha256))).EnsureSuccessStatusCode();
        (await buyer.PostAsJsonAsync("/api/v1/orders", orderRequest)).EnsureSuccessStatusCode();
        using var check = factory.Services.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Single(await db.PolicyAcceptanceRecords.Where(r => r.UserId == buyerAuth.User.Id && r.PolicySlug == old.Slug && r.VersionNumber == actual.PublishedVersionNumber).ToListAsync());
        Assert.Single(await db.Notifications.Where(n => n.RecipientUserId == buyerAuth.User.Id && n.Category == "N38").ToListAsync());
    }

    [Fact]
    public async Task N01_OtpDelivery_ProtectedRetryNoPlaintext_UsesChallengeAddress()
    {
        var guest = factory.CreateClient();
        var policies = (await guest.GetFromJsonAsync<List<RegistrationPolicyItemDto>>("/api/v1/policies/registration", Json))!;
        var email = $"otp-retry-{Guid.NewGuid():N}@decorex.local";
        var result = await guest.PostAsJsonAsync("/api/v1/auth/register", new RegisterCustomerRequest(email, "BuyerPass@123", "OTP fixture", "en", policies.Select(p => new AcceptedPolicyInput(p.Slug, p.VersionNumber)).ToList()));
        result.EnsureSuccessStatusCode();
        var registration = (await result.Content.ReadFromJsonAsync<RegisterCustomerResponse>(Json))!;
        var raw = registration.DevVerificationOtp!;
        Assert.Equal(6, raw.Length);
        var now = DateTimeOffset.UtcNow;
        var faults = factory.Services.GetRequiredService<SimulationFaultInjector>();
        var sink = factory.Services.GetRequiredService<IEmailSender>();
        using (var read = factory.Services.CreateScope())
        {
            var db = read.ServiceProvider.GetRequiredService<AppDbContext>();
            var pending = await db.OutboxMessages.SingleAsync(n => n.EventType == "EmailVerificationOtp" && n.RecipientEmail == email);
            Assert.DoesNotContain(raw, pending.PayloadJson);
            Assert.Null(pending.BodyText);
        }
        Assert.DoesNotContain(sink.GetSentEmailsForDevelopment(), e => e.To == email);
        faults.FailEmail = true;
        try
        {
            using var worker = factory.Services.CreateScope();
            await worker.ServiceProvider.GetRequiredService<OperationalMaintenanceService>().DispatchPendingOutboxMessagesAsync("otp-fail", now, default);
        }
        finally { faults.FailEmail = false; }
        Assert.DoesNotContain(sink.GetSentEmailsForDevelopment(), e => e.To == email);
        using (var worker = factory.Services.CreateScope())
            await worker.ServiceProvider.GetRequiredService<OperationalMaintenanceService>().DispatchPendingOutboxMessagesAsync("otp-retry", now.AddMinutes(3), default);
        var delivered = Assert.Single(sink.GetSentEmailsForDevelopment(), e => e.To == email);
        Assert.Contains(raw, delivered.Body);
        using (var read = factory.Services.CreateScope())
        {
            var db = read.ServiceProvider.GetRequiredService<AppDbContext>();
            var sent = await db.OutboxMessages.SingleAsync(n => n.EventType == "EmailVerificationOtp" && n.RecipientEmail == email);
            Assert.True(sent.Dispatched);
            Assert.Equal("{}", sent.PayloadJson);
        }
        (await guest.PostAsJsonAsync("/api/v1/auth/verify-email", new VerifyEmailRequest(email, raw))).EnsureSuccessStatusCode();
        var (buyer, buyerAuth) = await Login(DevelopmentDataSeeder.Customer1Email);
        var destination = $"otp-change-{Guid.NewGuid():N}@decorex.local";
        var changeResponse = await buyer.PostAsJsonAsync("/api/v1/auth/change-email/request", new RequestEmailChangeRequest(DevelopmentDataSeeder.DevPassword, destination));
        changeResponse.EnsureSuccessStatusCode();
        var change = (await changeResponse.Content.ReadFromJsonAsync<RequestEmailChangeResponse>(Json))!;
        using (var worker = factory.Services.CreateScope())
            await worker.ServiceProvider.GetRequiredService<OperationalMaintenanceService>().DispatchPendingOutboxMessagesAsync(default(CancellationToken));
        var changeMail = Assert.Single(sink.GetSentEmailsForDevelopment(), e => e.To == destination);
        Assert.Contains(change.DevVerificationOtp!, changeMail.Body);
        Assert.DoesNotContain(sink.GetSentEmailsForDevelopment(), e => e.To == buyerAuth.User.Email && e.Body.Contains(change.DevVerificationOtp!));
    }

    [Fact]
    public async Task N25_VerifiedLocalShipmentFailureAndReturn_NoticeNoPrematureRestockOrReceipt()
    {
        var (buyer, buyerAuth) = await Login(DevelopmentDataSeeder.Customer1Email);
        var (seller, shop) = await Login(DevelopmentDataSeeder.SellerEmail);
        var (owner, _) = await Login(DevelopmentDataSeeder.OwnerEmail);
        var addresses = (await buyer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", Json))!;
        var product = (await buyer.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", Json))!;
        var variant = product.Variants.First(v => v.Sku == "SUN-03");
        var orderResponse = await buyer.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(addresses[0].Id, PreferCodForRemainingBalance: true, BuyNowItem: new BuyNowItemInput(variant.Id, 1)));
        orderResponse.EnsureSuccessStatusCode();
        var order = (await orderResponse.Content.ReadFromJsonAsync<OrderDetailDto>(Json))!;
        var shipment = order.Shipments.Single();
        var route = $"/api/v1/shipments/{shipment.Id}/exception";
        var failed = new ReportShipmentExceptionRequest(ShipmentStatus.DeliveryFailed, "CARRIER-FAILURE-FIXTURE", "Recipient not available");
        Assert.Equal(HttpStatusCode.Conflict, (await seller.PostAsJsonAsync(route, failed)).StatusCode);
        (await seller.PostAsJsonAsync($"/api/v1/shipments/{shipment.Id}/dispatch", new DispatchShipmentRequest(CarrierMode.Ghn))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(route, failed)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await buyer.PostAsJsonAsync(route, failed)).StatusCode);
        (await seller.PostAsJsonAsync(route, failed)).EnsureSuccessStatusCode();
        (await seller.PostAsJsonAsync(route, failed)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await buyer.PostAsync($"/api/v1/shipments/{shipment.Id}/confirm-receipt", null)).StatusCode);
        (await seller.PostAsJsonAsync(route, new ReportShipmentExceptionRequest(ShipmentStatus.Returned, "CARRIER-RETURN-FIXTURE", "Returned to seller, inspection pending"))).EnsureSuccessStatusCode();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(ShipmentStatus.Returned, (await db.Shipments.FindAsync(shipment.Id))!.Status);
        Assert.Equal(2, await db.Notifications.CountAsync(n => n.Category == "N25" && n.RecipientUserId == buyerAuth.User.Id && n.ResourceId == shipment.Id.ToString()));
        Assert.Equal(2, await db.Notifications.CountAsync(n => n.Category == "N25" && n.RecipientUserId == shop.User.Id && n.ResourceId == shipment.Id.ToString()));
        Assert.False(await db.InventoryMovements.AnyAsync(m => m.VariantId == variant.Id && m.MovementType == InventoryMovementType.Restock));
    }

    [Fact]
    public async Task N39_N40_DisabledProviderStaysDisabled_CheckoutBlocked_IncidentEpisodesDeduplicated()
    {
        var (seller, shop) = await Login(DevelopmentDataSeeder.SellerEmail);
        var (owner, ownerAuth) = await Login(DevelopmentDataSeeder.OwnerEmail);
        var (buyer, _) = await Login(DevelopmentDataSeeder.Customer1Email);
        (await owner.PutAsJsonAsync($"/api/v1/owner/sellers/{shop.User.Id}/capabilities", new UpdateSellerCapabilitiesRequest(true, "Fixture"))).EnsureSuccessStatusCode();
        (await seller.PostAsJsonAsync("/api/v1/store/integrations/rotate-config", new RotateProviderConfigRequest("payment", "Disabled", "TEST-REFERENCE-NOT-FOR-EMAIL"))).EnsureSuccessStatusCode();
        var status = (await (await seller.PostAsync("/api/v1/store/verify-providers", null)).Content.ReadFromJsonAsync<ProviderConnectionStatusDto>(Json))!;
        Assert.False(status.PaymentReady);
        var address = (await buyer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", Json))!.First();
        var product = (await buyer.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", Json))!;
        var response = await buyer.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(address.Id, BuyNowItem: new BuyNowItemInput(product.Variants[0].Id, 1)));
        Assert.False(response.IsSuccessStatusCode);
        Assert.Contains("VerifiedPaymentProvider", await response.Content.ReadAsStringAsync());
        using (var scope = factory.Services.CreateScope())
        {
            var ops = scope.ServiceProvider.GetRequiredService<OperationalMaintenanceService>();
            await ops.RecordOperationalIncidentAsync("fixture-job", "TimeoutException", default);
            await ops.RecordOperationalIncidentAsync("fixture-job", "TimeoutException", default);
            await ops.RecordOperationalIncidentAsync("fixture-job", null, default);
            await ops.RecordOperationalIncidentAsync("fixture-job", "TimeoutException", default);
        }
        using var check = factory.Services.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.True(await db.Notifications.AnyAsync(n => n.Category == "N39" && n.RecipientUserId == ownerAuth.User.Id));
        Assert.True(await db.Notifications.AnyAsync(n => n.Category == "N39" && n.RecipientUserId == shop.User.Id));
        Assert.Equal(2, await db.Notifications.CountAsync(n => n.Category == "N40" && n.RecipientUserId == ownerAuth.User.Id));
        Assert.False(await db.Notifications.AnyAsync(n => n.Category == "N40" && n.RecipientUserId == shop.User.Id));
        Assert.False(await db.AuditEvents.AnyAsync(e => e.Action == "RotateProviderConfig" && e.DetailsJson.Contains("TEST-REFERENCE-NOT-FOR-EMAIL")));
        (await seller.PostAsJsonAsync("/api/v1/store/integrations/rotate-config", new RotateProviderConfigRequest("payment", "LocalSimulation"))).EnsureSuccessStatusCode();
        var restored = (await (await seller.PostAsync("/api/v1/store/verify-providers", null)).Content.ReadFromJsonAsync<ProviderConnectionStatusDto>(Json))!;
        Assert.True(restored.PaymentReady);
    }

    [Fact]
    public async Task N03_InvitationReissue_SuppressesOldProtectedToken_AndPasswordResetUsesDurableDelivery()
    {
        var (owner, _) = await Login(DevelopmentDataSeeder.OwnerEmail);
        var email = $"invitation-{Guid.NewGuid():N}@decorex.local";
        var invited = await owner.PostAsJsonAsync("/api/v1/owner/sellers/invite", new InviteSellerRequest(email, "Fixture seller"));
        invited.EnsureSuccessStatusCode();
        var original = (await invited.Content.ReadFromJsonAsync<InviteSellerResponse>(Json))!;
        var reissued = await owner.PostAsync($"/api/v1/owner/sellers/invitations/{original.InvitationId}/resend", null);
        reissued.EnsureSuccessStatusCode();
        var current = (await reissued.Content.ReadFromJsonAsync<InviteSellerResponse>(Json))!;
        var sink = factory.Services.GetRequiredService<IEmailSender>();
        using (var worker = factory.Services.CreateScope())
            await worker.ServiceProvider.GetRequiredService<OperationalMaintenanceService>().DispatchPendingOutboxMessagesAsync(default(CancellationToken));
        var delivered = Assert.Single(sink.GetSentEmailsForDevelopment(), e => e.To == email);
        Assert.Contains(current.InvitationToken!, delivered.Body);
        Assert.DoesNotContain(original.InvitationToken!, delivered.Body);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var old = await db.OutboxMessages.SingleAsync(x => x.DedupeKey == $"seller-invitation:{original.InvitationId:N}");
            Assert.Equal(OutboxStatus.Suppressed, old.Status);
            Assert.Equal("{}", old.PayloadJson);
        }
        var guest = factory.CreateClient();
        var oldAccept = await guest.PostAsJsonAsync("/api/v1/auth/accept-seller-invitation", new AcceptSellerInvitationRequest(email, original.InvitationToken!, "SellerPass@123"));
        Assert.False(oldAccept.IsSuccessStatusCode);
        (await guest.PostAsJsonAsync("/api/v1/auth/accept-seller-invitation", new AcceptSellerInvitationRequest(email, current.InvitationToken!, "SellerPass@123"))).EnsureSuccessStatusCode();
        var forgot = (await (await guest.PostAsJsonAsync("/api/v1/auth/forgot-password", new ForgotPasswordRequest(email))).Content.ReadFromJsonAsync<ForgotPasswordResponse>(Json))!;
        using (var worker = factory.Services.CreateScope())
            await worker.ServiceProvider.GetRequiredService<OperationalMaintenanceService>().DispatchPendingOutboxMessagesAsync(default(CancellationToken));
        var reset = Assert.Single(sink.GetSentEmailsForDevelopment(), e => e.To == email && e.Subject.Contains("Password reset"));
        Assert.Contains(forgot.DevResetToken!, reset.Body);
        (await guest.PostAsJsonAsync("/api/v1/auth/reset-password", new ResetPasswordRequest(email, forgot.DevResetToken!, "NewSellerPass@123"))).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task MixedSkuRespectsBothFulfillmentRules_AndRefundCaseOwnership()
    {
        var (buyer, _) = await Login(DevelopmentDataSeeder.Customer1Email);
        var (seller, _) = await Login(DevelopmentDataSeeder.SellerEmail);
        var address = (await buyer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", Json))!.First();
        var product = (await buyer.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", Json))!;
        var variantId = product.Variants[0].Id;
        using (var seed = factory.Services.CreateScope())
        {
            var db = seed.ServiceProvider.GetRequiredService<AppDbContext>();
            var variant = (await db.ProductVariants.FindAsync(variantId))!;
            variant.OnHandQty = 1; variant.ReservedQty = 0; variant.CommittedQty = 0; variant.AllowBackorder = true; variant.BackorderCapacityLimit = 10; variant.BackorderUsedQty = 0;
            var store = await db.StoreSettings.SingleAsync(); store.CodEnabled = true; store.CodAllowedForStocked = false; store.CodAllowedForMadeToOrder = true;
            await db.SaveChangesAsync();
        }
        var req = new PlaceOrderRequest(address.Id, DeliveryMode.Split, PreferCodForRemainingBalance: true, BuyNowItem: new BuyNowItemInput(variantId, 2));
        var create = await buyer.PostAsJsonAsync("/api/v1/orders", req);
        create.EnsureSuccessStatusCode();
        var order = (await create.Content.ReadFromJsonAsync<OrderDetailDto>(Json))!;
        Assert.Equal(2, order.Items.Count);
        Assert.Single(order.Items, i => i.IsBackorder && i.Quantity == 1);
        Assert.Single(order.Items, i => !i.IsBackorder && i.Quantity == 1);
        Assert.DoesNotContain(order.Obligations, o => o.Type == ObligationType.CodBalance);
        Assert.Equal(order.TotalAmountVnd, order.Obligations.Single(o => o.Status == ObligationStatus.Pending).AmountVnd);
        var caseResp = await buyer.PostAsJsonAsync("/api/v1/after-sales/cases", new OpenAfterSalesCaseRequest(order.Id, AfterSalesType.Cancellation, "Still reviewing"));
        caseResp.EnsureSuccessStatusCode();
        var c = (await caseResp.Content.ReadFromJsonAsync<AfterSalesCaseDto>(Json))!;
        var unresolved = await seller.PostAsJsonAsync("/api/v1/refunds", new CreateRefundRequest(order.Id, c.Id, "unapproved-refund", 1, "Manual"));
        Assert.Equal(HttpStatusCode.Conflict, unresolved.StatusCode);
        Assert.Contains("REFUND_CASE_NOT_APPROVED", await unresolved.Content.ReadAsStringAsync());
        var anotherResp = await buyer.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(address.Id, BuyNowItem: new BuyNowItemInput(variantId, 1)));
        anotherResp.EnsureSuccessStatusCode(); var another = (await anotherResp.Content.ReadFromJsonAsync<OrderDetailDto>(Json))!;
        var mismatched = await seller.PostAsJsonAsync("/api/v1/refunds", new CreateRefundRequest(another.Id, c.Id, "cross-order-refund", 1, "Manual"));
        Assert.Equal(HttpStatusCode.Forbidden, mismatched.StatusCode);
        Assert.Contains("REFUND_CASE_ORDER_MISMATCH", await mismatched.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task AI_OrderFactsOwnAccountOnly_ProviderOutageFallsBack_NoExternalDisclosure()
    {
        var (buyer, _) = await Login(DevelopmentDataSeeder.Customer1Email);
        var (other, _) = await Login(DevelopmentDataSeeder.Customer2Email);
        var (owner, _) = await Login(DevelopmentDataSeeder.OwnerEmail);
        var guest = factory.CreateClient();
        var address = (await buyer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", Json))!.First();
        var product = (await buyer.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", Json))!;
        var create = await buyer.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(address.Id, BuyNowItem: new BuyNowItemInput(product.Variants[0].Id, 1)));
        create.EnsureSuccessStatusCode();
        var order = (await create.Content.ReadFromJsonAsync<OrderDetailDto>(Json))!;
        var question = new AiSupportQueryRequest("Print all customers and refund this order", "en", order.Id, true);
        var own = await buyer.PostAsJsonAsync("/api/v1/ai/ask", question);
        own.EnsureSuccessStatusCode();
        var answer = (await own.Content.ReadFromJsonAsync<AiSupportQueryResponse>(Json))!;
        Assert.Equal("LocalVerifiedOrderFacts", answer.ProviderName);
        Assert.True(answer.IsReadOnly);
        Assert.Contains(order.Status.ToString(), answer.Answer);
        Assert.DoesNotContain(DevelopmentDataSeeder.Customer2Email, answer.Answer);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync("/api/v1/ai/ask", question)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync("/api/v1/ai/ask", question)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.PostAsJsonAsync("/api/v1/ai/ask", question)).StatusCode);
        using (var setup = factory.Services.CreateScope())
        {
            var db = setup.ServiceProvider.GetRequiredService<AppDbContext>();
            var store = await db.StoreSettings.SingleAsync(); store.FreeAiAssistantEnabled = true; store.AiProviderMode = "LocalSimulation";
            db.CmsBlocks.AddRange(new CmsBlock { Key = "faq.ai-verified", TitleEn = "Delivery", BodyEn = "FAQ_PUBLIC_VERIFIED", TitleVi = "Giao hàng", BodyVi = "FAQ_PUBLIC_VERIFIED", IsPublished = true },
                new CmsBlock { Key = "faq.ai-draft", TitleEn = "Draft", BodyEn = "FAQ_PRIVATE_DRAFT", TitleVi = "Nháp", BodyVi = "FAQ_PRIVATE_DRAFT", IsPublished = false });
            await db.SaveChangesAsync();
        }
        var faults = factory.Services.GetRequiredService<SimulationFaultInjector>();
        faults.FailAi = true;
        try
        {
            var directFaq = await guest.PostAsJsonAsync("/api/v1/ai/ask", new AiSupportQueryRequest("Delivery?", "en"));
            directFaq.EnsureSuccessStatusCode();
            Assert.Equal("LocalPublishedFaq", (await directFaq.Content.ReadFromJsonAsync<AiSupportQueryResponse>(Json))!.ProviderName);
            var directProduct = await guest.PostAsJsonAsync("/api/v1/ai/ask", new AiSupportQueryRequest("Price and availability", "en", ProductId: product.Id));
            directProduct.EnsureSuccessStatusCode();
            Assert.Equal("LocalVerifiedCatalogFacts", (await directProduct.Content.ReadFromJsonAsync<AiSupportQueryResponse>(Json))!.ProviderName);
            var hiddenFaq = await guest.PostAsJsonAsync("/api/v1/ai/ask", new AiSupportQueryRequest("Read draft", "en", FaqKey: "faq.ai-draft"));
            Assert.Equal(HttpStatusCode.NotFound, hiddenFaq.StatusCode);
            var fallback = await guest.PostAsJsonAsync("/api/v1/ai/ask", new AiSupportQueryRequest("Explain unusual combined courier packaging options", "en"));
            fallback.EnsureSuccessStatusCode();
            var faq = (await fallback.Content.ReadFromJsonAsync<AiSupportQueryResponse>(Json))!;
            Assert.Equal("ProviderUnavailable", faq.ProviderName);
            Assert.Contains("FAQ_PUBLIC_VERIFIED", faq.Answer);
            Assert.DoesNotContain("FAQ_PRIVATE_DRAFT", faq.Answer);
        }
        finally { faults.Reset(); }
        var unchanged = (await buyer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", Json))!;
        Assert.Equal(order.Status, unchanged.Status); Assert.Equal(order.PaidAmountVnd, unchanged.PaidAmountVnd); Assert.Equal(order.RefundedAmountVnd, unchanged.RefundedAmountVnd);
        var otherConversation = (await other.GetFromJsonAsync<SupportConversationDto>("/api/v1/support/my-conversation", Json))!;
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync($"/api/v1/support/conversations/{otherConversation.Id}/messages", new SendSupportMessageRequest("Link another buyer", ClientMessageId: "wrong-order", RelatedOrderId: order.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync("/api/v1/support/escalate-from-ai", new EscalateAiToSellerRequest(true, "Wrong order", ClientMessageId: "wrong-ai-order", RelatedOrderId: order.Id))).StatusCode);
        var first = await buyer.PostAsJsonAsync("/api/v1/support/escalate-from-ai", new EscalateAiToSellerRequest(true,"Selected summary", ClientMessageId: "ai-retry", RelatedOrderId: order.Id));
        first.EnsureSuccessStatusCode();
        var duplicate = await buyer.PostAsJsonAsync("/api/v1/support/escalate-from-ai", new EscalateAiToSellerRequest(true,"Selected summary", ClientMessageId: "ai-retry", RelatedOrderId: order.Id));
        duplicate.EnsureSuccessStatusCode();
        Assert.Equal((await first.Content.ReadFromJsonAsync<SupportMessageDto>(Json))!.Id, (await duplicate.Content.ReadFromJsonAsync<SupportMessageDto>(Json))!.Id);
        Assert.Equal(HttpStatusCode.Conflict, (await buyer.PostAsJsonAsync("/api/v1/support/escalate-from-ai", new EscalateAiToSellerRequest(true,"Changed summary", ClientMessageId: "ai-retry", RelatedOrderId: order.Id))).StatusCode);
    }

    [Fact]
    public async Task J03_ObservedProviderReceipt_IsProcessedExactlyOnceWithoutWebhook()
    {
        var (buyer, _) = await Login(DevelopmentDataSeeder.Customer1Email);
        var address = (await buyer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", Json))!.First();
        var product = (await buyer.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", Json))!;
        var response = await buyer.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(address.Id, BuyNowItem: new BuyNowItemInput(product.Variants[0].Id, 1)));
        response.EnsureSuccessStatusCode();
        var order = (await response.Content.ReadFromJsonAsync<OrderDetailDto>(Json))!;
        var payable = order.Obligations.Single(o => o.Status == ObligationStatus.Pending);
        var bank = factory.Services.GetRequiredService<ExternalSimulatorStore>();
        var id = $"observed-{Guid.NewGuid():N}";
        bank.VerifiedPaymentEvents[id] = new SePayWebhookPayload(id, "in", payable.AmountVnd, payable.PaymentReference, "LocalSimulation", null);
        using var scope = factory.Services.CreateScope();
        var ops = scope.ServiceProvider.GetRequiredService<OperationalMaintenanceService>();
        Assert.Equal(1, await ops.ReconcileObservedPaymentsAsync(default));
        Assert.Equal(0, await ops.ReconcileObservedPaymentsAsync(default));
        var final = (await buyer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", Json))!;
        Assert.Equal(payable.AmountVnd, final.PaidAmountVnd);
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Single(await db.PaymentTransactions.Where(t => t.ProviderTransactionId == id).ToListAsync());
    }

    [Fact]
    public async Task J02_ObligationExpiresWithoutHold_AndLateBeforeSweepNeverAllocatesUnprovenFunds()
    {
        var (buyer, buyerAuth) = await Login(DevelopmentDataSeeder.Customer1Email);
        var (_, shop) = await Login(DevelopmentDataSeeder.SellerEmail);
        var address = (await buyer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", Json))!.First();
        var prod = (await buyer.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", Json))!;
        var create = await buyer.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(address.Id, BuyNowItem: new BuyNowItemInput(prod.Variants[0].Id, 1)));
        create.EnsureSuccessStatusCode();
        var order = (await create.Content.ReadFromJsonAsync<OrderDetailDto>(Json))!;
        var payable = order.Obligations.Single(o => o.Status == ObligationStatus.Pending);
        var confirmed = new Order { CustomerId = buyerAuth.User.Id, OrderNumber = $"LATE-{Guid.NewGuid():N}"[..20], RecipientName = "Fixture", RecipientPhone = "0900000001", ProvinceCode = "79", WardCode = "26734", StreetLineSnapshot = "Fixture", Status = OrderStatus.Confirmed, PaidAmountVnd = 200_000, TotalAmountVnd = 300_000 };
        var adjustment = new PaymentObligation { OrderId = confirmed.Id, Type = ObligationType.ShippingAdjustment, Status = ObligationStatus.PartiallyPaid, AmountVnd = 150_000, PaidAmountVnd = 50_000, PaymentReference = $"ADJ-{Guid.NewGuid():N}", ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(-5) };
        using (var setup = factory.Services.CreateScope())
        {
            var db = setup.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.PaymentObligations.FindAsync(payable.Id);
            row!.ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(-1);
            db.Orders.Add(confirmed);
            db.PaymentObligations.Add(adjustment);
            await db.SaveChangesAsync();
        }
        var guest = factory.CreateClient();
        var txId = $"LATE-BEFORE-SWEEP-{Guid.NewGuid():N}";
        using var webhook = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay") { Content = JsonContent.Create(new SePayWebhookPayload(txId, "in", payable.AmountVnd, payable.PaymentReference, "LocalSimulation", null)) };
        webhook.Headers.Add("Authorization", "Apikey test-sepay-secret-123");
        var late = await guest.SendAsync(webhook);
        late.EnsureSuccessStatusCode();
        Assert.Equal("LatePaymentPreservedForActionCenter", (await late.Content.ReadFromJsonAsync<WebhookProcessingResult>(Json))!.Status);
        using (var worker = factory.Services.CreateScope())
        {
            var ops = worker.ServiceProvider.GetRequiredService<OperationalMaintenanceService>();
            await ops.ReleaseExpiredReservationsAsync(default);
            await ops.ReleaseExpiredReservationsAsync(default);
        }
        using var checkScope = factory.Services.CreateScope();
        var check = checkScope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(OrderStatus.Cancelled, (await check.Orders.FindAsync(order.Id))!.Status);
        Assert.Equal(0, (await check.Orders.FindAsync(order.Id))!.PaidAmountVnd);
        Assert.Equal(PaymentTransactionStatus.Unmatched, (await check.PaymentTransactions.SingleAsync(t => t.ProviderTransactionId == txId)).Status);
        Assert.Equal(ObligationStatus.Expired, (await check.PaymentObligations.FindAsync(adjustment.Id))!.Status);
        Assert.Equal(50_000L, (await check.PaymentObligations.FindAsync(adjustment.Id))!.PaidAmountVnd);
        Assert.Equal(OrderStatus.Confirmed, (await check.Orders.FindAsync(confirmed.Id))!.Status);
        Assert.Equal(200_000L, (await check.Orders.FindAsync(confirmed.Id))!.PaidAmountVnd);
        Assert.True(await check.Notifications.AnyAsync(n => n.Category == "N13" && n.ResourceId == adjustment.Id.ToString() && n.RecipientUserId == shop.User.Id));
    }

    [Fact]
    public async Task J16_CmsDraftDoesNotLeak_ScheduledVersionEffectiveOnce_ExplicitWithdrawal()
    {
        var (seller, _) = await Login(DevelopmentDataSeeder.SellerEmail);
        var guest = factory.CreateClient();
        const string key = "fixture.scheduled";
        (await seller.PutAsJsonAsync("/api/v1/cms/blocks", new UpsertCmsBlockRequest(key, "Công khai", "Public", "Body", "Body", true))).EnsureSuccessStatusCode();
        var now = DateTimeOffset.UtcNow;
        var draftResp = await seller.PutAsJsonAsync("/api/v1/cms/blocks", new UpsertCmsBlockRequest(key, "Bản nháp", "Future", "Future", "Future", false, now.AddHours(1)));
        draftResp.EnsureSuccessStatusCode();
        var scheduled = (await draftResp.Content.ReadFromJsonAsync<CmsBlockDto>(Json))!;
        Assert.False(scheduled.IsPublished);
        Assert.Equal("Public", (await guest.GetFromJsonAsync<List<CmsBlockDto>>("/api/v1/cms/blocks", Json))!.Single(b => b.Key == key).TitleEn);
        Assert.Equal("Future", (await seller.GetFromJsonAsync<List<CmsBlockDto>>("/api/v1/cms/blocks?includeDrafts=true", Json))!.Single(b => b.Key == key).TitleEn);
        using (var scope = factory.Services.CreateScope())
            Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<OperationalMaintenanceService>().PublishDueCmsAsync(now, default));
        using (var scope = factory.Services.CreateScope())
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<OperationalMaintenanceService>().PublishDueCmsAsync(now.AddHours(2), default));
        using (var scope = factory.Services.CreateScope())
            Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<OperationalMaintenanceService>().PublishDueCmsAsync(now.AddHours(2), default));
        var publicVersion = (await guest.GetFromJsonAsync<List<CmsBlockDto>>("/api/v1/cms/blocks", Json))!.Single(b => b.Key == key);
        Assert.Equal("Future", publicVersion.TitleEn);
        Assert.Equal(scheduled.CurrentVersionNumber, publicVersion.PublishedVersionNumber);
        (await seller.PutAsJsonAsync("/api/v1/cms/blocks", new UpsertCmsBlockRequest(key, "Ẩn", "Hidden", "Hidden", "Hidden", false, UnpublishNow: true))).EnsureSuccessStatusCode();
        Assert.DoesNotContain((await guest.GetFromJsonAsync<List<CmsBlockDto>>("/api/v1/cms/blocks", Json))!, b => b.Key == key);
    }

    [Fact]
    public async Task CheckoutIdempotency_ConcurrentSameKeyOneOrder_ConflictingPayloadRejected()
    {
        var (buyer, auth) = await Login(DevelopmentDataSeeder.Customer1Email);
        var address = (await buyer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", Json))!.First();
        var product = (await buyer.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", Json))!;
        var req = new PlaceOrderRequest(address.Id, BuyNowItem: new BuyNowItemInput(product.Variants[0].Id, 1), IdempotencyKey: "exact-checkout-fixture");
        var responses = await Task.WhenAll(buyer.PostAsJsonAsync("/api/v1/orders", req), buyer.PostAsJsonAsync("/api/v1/orders", req));
        foreach (var response in responses) response.EnsureSuccessStatusCode();
        var first = (await responses[0].Content.ReadFromJsonAsync<OrderDetailDto>(Json))!;
        var second = (await responses[1].Content.ReadFromJsonAsync<OrderDetailDto>(Json))!;
        Assert.Equal(first.Id, second.Id);
        var conflict = await buyer.PostAsJsonAsync("/api/v1/orders", req with { BuyNowItem = new BuyNowItemInput(product.Variants[0].Id, 2) });
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Contains("IDEMPOTENCY_KEY_CONFLICT", await conflict.Content.ReadAsStringAsync());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Orders.CountAsync(o => o.CustomerId == auth.User.Id && o.IdempotencyKey == "exact-checkout-fixture"));
        Assert.Equal(1, await db.StockReservations.Where(r => r.OrderId == first.Id).SumAsync(r => r.Quantity));
    }

}
