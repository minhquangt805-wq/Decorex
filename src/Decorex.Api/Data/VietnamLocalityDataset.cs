using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Decorex.Api.Data;

/// <summary>
/// Authoritative official Vietnam two-tier administrative dataset:
/// 34 provinces/municipalities and 3,321 wards/communes/special zones (2,599 communes, 709 wards, 13 special zones)
/// sourced from Cuc Thong ke, Bo Tai chinh (QD 19/2025/QD-TTg, adjustments 2026, NQ 388/NQ-UBTVQH16 04/08/2026).
/// Official 2-digit province codes and 5-digit ward codes ONLY; NO GHN mappings are fabricated.
/// </summary>
public static class VietnamLocalityDataset
{
    public const string DatasetVersion = "2026.12-mof-qh16-v1";
    public const string ExpectedFileSha256 = "82928729b3b7a1d7acc4b4b64b80af3fc3f878e0bf2c418a2005a31a29e0afc1";
    public const int ExpectedProvinceCount = 34;
    public const int ExpectedWardCount = 3321;

    public sealed record OfficialProvinceRecord(
        [property: JsonPropertyName("code")] string Code,
        [property: JsonPropertyName("nameVi")] string NameVi,
        [property: JsonPropertyName("type")] string Type);

    public sealed record OfficialWardRecord(
        [property: JsonPropertyName("code")] string Code,
        [property: JsonPropertyName("nameVi")] string NameVi,
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("provinceCode")] string ProvinceCode);

    public sealed record OfficialDataPayload(
        [property: JsonPropertyName("provinces")] List<OfficialProvinceRecord> Provinces,
        [property: JsonPropertyName("wards")] List<OfficialWardRecord> Wards);

    public sealed record OfficialDatasetRoot(
        [property: JsonPropertyName("source")] string Source,
        [property: JsonPropertyName("primarySource")] string PrimarySource,
        [property: JsonPropertyName("sourceStatement")] string SourceStatement,
        [property: JsonPropertyName("retrievedAt")] string RetrievedAt,
        [property: JsonPropertyName("recordsSha256")] string RecordsSha256,
        [property: JsonPropertyName("data")] OfficialDataPayload Data);

    private static readonly Lazy<(OfficialDatasetRoot Root, string FileSha256)> CachedDataset = new(LoadAndValidate);

    public static OfficialDatasetRoot LoadOfficial() => CachedDataset.Value.Root;
    public static string FileChecksumSha256 => CachedDataset.Value.FileSha256;

    private static (OfficialDatasetRoot Root, string FileSha256) LoadAndValidate()
    {
        var baseDir = AppContext.BaseDirectory;
        var path = Path.Combine(baseDir, "Data", "ReferenceData", "VN-Locality-Official-2026-12-28.json");
        if (!File.Exists(path))
        {
            // Fallback for design-time / working-dir invocation
            var alt = Path.Combine(Directory.GetCurrentDirectory(), "Data", "ReferenceData", "VN-Locality-Official-2026-12-28.json");
            if (File.Exists(alt)) path = alt;
            else throw new FileNotFoundException($"Authoritative Vietnam locality file missing at '{path}'.");
        }

        var rawBytes = File.ReadAllBytes(path);
        var fileSha = Convert.ToHexString(SHA256.HashData(rawBytes)).ToLowerInvariant();
        if (!string.Equals(fileSha, ExpectedFileSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Official Vietnam locality file checksum mismatch. Expected {ExpectedFileSha256}, got {fileSha}.");
        }

        var root = JsonSerializer.Deserialize<OfficialDatasetRoot>(rawBytes)
            ?? throw new InvalidOperationException("Failed to deserialize official Vietnam locality dataset.");

        if (root.Data.Provinces.Count != ExpectedProvinceCount)
            throw new InvalidOperationException($"Expected {ExpectedProvinceCount} official provinces, got {root.Data.Provinces.Count}.");
        if (root.Data.Wards.Count != ExpectedWardCount)
            throw new InvalidOperationException($"Expected {ExpectedWardCount} official wards, got {root.Data.Wards.Count}.");

        var provinceCodes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in root.Data.Provinces)
        {
            if (string.IsNullOrWhiteSpace(p.Code) || p.Code.Length != 2 || !p.Code.All(char.IsDigit))
                throw new InvalidOperationException($"Invalid official 2-digit province code '{p.Code}'.");
            if (!provinceCodes.Add(p.Code))
                throw new InvalidOperationException($"Duplicate official province code '{p.Code}'.");
        }

        var wardCodes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var w in root.Data.Wards)
        {
            if (string.IsNullOrWhiteSpace(w.Code) || w.Code.Length != 5 || !w.Code.All(char.IsDigit))
                throw new InvalidOperationException($"Invalid official 5-digit ward code '{w.Code}'.");
            if (!wardCodes.Add(w.Code))
                throw new InvalidOperationException($"Duplicate official ward code '{w.Code}'.");
            if (!provinceCodes.Contains(w.ProvinceCode))
                throw new InvalidOperationException($"Ward '{w.Code}' references unknown province '{w.ProvinceCode}'.");
        }

        return (root, fileSha);
    }
}
