using System.Collections.Concurrent;

namespace Decorex.Api.Shared.Adapters;

public sealed class ProviderOptions
{
    public const string SectionName = "Providers";
    public string PaymentMode { get; set; } = "LocalSimulation";
    public string ShippingMode { get; set; } = "LocalSimulation";
    public string EmailMode { get; set; } = "LocalSimulation";
    public string AiMode { get; set; } = "LocalSimulation";
    public string SePayWebhookSecret { get; set; } = "dev-sepay-webhook-secret-change-in-prod";
}

public sealed record PaymentQrResult(
    string ProviderName,
    bool IsSimulated,
    string PaymentReference,
    long AmountVnd,
    string QrCodePayload,
    string Instructions);

public interface IPaymentProvider
{
    string ProviderName { get; }
    bool IsSimulated { get; }
    Task<PaymentQrResult> CreateQrIntentAsync(string paymentReference, long amountVnd, CancellationToken ct);
    bool VerifyWebhookSecret(string? suppliedAuthorizationHeader);
    bool VerifyRecipientAccount(string? suppliedAccountNumber) => IsSimulated;

    /// <summary>
    /// Normalizes a provider-reported effective transfer timestamp into UTC.
    /// Supports ISO-8601 with explicit offset OR SePay's official "yyyy-MM-dd HH:mm:ss" (VN +07:00).
    /// Returns null if missing or ambiguous (callers must fail closed on O-S03).
    /// </summary>
    DateTimeOffset? NormalizeEffectiveTransferTimeUtc(string? rawTransactionDate)
    {
        if (string.IsNullOrWhiteSpace(rawTransactionDate)) return null;
        var trimmed = rawTransactionDate.Trim();

        // 1. Official SePay format: "yyyy-MM-dd HH:mm:ss" in Vietnam (+07:00)
        if (DateTime.TryParseExact(trimmed, "yyyy-MM-dd HH:mm:ss",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var vnLocal))
        {
            return new DateTimeOffset(vnLocal, TimeSpan.FromHours(7)).ToUniversalTime();
        }

        // 2. ISO-8601 with explicit offset or Z
        if ((trimmed.Contains('Z', StringComparison.OrdinalIgnoreCase) || trimmed.Contains('+') || trimmed.LastIndexOf('-') > 7) &&
            DateTimeOffset.TryParse(trimmed, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind, out var dto))
        {
            return dto.ToUniversalTime();
        }

        return null;
    }
}

public sealed record ShippingQuoteRequest(
    string FromProvinceCode,
    string FromWardCode,
    string ToProvinceCode,
    string ToWardCode,
    int TotalWeightGrams,
    long CodAmountVnd,
    ShippingParcelDetails? Parcel = null);

/// <summary>Shipment-specific approved destination and packed goods. No carrier recipient fields are fabricated.</summary>
public sealed record ShippingParcelDetails(
    string RecipientName, string RecipientPhone, string StreetLine,
    int LengthCm, int WidthCm, int HeightCm, IReadOnlyList<ShippingParcelItem> Items);
public sealed record ShippingParcelItem(
    string Name, string Sku, int Quantity, long UnitPriceVnd,
    int WeightGrams, int LengthCm, int WidthCm, int HeightCm);

public sealed record ShippingQuoteResult(
    string ProviderName,
    bool IsSimulated,
    long FeeVnd,
    int EstimatedDays,
    DateTimeOffset ExpiresAtUtc);

public sealed record DispatchShipmentResult(
    string ProviderName,
    bool IsSimulated,
    string TrackingCode,
    long ActualCarrierFeeVnd);

public interface IShippingProvider
{
    string ProviderName { get; }
    bool IsSimulated { get; }
    Task<ShippingQuoteResult> GetQuoteAsync(ShippingQuoteRequest request, CancellationToken ct);
    Task<DispatchShipmentResult> CreateShipmentAsync(string parcelReference, ShippingQuoteRequest request, CancellationToken ct);
    Task<DispatchShipmentResult?> LookupShipmentByReferenceAsync(string parcelReference, CancellationToken ct);
    // Read-only carrier status observation; no provider financial evidence is inferred from status.
    Task<ObservedCarrierStatus?> ObserveShipmentStatusAsync(string trackingCode, string parcelReference, CancellationToken ct)
        => Task.FromResult<ObservedCarrierStatus?>(null);
}

