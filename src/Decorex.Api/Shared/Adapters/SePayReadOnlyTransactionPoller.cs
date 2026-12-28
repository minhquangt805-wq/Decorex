using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Decorex.Api.Contracts;
using Microsoft.Extensions.Options;

namespace Decorex.Api.Shared.Adapters;

public sealed class SePayPollingOptions
{
    public const string SectionName = "SePayPolling";
    public bool Enabled { get; set; }
    // Operator verifies the OAuth access token's transaction:read scope and the receiving account.
    public bool LiveReadScopeVerified { get; set; }
    public string? AccessToken { get; set; }
    public long BankAccountId { get; set; }
    public DateOnly? StartDateVietnam { get; set; }
    public bool IsReady => Enabled && LiveReadScopeVerified && BankAccountId > 0 && StartDateVietnam.HasValue &&
        !string.IsNullOrWhiteSpace(AccessToken) && AccessToken.Length <= 8192 &&
        AccessToken.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');
}

public interface ISePayTransactionPoller
{
    bool Enabled { get; }
    string CursorKey { get; }
    DateOnly StartDateVietnam { get; }
    Task<IReadOnlyList<SePayWebhookPayload>> ReadDayAsync(DateOnly dayVietnam, CancellationToken ct);
}

/// <summary>
/// Official SePay OAuth2 transaction:read endpoint. Unlike API v2's UUIDs, its numeric transaction IDs
/// match existing numeric webhook IDs, preserving one deduplication identity across delivery channels.
/// https://developer.sepay.vn/en/sepay-oauth2/giao-dich
/// A manually authorized Live read-only access token is required; do not use a v2 Sandbox API token here.
/// No mutations, OAuth credential refresh, redirects, arbitrary endpoint configuration or automatic retries.
/// </summary>
public sealed class SePayReadOnlyTransactionPoller(HttpClient http, IOptions<SePayPollingOptions> options,
    IOptions<LiveProviderSettings> live, TimeProvider? clock = null) : ISePayTransactionPoller
{
    public const string Endpoint = "https://my.sepay.vn/api/v1/transactions";
    private const int PageSize = 100;
    private const int MaxPages = 5;
    private const int MaxResponseBytes = 1024 * 1024;
    private readonly SePayPollingOptions _config = options.Value;
    private readonly string _account = live.Value.SePayBankAccountNumber.Trim();
    private DateTimeOffset UtcNow => (clock ?? TimeProvider.System).GetUtcNow().ToUniversalTime();
    public bool Enabled => _config.Enabled;
    public DateOnly StartDateVietnam => _config.StartDateVietnam ?? throw Unavailable("Polling start date has not been configured.");
    public string CursorKey => "sepay-oauth-poll:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{_config.BankAccountId}:{_account}")));

    public async Task<IReadOnlyList<SePayWebhookPayload>> ReadDayAsync(DateOnly dayVietnam, CancellationToken ct)
    {
        if (!_config.IsReady || string.IsNullOrWhiteSpace(_account) || _account.Length > 40 || !_account.All(char.IsAsciiDigit))
            throw Unavailable("SePay polling is disabled or the scoped Live access and receiving account are not verified.");
        var date = dayVietnam.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var todayVietnam = DateOnly.FromDateTime(UtcNow.UtcDateTime.AddHours(7));
        if (dayVietnam < StartDateVietnam || dayVietnam > todayVietnam)
            throw Unavailable("SePay polling date is out of the verified reconciliation window.");
        var incoming = new List<SePayWebhookPayload>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int? total = null, lastPage = null;
        for (int page = 1; page <= MaxPages; page++)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            using var req = new HttpRequestMessage(HttpMethod.Get, Endpoint +
                $"?bank_account_id={_config.BankAccountId.ToString(CultureInfo.InvariantCulture)}&account_number={Uri.EscapeDataString(_account)}&from_date={date}&to_date={date}&page={page}&limit={PageSize}");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _config.AccessToken);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            try
            {
                using var response = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                if (!response.IsSuccessStatusCode) throw Unavailable("SePay query was refused or unavailable.");
                if (response.Content.Headers.ContentLength > MaxResponseBytes) throw Unavailable("SePay query response exceeds the allowed size.");
                await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
                using var bytes = new MemoryStream();
                var buffer = new byte[8192];
                int read;
                while ((read = await stream.ReadAsync(buffer.AsMemory(), timeout.Token)) != 0)
                {
                    if (bytes.Length + read > MaxResponseBytes) throw Unavailable("SePay query response exceeds the allowed size.");
                    bytes.Write(buffer, 0, read);
                }
                using var json = JsonDocument.Parse(bytes.ToArray());
                var root = json.RootElement;
                if (root.GetProperty("status").GetString() != "success" || root.GetProperty("data").ValueKind != JsonValueKind.Array ||
                    !root.TryGetProperty("meta", out var meta) || !meta.TryGetProperty("pagination", out var pagination))
                    throw Unavailable("SePay query did not establish permission and complete pagination.");
                var data = root.GetProperty("data");
                // A 200 with [] and no meta can mean no account access; never treat that as a reconciled empty day.
                var providerTotal = pagination.GetProperty("total").GetInt32();
                var providerLastPage = pagination.GetProperty("last_page").GetInt32();
                var providerCurrent = pagination.GetProperty("current_page").GetInt32();
                var perPage = pagination.GetProperty("per_page").GetInt32();
                if (providerTotal < 0 || providerLastPage < 0 || providerLastPage > MaxPages || perPage != PageSize ||
                    providerCurrent != page || data.GetArrayLength() > PageSize ||
                    providerLastPage != (providerTotal + PageSize - 1) / PageSize)
                    throw Unavailable("SePay pagination exceeds the bounded day scan or is inconsistent; reconcile before advancing.");
                if (total.HasValue && (total.Value != providerTotal || lastPage != providerLastPage))
                    throw Unavailable("SePay results changed during paging; retry the date window without advancing.");
                total = providerTotal;
                lastPage = providerLastPage;
                if (data.GetArrayLength() != Math.Min(PageSize, Math.Max(0, providerTotal - (page - 1) * PageSize)))
                    throw Unavailable("SePay query returned incomplete page data.");
                foreach (var transaction in data.EnumerateArray())
                {
                    if (!transaction.GetProperty("id").TryGetInt64(out long id) || id <= 0 || !seen.Add(id.ToString(CultureInfo.InvariantCulture)))
                        throw Unavailable("SePay returned duplicate or invalid canonical transaction IDs.");
                    if (transaction.GetProperty("bank_account_id").GetInt64() != _config.BankAccountId || transaction.GetProperty("account_number").GetString() != _account)
                        throw Unavailable("SePay query returned a different receiving account.");
                    var localDate = transaction.GetProperty("transaction_date").GetString();
                    if (!DateTime.TryParseExact(localDate, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var localTime) ||
                        DateOnly.FromDateTime(localTime) != dayVietnam || new DateTimeOffset(localTime, TimeSpan.FromHours(7)).ToUniversalTime() > UtcNow.AddMinutes(2))
                        throw Unavailable("SePay returned an invalid or out-of-window transaction timestamp.");
                    var amountIn = transaction.GetProperty("amount_in").GetDecimal();
                    var amountOut = transaction.GetProperty("amount_out").GetDecimal();
                    if (amountIn < 0 || amountOut < 0 || amountIn != decimal.Truncate(amountIn) || amountOut != decimal.Truncate(amountOut) ||
                        (amountIn > 0) == (amountOut > 0)) throw Unavailable("SePay returned an invalid transaction direction or amount.");
                    if (amountOut > 0) continue;
                    if (amountIn > 500_000_000) throw Unavailable("SePay incoming amount exceeds the local verification ceiling; review manually.");
                    var content = transaction.GetProperty("transaction_content").GetString() ?? "";
                    var code = OptionalString(transaction, "code");
                    var reference = OptionalString(transaction, "reference_number");
                    var bank = OptionalString(transaction, "bank_brand_name");
                    if (content.Length > 2000 || code?.Length > 120 || reference?.Length > 200 || bank?.Length > 120)
                        throw Unavailable("SePay response contains unsupported transaction fields.");
                    incoming.Add(new SePayWebhookPayload(id.ToString(CultureInfo.InvariantCulture), "in", (long)amountIn, content, bank, _account,
                        localDate, code, reference));
                }
                if (providerCurrent >= providerLastPage)
                {
                    if (seen.Count != providerTotal) throw Unavailable("SePay query did not return the complete transaction day.");
                    return incoming.OrderBy(p => p.TransactionDate, StringComparer.Ordinal).ThenBy(p => long.Parse(p.Id, CultureInfo.InvariantCulture)).ToList();
                }
            }
            catch (ExternalProviderException) { throw; }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception) { throw Unavailable("SePay query response could not be verified."); }
            // Stay below conservative request rate and avoid retry loops.
            await Task.Delay(TimeSpan.FromMilliseconds(600), ct);
        }
        throw Unavailable("SePay day exceeds the maximum safe paging allowance; reconcile before advancing.");
    }

    private static string? OptionalString(JsonElement element, string field) =>
        element.TryGetProperty(field, out var value) && value.ValueKind != JsonValueKind.Null ? value.GetString() : null;
    private static ExternalProviderException Unavailable(string message) => new("SePay", message);
}
