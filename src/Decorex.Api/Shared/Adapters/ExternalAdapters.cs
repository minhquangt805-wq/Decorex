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
}

public sealed record ShippingQuoteRequest(
    string FromProvinceCode,
    string FromWardCode,
    string ToProvinceCode,
    string ToWardCode,
    int TotalWeightGrams,
    long CodAmountVnd);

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
    Task<DispatchShipmentResult> CreateShipmentAsync(string orderNumber, ShippingQuoteRequest request, CancellationToken ct);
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
    public bool FailEmail { get; set; }
    public bool FailAi { get; set; }

    public void Reset()
    {
        FailPayment = false;
        FailShipping = false;
        FailEmail = false;
        FailAi = false;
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

    public LocalSimulationGhnAdapter(SimulationFaultInjector faults)
    {
        _faults = faults;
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

    public Task<DispatchShipmentResult> CreateShipmentAsync(string orderNumber, ShippingQuoteRequest request, CancellationToken ct)
    {
        if (_faults.FailShipping)
        {
            throw new ExternalProviderException(ProviderName, "Simulated GHN dispatch API outage.");
        }

        var quote = GetQuoteAsync(request, ct).Result;
        var tracking = $"GHN-SIM-{orderNumber}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        return Task.FromResult(new DispatchShipmentResult(
            ProviderName,
            IsSimulated: true,
            tracking,
            quote.FeeVnd));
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

        _sent.Enqueue(new SentEmailRecord(toEmail, subject, body, DateTimeOffset.UtcNow, true));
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
        var modes = new[]
        {
            providerSection["PaymentMode"],
            providerSection["ShippingMode"],
            providerSection["EmailMode"],
            providerSection["AiMode"]
        };

        if (modes.Any(m => string.Equals(m, "LocalSimulation", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("FATAL: LocalSimulation adapters are strictly blocked in Production.");
        }

        var jwtKey = config["Jwt:SigningKey"] ?? string.Empty;
        if (jwtKey.Length < 32 || jwtKey.Contains("dev-only", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("FATAL: A strong production Jwt:SigningKey (>=32 chars) is required.");
        }
    }
}