/// <summary>Intentional carrier hold; never reports a quote, dispatch, or lookup result.</summary>
public sealed class DisabledShippingAdapter : IShippingProvider
{
    public string ProviderName => "Disabled";
    public bool IsSimulated => false;
    public static Shared.PrerequisiteMissingException Missing() => new(
        "Shipping is not configured. Purchasing and dispatch remain paused.",
        new[] { "VerifiedShippingProvider" }, "/seller/settings");
    public Task<ShippingQuoteResult> GetQuoteAsync(ShippingQuoteRequest request, CancellationToken ct) =>
        Task.FromException<ShippingQuoteResult>(Missing());
    public Task<DispatchShipmentResult> CreateShipmentAsync(string parcelReference, ShippingQuoteRequest request, CancellationToken ct) =>
        Task.FromException<DispatchShipmentResult>(Missing());
    public Task<DispatchShipmentResult?> LookupShipmentByReferenceAsync(string parcelReference, CancellationToken ct) =>
        Task.FromException<DispatchShipmentResult?>(Missing());
}

public sealed record SentEmailRecord(string To, string Subject, string Body, DateTimeOffset SentAtUtc, bool IsSimulated);

public interface IEmailSender
{
    bool IsSimulated { get; }
    Task SendAsync(string toEmail, string subject, string body, CancellationToken ct);
    IReadOnlyList<SentEmailRecord> GetSentEmailsForDevelopment();
}

public sealed record AiSupportAnswer(
    string ProviderName,
    bool IsSimulated,
    bool IsReadOnly,
    string Answer,
    IReadOnlyList<string> CitedSources);

public interface IAiProvider
{
    string ProviderName { get; }
    bool IsSimulated { get; }
    Task<AiSupportAnswer> AnswerCustomerQuestionAsync(string question, string language, IReadOnlyList<string> catalogContext, CancellationToken ct);
}

/// <summary>
/// Allows automated tests to deterministically simulate external provider outages (503)
/// without real credentials or flaky network calls. Blocked in Production.
/// </summary>
public sealed class SimulationFaultInjector
{
    public bool FailPayment { get; set; }
    public bool FailShipping { get; set; }
    public bool FailShippingAfterExternalAccept { get; set; }
    public bool FailEmail { get; set; }
    public bool FailEmailAfterExternalAccept { get; set; }
    public bool FailAi { get; set; }

    public void Reset()
    {
        FailPayment = false;
        FailShipping = false;
        FailShippingAfterExternalAccept = false;
        FailEmail = false;
        FailEmailAfterExternalAccept = false;
        FailAi = false;
    }
}

/// <summary>
/// Independent external provider simulator store (persisted outside PostgreSQL transactions & DB backups)
/// so dispatch failpoint, unknown-effect reconciliation, and cross-DB restore drills verify real external state.
/// </summary>
public sealed record ObservedCarrierStatus(string Id, string TrackingCode, Decorex.Api.Domain.Enums.ShipmentStatus Status, DateTimeOffset OccurredAtUtc, string? ParcelReference = null, string? ProviderName = null);

public sealed class ExternalSimulatorStore
{
    private int _createShipmentCallCount;
    private int _lookupShipmentCallCount;

    public ConcurrentDictionary<string, DispatchShipmentResult> ShipmentsByParcelRef { get; } = new(StringComparer.Ordinal);
    public ConcurrentDictionary<string, ObservedCarrierStatus> VerifiedCarrierEvents { get; } = new(StringComparer.Ordinal);
    public ConcurrentDictionary<string, Decorex.Api.Contracts.SePayWebhookPayload> VerifiedPaymentEvents { get; } = new(StringComparer.Ordinal);
    public ConcurrentDictionary<string, long> VerifiedBankReceiptsByTxId { get; } = new(StringComparer.Ordinal);

    public int CreateShipmentCallCount => Volatile.Read(ref _createShipmentCallCount);
    public int LookupShipmentCallCount => Volatile.Read(ref _lookupShipmentCallCount);

