using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Services;
using Xunit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class Cluster4_ChatAndCustomGuardsTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _guest;

    public Cluster4_ChatAndCustomGuardsTests(DecorexApiFactory factory)
    {
        _factory = factory;
        _guest = factory.CreateClient();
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

    [Fact]
    public async Task Cluster4_SupportChat_Idempotency_PrivateMedia_OwnerIsolation_AiEscalation_And_UnifiedInbox()
    {
        var customer1 = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);
        var customer2 = await LoginAsAsync(DevelopmentDataSeeder.Customer2Email);
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var owner = await LoginAsAsync(DevelopmentDataSeeder.OwnerEmail);

        // 1. Guest cannot access support chat (401)
        Assert.Equal(HttpStatusCode.Unauthorized, (await _guest.GetAsync("/api/v1/support/my-conversation")).StatusCode);

        // 2. Customer1 gets/creates their single long-lived support conversation
        var conv = await customer1.GetFromJsonAsync<SupportConversationDto>("/api/v1/support/my-conversation", JsonOpts);
        Assert.NotNull(conv);

        // 3. Upload PrivateSupportChat image -> Customer1 & Seller 200; Guest 401; Customer2 & Owner 403!
        using var form = new MultipartFormDataContent();
        var png = new ByteArrayContent(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00 });
        png.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(png, "file", "support-photo.png");
        form.Add(new StringContent("PrivateSupportChat"), "scope");
        form.Add(new StringContent(conv!.Id.ToString()), "relatedEntityId");
        var media = await (await customer1.PostAsync("/api/v1/media", form))
            .Content.ReadFromJsonAsync<Decorex.Api.Controllers.MediaAssetDto>(JsonOpts);
        Assert.NotNull(media);

        Assert.Equal(HttpStatusCode.OK, (await customer1.GetAsync(media!.DownloadUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await seller.GetAsync(media.DownloadUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _guest.GetAsync(media.DownloadUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer2.GetAsync(media.DownloadUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(media.DownloadUrl)).StatusCode);

        // 4. Send message with ClientMessageId -> duplicate retry returns exact same message Id
        var clientMsgId = $"cmsg-{Guid.NewGuid():N}";
        var m1 = await (await customer1.PostAsJsonAsync($"/api/v1/support/conversations/{conv.Id}/messages",
            new SendSupportMessageRequest("Hi shop, I have a question about wool care.", new List<Guid> { media.Id }, clientMsgId)))
            .Content.ReadFromJsonAsync<SupportMessageDto>(JsonOpts);
        var m2 = await (await customer1.PostAsJsonAsync($"/api/v1/support/conversations/{conv.Id}/messages",
            new SendSupportMessageRequest("Hi shop, I have a question about wool care.", new List<Guid> { media.Id }, clientMsgId)))
            .Content.ReadFromJsonAsync<SupportMessageDto>(JsonOpts);
        Assert.Equal(m1!.Id, m2!.Id);
        Assert.Single(m1.AttachmentMediaIds);
        Assert.Equal(HttpStatusCode.Conflict, (await customer1.PostAsJsonAsync($"/api/v1/support/conversations/{conv.Id}/messages",
            new SendSupportMessageRequest("Different body", new List<Guid> { media.Id }, clientMsgId))).StatusCode);


        // 5. Owner and Customer2 strictly blocked (403) from reading or posting in Customer1's support thread
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/v1/support/conversations/{conv.Id}/messages")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer2.GetAsync($"/api/v1/support/conversations/{conv.Id}/messages")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync("/api/v1/seller/inbox")).StatusCode);

        // 6. AI -> Seller escalation requires explicit consent (false -> 400; true -> 201)
        var noConsent = await customer1.PostAsJsonAsync("/api/v1/support/escalate-from-ai",
            new EscalateAiToSellerRequest(false, "User asked about yarn washing"));
        Assert.Equal(HttpStatusCode.BadRequest, noConsent.StatusCode);

        var escalated = await (await customer1.PostAsJsonAsync("/api/v1/support/escalate-from-ai",
            new EscalateAiToSellerRequest(true, "User asked about yarn washing", "Please advise")))
            .Content.ReadFromJsonAsync<SupportMessageDto>(JsonOpts);
        Assert.True(escalated!.IsFromAiEscalation);

        // 7. Seller Unified Inbox aggregates Support + Custom threads and supports read markers
        var inbox = await seller.GetFromJsonAsync<List<SellerUnifiedInboxItemDto>>("/api/v1/seller/inbox", JsonOpts);
        Assert.Contains(inbox!, i => i.ThreadType == "Support" && i.ThreadId == conv.Id && i.UnreadCount >= 1);

        (await seller.PostAsync($"/api/v1/support/conversations/{conv.Id}/read", null)).EnsureSuccessStatusCode();
        var inboxAfterRead = await seller.GetFromJsonAsync<List<SellerUnifiedInboxItemDto>>("/api/v1/seller/inbox", JsonOpts);
        Assert.Equal(0, inboxAfterRead!.First(i => i.ThreadId == conv.Id).UnreadCount);
    }

    [Fact]
    public async Task Cluster4_CustomDesign_StrictGuards_And_PostDepositAmendments()
    {
        var customer1 = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var addresses = await customer1.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);

        var originallyRequested = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(3));
        // 1. Create custom request -> Quote BEFORE DesignRevision approval MUST fail (409 DESIGN_REVISION_APPROVAL_REQUIRED)
        var custom = await (await customer1.PostAsJsonAsync("/api/v1/custom-requests",
            new CreateCustomRequestDto("Bespoke Corgi Plush", "25cm crochet corgi with scarf", 700_000, originallyRequested)))
            .Content.ReadFromJsonAsync<CustomRequestDetailDto>(JsonOpts);

        var earlyQuote = await seller.PostAsJsonAsync($"/api/v1/custom-requests/{custom!.Id}/quotes",
            new CreateCustomQuoteRequest(650_000, 30_000, 300_000, 7, 5));
        Assert.Equal(HttpStatusCode.Conflict, earlyQuote.StatusCode);
        Assert.Contains("DESIGN_REVISION_APPROVAL_REQUIRED", await earlyQuote.Content.ReadAsStringAsync());

        // 2. Propose & approve DesignRevision -> Quote succeeds -> Customer accepts -> Convert to order
        var rev = await (await seller.PostAsJsonAsync($"/api/v1/custom-requests/{custom.Id}/revisions",
            new ProposeDesignRevisionRequest("Corgi sketch v1", null)))
            .Content.ReadFromJsonAsync<CustomDesignRevisionDto>(JsonOpts);
        (await customer1.PostAsync($"/api/v1/custom-requests/{custom.Id}/revisions/{rev!.Id}/approve", null)).EnsureSuccessStatusCode();

        var quote = await (await seller.PostAsJsonAsync($"/api/v1/custom-requests/{custom.Id}/quotes",
            new CreateCustomQuoteRequest(650_000, 30_000, 300_000, 7, 5)))
            .Content.ReadFromJsonAsync<CustomQuoteDto>(JsonOpts);
        (await customer1.PostAsync($"/api/v1/custom-requests/{custom.Id}/quotes/{quote!.Id}/accept", null)).EnsureSuccessStatusCode();

        var order = await (await customer1.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addresses![0].Id, AcceptedCustomRequestId: custom.Id)))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);

        // 3. Start production BEFORE deposit verified -> 409 DEPOSIT_NOT_VERIFIED
        var earlyProd = await seller.PostAsync($"/api/v1/custom-requests/{custom.Id}/start-production", null);
        Assert.Equal(HttpStatusCode.Conflict, earlyProd.StatusCode);
        Assert.Contains("DEPOSIT_NOT_VERIFIED", await earlyProd.Content.ReadAsStringAsync());

        var beforePay = await customer1.GetFromJsonAsync<CustomRequestDetailDto>($"/api/v1/custom-requests/{custom.Id}", JsonOpts);
        Assert.Null(beforePay!.CommitmentSatisfiedAtUtc);
        Assert.Null(beforePay.CommittedDeadlineUtc);
        // 4. Pay deposit via simulated webhook -> Start production succeeds!
        var depositOb = order!.Obligations.First(o => o.Type is ObligationType.FixedDeposit or ObligationType.MadeToOrderDeposit);
        using var whReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay");
        whReq.Headers.Add("Authorization", "Apikey test-sepay-secret-123");
        whReq.Content = JsonContent.Create(new SePayWebhookPayload(
            $"TX-C4-{Guid.NewGuid():N}", "in", depositOb.AmountVnd, depositOb.PaymentReference, "LocalSimulation", null));
        var beforeReceipt = DateTimeOffset.UtcNow.AddSeconds(-1);
        (await _guest.SendAsync(whReq)).EnsureSuccessStatusCode();
        var committed = await customer1.GetFromJsonAsync<CustomRequestDetailDto>($"/api/v1/custom-requests/{custom.Id}", JsonOpts);
        Assert.NotNull(committed!.CommitmentSatisfiedAtUtc);
        Assert.True(committed.CommitmentSatisfiedAtUtc >= beforeReceipt);
        Assert.Equal(originallyRequested, committed.DesiredDate);
        var baseVn = DateOnly.FromDateTime(committed.CommitmentSatisfiedAtUtc.Value.ToOffset(TimeSpan.FromHours(7)).DateTime);
        Assert.Equal(CustomCommitmentDeadline.EndOfVietnamDayUtc(baseVn.AddDays(7)), committed.CommittedDeadlineUtc);

        var started = await (await seller.PostAsync($"/api/v1/custom-requests/{custom.Id}/start-production", null))
            .Content.ReadFromJsonAsync<CustomRequestDetailDto>(JsonOpts);
        Assert.Equal(CustomRequestStatus.InProduction, started!.Status);
        Assert.Equal(committed.CommitmentSatisfiedAtUtc, started.CommitmentSatisfiedAtUtc);
        Assert.Equal(committed.CommittedDeadlineUtc, started.CommittedDeadlineUtc);

        // 5. Post-deposit amendment: Rejected preserves original agreement; Accepted (+50k) updates order & creates obligation
        var origTotal = order.TotalAmountVnd;
        var amd1 = await (await seller.PostAsJsonAsync($"/api/v1/custom-requests/{custom.Id}/amendments",
            new ProposeCustomAmendmentRequest("Add embroidered collar (+100k)", 100_000, 0, 9)))
            .Content.ReadFromJsonAsync<CustomAmendmentDto>(JsonOpts);
        Assert.Equal(AmendmentProposalStatus.PendingCustomerApproval, amd1!.Status);

        var rej1 = await (await customer1.PostAsJsonAsync($"/api/v1/custom-requests/{custom.Id}/amendments/{amd1.Id}/respond",
            new RespondCustomAmendmentRequest(false, "Keep original design")))
            .Content.ReadFromJsonAsync<CustomAmendmentDto>(JsonOpts);
        Assert.Equal(AmendmentProposalStatus.Rejected, rej1!.Status);

        var orderAfterRej = await customer1.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        Assert.Equal(origTotal, orderAfterRej!.TotalAmountVnd);

        var amd2 = await (await seller.PostAsJsonAsync($"/api/v1/custom-requests/{custom.Id}/amendments",
            new ProposeCustomAmendmentRequest("Add mini bell (+50k)", 50_000, 0, 8)))
            .Content.ReadFromJsonAsync<CustomAmendmentDto>(JsonOpts);
        var race = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => customer1.PostAsJsonAsync(
            $"/api/v1/custom-requests/{custom.Id}/amendments/{amd2!.Id}/respond", new RespondCustomAmendmentRequest(true, "Sounds great"))));
        Assert.Single(race, r => r.IsSuccessStatusCode);
        Assert.Single(race, r => r.StatusCode == HttpStatusCode.Conflict);
        var acc2 = await race.Single(r => r.IsSuccessStatusCode).Content.ReadFromJsonAsync<CustomAmendmentDto>(JsonOpts);
        Assert.Equal(AmendmentProposalStatus.Accepted, acc2!.Status);

        var orderAfterAcc = await customer1.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        Assert.Equal(origTotal + 50_000, orderAfterAcc!.TotalAmountVnd);
        Assert.Equal(order.SubtotalVnd + 50_000, orderAfterAcc.SubtotalVnd);
        Assert.NotNull(amd2!.NewTargetDeadline);
        var obligation = Assert.Single(orderAfterAcc.Obligations, o => o.PaymentReference.StartsWith("DEC-AMD-", StringComparison.Ordinal));
        Assert.Equal(50_000L, obligation.AmountVnd);
        Assert.False(string.IsNullOrWhiteSpace(obligation.QrCodePayload));
        var amendedDetail = await customer1.GetFromJsonAsync<CustomRequestDetailDto>($"/api/v1/custom-requests/{custom.Id}", JsonOpts);
        Assert.Equal(originallyRequested, amendedDetail!.DesiredDate);
        Assert.Equal(committed.CommitmentSatisfiedAtUtc, amendedDetail.CommitmentSatisfiedAtUtc);
        Assert.Equal(CustomCommitmentDeadline.EndOfVietnamDayUtc(amd2.NewTargetDeadline!.Value), amendedDetail.CommittedDeadlineUtc);
        var buyerNotifications = (await customer1.GetFromJsonAsync<List<NotificationDto>>("/api/v1/notifications", JsonOpts))!;
        Assert.Equal(2, buyerNotifications.Count(n => n.Category == "N16"));
        Assert.DoesNotContain(buyerNotifications, n => n.Category == "N17");
        var sellerNotifications = (await seller.GetFromJsonAsync<List<NotificationDto>>("/api/v1/notifications", JsonOpts))!;
        Assert.Equal(2, sellerNotifications.Count(n => n.Category == "N17"));
        Assert.DoesNotContain(sellerNotifications, n => n.Category == "N16");

        // Real paid production: multi-media proof, correction requested, stale approval rejected, latest proof acknowledged.
        var proofResponse = await seller.PostAsJsonAsync($"/api/v1/custom-requests/{custom.Id}/proofs",
            new SubmitFinishedProofRequest("Finished photos", null, new List<Guid> { await MediaFixture.UploadImageAsync(seller, MediaAccessScope.PrivateCustomRequest, custom.Id), await MediaFixture.UploadImageAsync(seller, MediaAccessScope.PrivateCustomRequest, custom.Id) }));
        proofResponse.EnsureSuccessStatusCode();
        var proof = (await proofResponse.Content.ReadFromJsonAsync<FinishedProofDto>(JsonOpts))!;
        Assert.Equal(2, proof.ProofMediaIds!.Count);
        (await customer1.PostAsJsonAsync($"/api/v1/custom-requests/{custom.Id}/proofs/{proof.Id}/reject",
            new RequestCustomVersionChanges("Please correct the ribbon"))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await customer1.PostAsync($"/api/v1/custom-requests/{custom.Id}/proofs/{proof.Id}/approve", null)).StatusCode);
        var secondProof = (await (await seller.PostAsJsonAsync($"/api/v1/custom-requests/{custom.Id}/proofs",
            new SubmitFinishedProofRequest("Corrected ribbon", null, new List<Guid> { await MediaFixture.UploadImageAsync(seller, MediaAccessScope.PrivateCustomRequest, custom.Id) })))
            .Content.ReadFromJsonAsync<FinishedProofDto>(JsonOpts))!;
        Assert.Equal(proof.VersionNumber + 1, secondProof.VersionNumber);
        var approved = (await (await customer1.PostAsync($"/api/v1/custom-requests/{custom.Id}/proofs/{secondProof.Id}/approve", null))
            .Content.ReadFromJsonAsync<CustomRequestDetailDto>(JsonOpts))!;
        Assert.Equal(CustomRequestStatus.ProofApproved, approved.Status);
        Assert.NotNull(approved.Proofs.Single(p => p.Id == proof.Id).ChangesRequestedAtUtc);
        Assert.True(approved.Proofs.Single(p => p.Id == secondProof.Id).IsApprovedByCustomer);
        var restart = await seller.PostAsync($"/api/v1/custom-requests/{custom.Id}/start-production", null);
        Assert.Equal(HttpStatusCode.Conflict, restart.StatusCode);
        var unchanged = await customer1.GetFromJsonAsync<CustomRequestDetailDto>($"/api/v1/custom-requests/{custom.Id}", JsonOpts);
        Assert.Equal(CustomRequestStatus.ProofApproved, unchanged!.Status);
        var future = baseVn.AddDays(20);
        var delay = await (await seller.PostAsJsonAsync($"/api/v1/orders/{order.Id}/propose-delay", new ProposeDeadlineDelayRequest(future, "Agreed extra time")))
            .Content.ReadFromJsonAsync<AfterSalesCaseDto>(JsonOpts);
        (await customer1.PostAsJsonAsync($"/api/v1/after-sales/cases/{delay!.Id}/respond-delay", new RespondDeadlineDelayRequest(true, "Agreed"))).EnsureSuccessStatusCode();
        var afterDelay = await customer1.GetFromJsonAsync<CustomRequestDetailDto>($"/api/v1/custom-requests/{custom.Id}", JsonOpts);
        Assert.Equal(originallyRequested, afterDelay!.DesiredDate);
        Assert.Equal(committed.CommitmentSatisfiedAtUtc, afterDelay.CommitmentSatisfiedAtUtc);
        Assert.Equal(CustomCommitmentDeadline.EndOfVietnamDayUtc(future), afterDelay.CommittedDeadlineUtc);

    }

    [Fact]
    public async Task CustomProduction_RequiresExactDepositEvidence_AndNeverResurrectsPaidCancellation()
    {
        var customer = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var addresses = await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var custom = await (await customer.PostAsJsonAsync("/api/v1/custom-requests",
            new CreateCustomRequestDto("Cancelled custom", "Synthetic crochet order", 700_000, null))).Content.ReadFromJsonAsync<CustomRequestDetailDto>(JsonOpts);
        var rev = await (await seller.PostAsJsonAsync($"/api/v1/custom-requests/{custom!.Id}/revisions",
            new ProposeDesignRevisionRequest("Approved design fixture", null))).Content.ReadFromJsonAsync<CustomDesignRevisionDto>(JsonOpts);
        (await customer.PostAsync($"/api/v1/custom-requests/{custom.Id}/revisions/{rev!.Id}/approve", null)).EnsureSuccessStatusCode();
        var quote = await (await seller.PostAsJsonAsync($"/api/v1/custom-requests/{custom.Id}/quotes",
            new CreateCustomQuoteRequest(650_000, 30_000, 300_000, 7, 5))).Content.ReadFromJsonAsync<CustomQuoteDto>(JsonOpts);
        (await customer.PostAsync($"/api/v1/custom-requests/{custom.Id}/quotes/{quote!.Id}/accept", null)).EnsureSuccessStatusCode();
        var order = await (await customer.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(addresses![0].Id,
            AcceptedCustomRequestId: custom.Id))).Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        var deposit = order!.Obligations.First(o => o.Type == ObligationType.MadeToOrderDeposit);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            // Forged aggregate alone cannot stand in for the verified exact deposit receipt.
            var row = await db.Orders.SingleAsync(o => o.Id == order.Id);
            row.PaidAmountVnd = deposit.AmountVnd;
            await db.SaveChangesAsync();
        }
        var forged = await seller.PostAsync($"/api/v1/custom-requests/{custom.Id}/start-production", null);
        Assert.Equal(HttpStatusCode.Conflict, forged.StatusCode);
        Assert.Contains("DEPOSIT_NOT_VERIFIED", await forged.Content.ReadAsStringAsync());
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Orders.SingleAsync(o => o.Id == order.Id);
            row.PaidAmountVnd = 0;
            await db.SaveChangesAsync();
        }
        using var webhook = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay");
        webhook.Headers.Add("Authorization", "Apikey test-sepay-secret-123");
        webhook.Content = JsonContent.Create(new SePayWebhookPayload($"CANCEL-START-{Guid.NewGuid():N}", "in",
            deposit.AmountVnd, deposit.PaymentReference, "LocalSimulation", null));
        (await _guest.SendAsync(webhook)).EnsureSuccessStatusCode();
        var cancel = await (await customer.PostAsJsonAsync("/api/v1/after-sales/cases",
            new OpenAfterSalesCaseRequest(order.Id, AfterSalesType.Cancellation, "Before work begins"))).Content.ReadFromJsonAsync<AfterSalesCaseDto>(JsonOpts);
        (await seller.PatchAsJsonAsync($"/api/v1/after-sales/cases/{cancel!.Id}/resolve",
            new ResolveAfterSalesCaseRequest(AfterSalesStatus.Approved, false, false, "Approve cancellation"))).EnsureSuccessStatusCode();
        var restart = await seller.PostAsync($"/api/v1/custom-requests/{custom.Id}/start-production", null);
        Assert.Equal(HttpStatusCode.Conflict, restart.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await seller.PostAsJsonAsync($"/api/v1/custom-requests/{custom.Id}/amendments",
            new ProposeCustomAmendmentRequest("Not allowed", 50_000, 0))).StatusCode);
        var actual = await customer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        var detail = await customer.GetFromJsonAsync<CustomRequestDetailDto>($"/api/v1/custom-requests/{custom.Id}", JsonOpts);
        Assert.Equal(OrderStatus.Cancelled, actual!.Status);
        Assert.Equal(CustomRequestStatus.Cancelled, detail!.Status);
    }

    [Fact]
    public async Task CustomZeroDeposit_ConfirmedAgreementStartsClockWithoutPaymentReceipt()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var settings = await db.StoreSettings.SingleAsync();
            settings.CodEnabled = true;
            settings.CodAllowedForCustom = true;
            await db.SaveChangesAsync();
        }
        var customer = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var addresses = await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var custom = await (await customer.PostAsJsonAsync("/api/v1/custom-requests",
            new CreateCustomRequestDto("Agreed zero deposit", "Synthetic custom COD order", 700_000, null))).Content.ReadFromJsonAsync<CustomRequestDetailDto>(JsonOpts);
        var rev = await (await seller.PostAsJsonAsync($"/api/v1/custom-requests/{custom!.Id}/revisions", new ProposeDesignRevisionRequest("Approved design fixture", null)))
            .Content.ReadFromJsonAsync<CustomDesignRevisionDto>(JsonOpts);
        (await customer.PostAsync($"/api/v1/custom-requests/{custom.Id}/revisions/{rev!.Id}/approve", null)).EnsureSuccessStatusCode();
        var quote = await (await seller.PostAsJsonAsync($"/api/v1/custom-requests/{custom.Id}/quotes", new CreateCustomQuoteRequest(650_000, 30_000, 0, 7, 5)))
            .Content.ReadFromJsonAsync<CustomQuoteDto>(JsonOpts);
        (await customer.PostAsync($"/api/v1/custom-requests/{custom.Id}/quotes/{quote!.Id}/accept", null)).EnsureSuccessStatusCode();
        var placedAt = DateTimeOffset.UtcNow.AddSeconds(-1);
        var order = await (await customer.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(addresses![0].Id,
            PreferCodForRemainingBalance: true, AcceptedCustomRequestId: custom.Id))).Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        Assert.Equal(OrderStatus.Confirmed, order!.Status);
        Assert.Equal(0L, order.PaidAmountVnd);
        var committed = await customer.GetFromJsonAsync<CustomRequestDetailDto>($"/api/v1/custom-requests/{custom.Id}", JsonOpts);
        Assert.NotNull(committed!.CommitmentSatisfiedAtUtc);
        Assert.True(committed.CommitmentSatisfiedAtUtc >= placedAt);
        Assert.NotNull(committed.CommittedDeadlineUtc);
        (await seller.PostAsync($"/api/v1/custom-requests/{custom.Id}/start-production", null)).EnsureSuccessStatusCode();
        var started = await customer.GetFromJsonAsync<CustomRequestDetailDto>($"/api/v1/custom-requests/{custom.Id}", JsonOpts);
        Assert.Equal(committed.CommitmentSatisfiedAtUtc, started!.CommitmentSatisfiedAtUtc);
        Assert.Equal(committed.CommittedDeadlineUtc, started.CommittedDeadlineUtc);
        async Task<int> Detect(DateTimeOffset now)
        {
            using var scope = _factory.Services.CreateScope();
            var ops = scope.ServiceProvider.GetRequiredService<OperationalMaintenanceService>();
            return (await ops.RunCustomRemindersAndDelayDetectionAsync(now, default)).DelayCasesOpened;
        }
        var firstDeadline = committed.CommittedDeadlineUtc!.Value;
        Assert.Equal(0, await Detect(firstDeadline.AddMilliseconds(-1)));
        Assert.Equal(1, await Detect(firstDeadline));
        Assert.Equal(0, await Detect(firstDeadline.AddMinutes(1)));
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var original = await db.AfterSalesCases.SingleAsync(c => c.OrderId == order.Id && c.Type == AfterSalesType.DeadlineDelay);
            // Historical rejected case remains evidence; a repeated worker must not reopen its exact deadline.
            original.Status = AfterSalesStatus.Rejected;
            await db.SaveChangesAsync();
        }
        Assert.Equal(0, await Detect(firstDeadline.AddMinutes(2)));
        var newTarget = DateOnly.FromDateTime(firstDeadline.ToOffset(TimeSpan.FromHours(7)).DateTime).AddDays(3);
        var proposal = await (await seller.PostAsJsonAsync($"/api/v1/orders/{order.Id}/propose-delay",
            new ProposeDeadlineDelayRequest(newTarget, "Mutually agreed additional production days"))).Content.ReadFromJsonAsync<AfterSalesCaseDto>(JsonOpts);
        (await customer.PostAsJsonAsync($"/api/v1/after-sales/cases/{proposal!.Id}/respond-delay", new RespondDeadlineDelayRequest(true, "Agreed"))).EnsureSuccessStatusCode();
        var secondDeadline = CustomCommitmentDeadline.EndOfVietnamDayUtc(newTarget);
        Assert.Equal(0, await Detect(secondDeadline.AddMilliseconds(-1)));
        Assert.Equal(1, await Detect(secondDeadline));
        Assert.Equal(0, await Detect(secondDeadline.AddMinutes(1)));
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(2, await db.AuditEvents.CountAsync(a => a.EntityType == "CustomCommitmentDeadlineEpisode" &&
                a.EntityId.StartsWith(custom.Id.ToString("N") + ":") && a.Action == "DeadlineMissed"));
            Assert.Equal(3, await db.AfterSalesCases.CountAsync(c => c.OrderId == order.Id && c.Type == AfterSalesType.DeadlineDelay));
        }

    }

    [Fact]
    public async Task SplitOrder_CustomWaveCanStartAndAmendAfterStockedDispatch_ButCannotDispatchWhilePaused()
    {
        var buyer = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var addresses = await buyer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var product = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var variant = product!.Variants.First(v => v.Sku == "SUN-03");
        var custom = await (await buyer.PostAsJsonAsync("/api/v1/custom-requests",
            new CreateCustomRequestDto("Split custom", "Synthetic custom and stocked order", 700_000, null))).Content.ReadFromJsonAsync<CustomRequestDetailDto>(JsonOpts);
        var revision = await (await seller.PostAsJsonAsync($"/api/v1/custom-requests/{custom!.Id}/revisions",
            new ProposeDesignRevisionRequest("Design for split test", null))).Content.ReadFromJsonAsync<CustomDesignRevisionDto>(JsonOpts);
        (await buyer.PostAsync($"/api/v1/custom-requests/{custom.Id}/revisions/{revision!.Id}/approve", null)).EnsureSuccessStatusCode();
        var quote = await (await seller.PostAsJsonAsync($"/api/v1/custom-requests/{custom.Id}/quotes",
            new CreateCustomQuoteRequest(650_000, 30_000, 300_000, 7, 5))).Content.ReadFromJsonAsync<CustomQuoteDto>(JsonOpts);
        (await buyer.PostAsync($"/api/v1/custom-requests/{custom.Id}/quotes/{quote!.Id}/accept", null)).EnsureSuccessStatusCode();
        var order = await (await buyer.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(addresses![0].Id,
            DeliveryMode: DeliveryMode.Split, AcceptedCustomRequestId: custom.Id, BuyNowItem: new BuyNowItemInput(variant.Id, 1))))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        var payable = Assert.Single(order!.Obligations, o => o.Type == ObligationType.MadeToOrderDeposit);
        using (var webhook = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/sepay"))
        {
            webhook.Headers.Add("Authorization", "Apikey test-sepay-secret-123");
            webhook.Content = JsonContent.Create(new SePayWebhookPayload($"SPLIT-CUSTOM-{Guid.NewGuid():N}", "in",
                payable.AmountVnd, payable.PaymentReference, "LocalSimulation", null));
            (await _guest.SendAsync(webhook)).EnsureSuccessStatusCode();
        }
        var stockParcel = Assert.Single(order.Shipments, s => s.ShipmentGroupLabel.Contains("Stocked", StringComparison.OrdinalIgnoreCase));
        var customParcel = Assert.Single(order.Shipments, s => s.Id != stockParcel.Id);
        (await seller.PostAsJsonAsync($"/api/v1/shipments/{stockParcel.Id}/dispatch", new DispatchShipmentRequest(CarrierMode.Ghn))).EnsureSuccessStatusCode();
        (await seller.PostAsync($"/api/v1/custom-requests/{custom.Id}/start-production", null)).EnsureSuccessStatusCode();
        var started = await buyer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        Assert.Equal(OrderStatus.PartiallyShipped, started!.Status);
        Assert.Equal(ShipmentStatus.Dispatched, started.Shipments.Single(s => s.Id == stockParcel.Id).Status);
        var proof = (await (await seller.PostAsJsonAsync($"/api/v1/custom-requests/{custom.Id}/proofs",
            new SubmitFinishedProofRequest("Finished split item", null, new List<Guid> { await MediaFixture.UploadImageAsync(seller, MediaAccessScope.PrivateCustomRequest, custom.Id) })))
            .Content.ReadFromJsonAsync<FinishedProofDto>(JsonOpts))!;
        (await buyer.PostAsync($"/api/v1/custom-requests/{custom.Id}/proofs/{proof.Id}/approve", null)).EnsureSuccessStatusCode();
        // Finalize the custom estimate at zero additional charge so the exact amendment pause is the only dispatch blocker.
        (await seller.PostAsJsonAsync($"/api/v1/orders/{order.Id}/shipping-adjustments",
            new ProposeCustomShippingAdjustmentRequest(started.AgreedShippingFeeVnd, "No extra shipping fee"))).EnsureSuccessStatusCode();
        var proposal = await (await seller.PostAsJsonAsync($"/api/v1/custom-requests/{custom.Id}/amendments",
            new ProposeCustomAmendmentRequest("Optional design change", 0, 0))).Content.ReadFromJsonAsync<CustomAmendmentDto>(JsonOpts);
        Assert.Equal(AmendmentProposalStatus.PendingCustomerApproval, proposal!.Status);
        var blocked = await seller.PostAsJsonAsync($"/api/v1/shipments/{customParcel.Id}/dispatch", new DispatchShipmentRequest(CarrierMode.Ghn));
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Contains("CUSTOM_AMENDMENT_PENDING", await blocked.Content.ReadAsStringAsync());
        (await buyer.PostAsJsonAsync($"/api/v1/custom-requests/{custom.Id}/amendments/{proposal.Id}/respond",
            new RespondCustomAmendmentRequest(false, "Keep approved design"))).EnsureSuccessStatusCode();
        (await seller.PostAsJsonAsync($"/api/v1/shipments/{customParcel.Id}/dispatch", new DispatchShipmentRequest(CarrierMode.Ghn))).EnsureSuccessStatusCode();
        var final = await buyer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}", JsonOpts);
        Assert.Equal(OrderStatus.Shipped, final!.Status);
        Assert.Equal(ShipmentStatus.Dispatched, final.Shipments.Single(s => s.Id == stockParcel.Id).Status);
    }
}
