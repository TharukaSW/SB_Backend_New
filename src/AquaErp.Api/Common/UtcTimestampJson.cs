using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace AquaErp.Api.Common;

/// <summary>
/// Marks the audit timestamps as UTC on the wire.
///
/// Every <c>...On</c> stamp (CreatedOn, SubmittedOn, ApprovedOn, PostedOn, ClosedOn,
/// CalculatedOn, LastLoginOn) is written from <c>clock.UtcNow</c>, but SQL Server hands it back
/// with an unspecified kind, so it was serialised without a zone ("2026-11-17T16:02:20"). A
/// browser reads that as its own local time, which put every audit time hours out east of UTC:
/// a document submitted a minute ago showed as waiting for five and a half hours.
///
/// Not every DateTime is UTC. Stock movement dates and attendance clock times are factory local
/// (<c>clock.Now</c>) and are meant to be shown as they are, so this applies only to the audit
/// stamps, matched by name, and leaves everything else untouched.
/// </summary>
public static class UtcTimestampJson
{
    /// <summary>Factory-local values whose names happen to end in "On".</summary>
    private static readonly HashSet<string> LocalTimeProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "LastMovementOn",
    };

    public static void Apply(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Kind != JsonTypeInfoKind.Object) return;

        foreach (var property in typeInfo.Properties)
        {
            var name = property.AttributeProvider is System.Reflection.MemberInfo member ? member.Name : property.Name;

            if (!name.EndsWith("On", StringComparison.Ordinal) || LocalTimeProperties.Contains(name)) continue;

            if (property.PropertyType == typeof(DateTime))
                property.CustomConverter = new UtcDateTimeConverter();
            else if (property.PropertyType == typeof(DateTime?))
                property.CustomConverter = new NullableUtcDateTimeConverter();
        }
    }

    private sealed class UtcDateTimeConverter : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => AsUtc(reader.GetDateTime());

        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
            => writer.WriteStringValue(AsUtc(value));
    }

    private sealed class NullableUtcDateTimeConverter : JsonConverter<DateTime?>
    {
        public override DateTime? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => reader.TokenType == JsonTokenType.Null ? null : AsUtc(reader.GetDateTime());

        public override void Write(Utf8JsonWriter writer, DateTime? value, JsonSerializerOptions options)
        {
            if (value is null) writer.WriteNullValue();
            else writer.WriteStringValue(AsUtc(value.Value));
        }
    }

    private static DateTime AsUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };
}