    public void IncrementCreateShipmentCall() => Interlocked.Increment(ref _createShipmentCallCount);
    public void IncrementLookupShipmentCall() => Interlocked.Increment(ref _lookupShipmentCallCount);

    public void Reset()
    {
        ShipmentsByParcelRef.Clear();
        VerifiedBankReceiptsByTxId.Clear();
        VerifiedPaymentEvents.Clear();
        VerifiedCarrierEvents.Clear();
        Interlocked.Exchange(ref _createShipmentCallCount, 0);
        Interlocked.Exchange(ref _lookupShipmentCallCount, 0);
    }
}

public sealed class LocalSimulationPaymentAdapter : IPaymentProvider
{
    private readonly ProviderOptions _options;
    private readonly SimulationFaultInjector _faults;

    public LocalSimulationPaymentAdapter(
        Microsoft.Extensions.Options.IOptions<ProviderOptions> options,
        SimulationFaultInjector faults)
    {
        _options = options.Value;
        _faults = faults;
    }

    public string ProviderName => "SePay-LocalSimulation";
    public bool IsSimulated => true;

    public Task<PaymentQrResult> CreateQrIntentAsync(string paymentReference, long amountVnd, CancellationToken ct)
    {
        if (_faults.FailPayment)
        {
            throw new ExternalProviderException(ProviderName, "Simulated payment gateway outage.");
        }

        var payload = $"SIMULATED_VIETQR|BANK=SIMBANK|ACC=0000000000|AMT={amountVnd}|REF={paymentReference}";
        return Task.FromResult(new PaymentQrResult(
            ProviderName,
            IsSimulated: true,
            paymentReference,
            amountVnd,
            payload,
            "DEVELOPMENT SIMULATION ONLY: Trigger POST /api/v1/webhooks/sepay with Apikey header to simulate settlement."));
    }

    public bool VerifyWebhookSecret(string? suppliedAuthorizationHeader)
    {
        if (string.IsNullOrWhiteSpace(suppliedAuthorizationHeader))
        {
            return false;
        }
        var expected = $"Apikey {_options.SePayWebhookSecret}";
        return string.Equals(suppliedAuthorizationHeader.Trim(), expected, StringComparison.Ordinal);
    }
}

public sealed class LocalSimulationGhnAdapter : IShippingProvider
{
    private readonly SimulationFaultInjector _faults;
    private readonly ExternalSimulatorStore _store;

    public LocalSimulationGhnAdapter(SimulationFaultInjector faults, ExternalSimulatorStore store)
    {
        _faults = faults;
        _store = store;
    }

    public string ProviderName => "GHN-LocalSimulation";
    public bool IsSimulated => true;

    public Task<ShippingQuoteResult> GetQuoteAsync(ShippingQuoteRequest request, CancellationToken ct)
    {
        if (_faults.FailShipping)
        {
            throw new ExternalProviderException(ProviderName, "Simulated GHN rate API outage.");
        }

        // Deterministic integer VND rate: base 22,000 VND + inter-province 10,000 VND + 5,000 per extra 500g
        var sameProvince = string.Equals(request.FromProvinceCode, request.ToProvinceCode, StringComparison.OrdinalIgnoreCase);
        var baseFee = sameProvince ? 22_000L : 32_000L;
        var extraUnits = Math.Max(0, (request.TotalWeightGrams - 500 + 499) / 500);
        var fee = baseFee + extraUnits * 5_000L;
        var days = sameProvince ? 2 : 4;

        return Task.FromResult(new ShippingQuoteResult(
            ProviderName,
            IsSimulated: true,
            fee,
            days,
            DateTimeOffset.UtcNow.AddMinutes(30)));
    }

    public Task<DispatchShipmentResult> CreateShipmentAsync(string parcelReference, ShippingQuoteRequest request, CancellationToken ct)
    {
        if (_faults.FailShipping)
        {
            throw new ExternalProviderException(ProviderName, "Simulated GHN dispatch API outage.");
        }

        _store.IncrementCreateShipmentCall();
        var quote = GetQuoteAsync(request, ct).Result;
        var result = _store.ShipmentsByParcelRef.GetOrAdd(parcelReference, key =>
        {
            var tracking = $"GHN-SIM-{key}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
            return new DispatchShipmentResult(ProviderName, IsSimulated: true, tracking, quote.FeeVnd);
        });

        // Failpoint: external carrier ACCEPTED shipment, but response timed out before caller received ack!
        if (_faults.FailShippingAfterExternalAccept)
        {
            throw new ExternalProviderException(ProviderName, "Simulated network timeout after GHN accepted parcel creation (unknown external effect).");
        }

        return Task.FromResult(result);
    }

