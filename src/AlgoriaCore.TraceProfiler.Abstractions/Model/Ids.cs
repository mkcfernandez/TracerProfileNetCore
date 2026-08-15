using System.Diagnostics;

namespace AlgoriaCore.TraceProfiler.Abstractions;

public readonly struct TraceId : IEquatable<TraceId>
{
    public string Value { get; }

    public TraceId(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("TraceId no puede ser vacío.", nameof(value));
        }

        Value = value;
    }

    public static TraceId FromActivity(ActivityTraceId id) => new(id.ToHexString());

    public static bool TryParse(string? value, out TraceId traceId)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length is not (16 or 32) || !Hex.IsHex(value))
        {
            traceId = default;
            return false;
        }

        traceId = new TraceId(value);
        return true;
    }

    public bool Equals(TraceId other) =>
        string.Equals(Value, other.Value, StringComparison.OrdinalIgnoreCase);

    public override bool Equals(object? obj) => obj is TraceId other && Equals(other);

    public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Value ?? "");

    public override string ToString() => Value ?? "";

    public static bool operator ==(TraceId left, TraceId right) => left.Equals(right);

    public static bool operator !=(TraceId left, TraceId right) => !left.Equals(right);
}

public readonly struct SpanId : IEquatable<SpanId>
{
    public string Value { get; }

    public SpanId(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("SpanId no puede ser vacío.", nameof(value));
        }

        Value = value;
    }

    public static SpanId FromActivity(ActivitySpanId id) => new(id.ToHexString());

    public static bool TryParse(string? value, out SpanId spanId)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length != 16 || !Hex.IsHex(value))
        {
            spanId = default;
            return false;
        }

        spanId = new SpanId(value);
        return true;
    }

    public bool Equals(SpanId other) =>
        string.Equals(Value, other.Value, StringComparison.OrdinalIgnoreCase);

    public override bool Equals(object? obj) => obj is SpanId other && Equals(other);

    public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Value ?? "");

    public override string ToString() => Value ?? "";

    public static bool operator ==(SpanId left, SpanId right) => left.Equals(right);

    public static bool operator !=(SpanId left, SpanId right) => !left.Equals(right);
}

file static class Hex
{
    public static bool IsHex(string value)
    {
        foreach (var character in value)
        {
            if (!char.IsAsciiHexDigit(character))
            {
                return false;
            }
        }

        return true;
    }
}
