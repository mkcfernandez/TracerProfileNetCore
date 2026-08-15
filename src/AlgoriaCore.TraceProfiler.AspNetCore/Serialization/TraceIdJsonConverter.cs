using System.Text.Json;
using System.Text.Json.Serialization;
using AlgoriaCore.TraceProfiler.Abstractions;

namespace AlgoriaCore.TraceProfiler.AspNetCore;

public sealed class TraceIdJsonConverter : JsonConverter<TraceId>
{
    public override TraceId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var value = reader.GetString();
        if (!TraceId.TryParse(value, out var traceId))
        {
            throw new JsonException("TraceId inválido.");
        }

        return traceId;
    }

    public override void Write(Utf8JsonWriter writer, TraceId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}

public sealed class SpanIdJsonConverter : JsonConverter<SpanId>
{
    public override SpanId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var value = reader.GetString();
        if (!SpanId.TryParse(value, out var spanId))
        {
            throw new JsonException("SpanId inválido.");
        }

        return spanId;
    }

    public override void Write(Utf8JsonWriter writer, SpanId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}

public sealed class NullableSpanIdJsonConverter : JsonConverter<SpanId?>
{
    public override SpanId? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        var value = reader.GetString();
        return SpanId.TryParse(value, out var spanId) ? spanId : null;
    }

    public override void Write(Utf8JsonWriter writer, SpanId? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStringValue(value.Value.Value);
    }
}