    public Task<DispatchShipmentResult?> LookupShipmentByReferenceAsync(string parcelReference, CancellationToken ct)
    {
        if (_faults.FailShipping)
        {
            throw new ExternalProviderException(ProviderName, "Simulated GHN lookup API outage.");
        }

        _store.IncrementLookupShipmentCall();
        _store.ShipmentsByParcelRef.TryGetValue(parcelReference, out var found);
        return Task.FromResult(found);
    }
}

public sealed class LocalSimulationEmailAdapter : IEmailSender
{
    private readonly ConcurrentQueue<SentEmailRecord> _sent = new();
    private readonly SimulationFaultInjector _faults;

    public LocalSimulationEmailAdapter(SimulationFaultInjector faults)
    {
        _faults = faults;
    }

    public bool IsSimulated => true;

    public Task SendAsync(string toEmail, string subject, string body, CancellationToken ct)
    {
        if (_faults.FailEmail)
        {
            throw new ExternalProviderException("Email-LocalSimulation", "Simulated SMTP delivery failure.");
        }
        _sent.Enqueue(new SentEmailRecord(toEmail, subject, body, DateTimeOffset.UtcNow, IsSimulated: true));
        if (_faults.FailEmailAfterExternalAccept)
        {
            throw new ExternalProviderException("Email-LocalSimulation", "Simulated SMTP timeout after sink accept (ambiguous external delivery).");
        }
        return Task.CompletedTask;
    }

    public IReadOnlyList<SentEmailRecord> GetSentEmailsForDevelopment() => _sent.ToArray();
}

public sealed class LocalSimulationReadOnlyAiAdapter : IAiProvider
{
    private readonly SimulationFaultInjector _faults;

    public LocalSimulationReadOnlyAiAdapter(SimulationFaultInjector faults)
    {
        _faults = faults;
    }

    public string ProviderName => "FreeAI-LocalSimulation";
    public bool IsSimulated => true;

    public Task<AiSupportAnswer> AnswerCustomerQuestionAsync(
        string question,
        string language,
        IReadOnlyList<string> catalogContext,
        CancellationToken ct)
    {
        if (_faults.FailAi)
        {
            throw new ExternalProviderException(ProviderName, "Simulated free-tier AI quota exhausted.");
        }

        var isEn = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase);
        var summary = catalogContext.Count > 0
            ? string.Join("; ", catalogContext.Take(3))
            : (isEn ? "Handmade wool & crochet items available in-stock, made-to-order, or custom." : "Sản phẩm len móc thủ công có sẵn, đặt làm theo đơn, hoặc thiết kế riêng.");

        var answer = isEn
            ? $"[Simulated Read-Only Assistant] Based on our published catalog ({summary}), please check item availability badges or open a Custom Design Request for tailored sizing/colors."
            : $"[Trợ lý AI mô phỏng - Chỉ đọc] Dựa trên danh mục công khai ({summary}), bạn có thể xem trạng thái còn hàng/đặt làm hoặc tạo Yêu cầu thiết kế riêng để được báo giá chi tiết.";

        return Task.FromResult(new AiSupportAnswer(
            ProviderName,
            IsSimulated: true,
            IsReadOnly: true,
            answer,
            new[] { "PublishedCatalog", "PublicPolicies" }));
    }
}

