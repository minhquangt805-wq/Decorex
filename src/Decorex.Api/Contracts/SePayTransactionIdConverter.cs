using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Decorex.Api.Contracts;

// Provider sends integer IDs on the wire; legacy local test clients used strings.
public sealed class SePayTransactionIdConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out var id) && id > 0)
            return id.ToString(CultureInfo.InvariantCulture);
        if (reader.TokenType == JsonTokenType.String)
        {
            var text = reader.GetString()?.Trim();
            if (string.IsNullOrWhiteSpace(text) || text.Length > 120) throw new JsonException("Invalid transaction ID.");
            return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0
                ? id.ToString(CultureInfo.InvariantCulture) : text;
        }
        throw new JsonException("SePay transaction ID must be a positive integer or nonblank string.");
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
}