public static class ProductionSafetyGuard
{
    public static void EnforceOrThrow(IHostEnvironment env, IConfiguration config)
    {
        if (!env.IsProduction())
        {
            return;
        }

        if (config.GetValue<bool>("DevSeed:Enabled"))
        {
            throw new InvalidOperationException("FATAL: DevSeed:Enabled cannot be true in Production.");
        }

        var providerSection = config.GetSection(ProviderOptions.SectionName);
        bool ModeIs(string key, string value) => string.Equals(providerSection[key], value, StringComparison.OrdinalIgnoreCase);
        if (!ModeIs("PaymentMode", "SePay") || !(ModeIs("ShippingMode", "Ghn") || ModeIs("ShippingMode", "Disabled")) || !ModeIs("EmailMode", "Smtp") ||
            !(ModeIs("AiMode", "Disabled") || ModeIs("AiMode", CloudflareWorkersAiFreeAdapter.Mode)))
            throw new InvalidOperationException("FATAL: Production requires exact supported provider modes; simulation, unknown modes and unverified generic AI are forbidden.");

        var jwtKey = config["Jwt:SigningKey"] ?? string.Empty;
        if (jwtKey.Length < 32 || jwtKey.Contains("dev-only", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("FATAL: A strong production Jwt:SigningKey (>=32 chars) is required.");
        }

        // Wave 3D: Explicit cross-instance SignalR revocation guard (ActiveHubConnectionRegistry is process-local!)
        var signalRTopology = config["SignalR:DeploymentTopology"] ?? string.Empty;
        if (!string.Equals(signalRTopology, "SingleInstance", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "FATAL: Multi-instance Production requires a distributed SignalR backplane + cross-instance revocation pub/sub. " +
                "Set SignalR:DeploymentTopology=SingleInstance ONLY when deploying a single API instance.");
        }
        // Configuration presence does not certify live operation; it does prevent a typo/placeholder from enabling simulation or leaking credentials.
        var live = config.GetSection("LiveProviders");
        var webhookSecret = providerSection["SePayWebhookSecret"] ?? "";
        if (webhookSecret.Length < 24 || webhookSecret.Contains("dev-", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(live["SePayBankAccountNumber"]) || string.IsNullOrWhiteSpace(live["SePayBankCode"]))
            throw new InvalidOperationException("FATAL: Production SePay recipient and non-development webhook secret are required.");
        var qrBase = live["SePayQrBaseUrl"] ?? "https://qr.sepay.vn/img";
        if (!Uri.TryCreate(qrBase.TrimEnd('/'), UriKind.Absolute, out var qrUri) || qrUri.Scheme != Uri.UriSchemeHttps ||
            (qrUri.Host != "qr.sepay.vn" && qrUri.Host != "vietqr.app") || qrUri.AbsolutePath != "/img" ||
            !string.IsNullOrEmpty(qrUri.Query) || !string.IsNullOrEmpty(qrUri.Fragment) || !string.IsNullOrEmpty(qrUri.UserInfo) || !qrUri.IsDefaultPort)
            throw new InvalidOperationException("FATAL: Production VietQR must use an explicitly supported official SePay QR endpoint.");
        if (ModeIs("ShippingMode", "Ghn") && (string.IsNullOrWhiteSpace(live["GhnApiToken"]) || string.IsNullOrWhiteSpace(live["GhnShopId"]) ||
            !string.Equals(live["GhnBaseUrl"]?.TrimEnd('/'), "https://online-gateway.ghn.vn", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("FATAL: Production GHN requires explicit live endpoint, token and shop mapping.");
        if (new[] { "SmtpHost", "SmtpUsername", "SmtpPassword", "SmtpFromAddress" }.Any(k => string.IsNullOrWhiteSpace(live[k])) ||
            live["SmtpFromAddress"]!.EndsWith(".local", StringComparison.OrdinalIgnoreCase) || live.GetValue<int>("SmtpPort", 587) == 465)
            throw new InvalidOperationException("FATAL: Production SMTP requires explicit authenticated STARTTLS and a real sender address.");
        if (!live.GetValue<bool>("SmtpIntegrationVerified"))
            throw new InvalidOperationException("FATAL: Production SMTP sender must be smoke-verified before enabling account email flows.");
        if (ModeIs("AiMode", CloudflareWorkersAiFreeAdapter.Mode) &&
            config.GetSection(CloudflareWorkersAiOptions.SectionName).Get<CloudflareWorkersAiOptions>()?.IsReady != true)
            throw new InvalidOperationException("FATAL: Production Cloudflare AI must use explicit verified Workers Free configuration or be disabled.");

    }
}
