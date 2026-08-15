using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Redaction;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.Tests;

public sealed class RedactorTests
{
    [Fact]
    public void Redacts_authorization_and_keeps_safe_tags()
    {
        var options = new TraceProfilerOptions();
        options.Capture.CaptureHttpHeaders = true;
        var redactor = new DefaultDataRedactor(Options.Create(options));
        var span = SampleSpan([
            new TraceTag { Key = "http.request.header.authorization", Value = "Bearer secret-token" },
            new TraceTag { Key = "http.request.method", Value = "GET" },
            new TraceTag { Key = "db.statement", Value = "SELECT * FROM Orders" }
        ]);

        var redacted = redactor.Redact(span);

        Assert.Equal("[REDACTED]", redacted.Tags.Single(tag => tag.Key.Contains("authorization")).Value);
        Assert.Equal("GET", redacted.Tags.Single(tag => tag.Key == "http.request.method").Value);
        Assert.Equal("SELECT * FROM Orders", redacted.Tags.Single(tag => tag.Key == "db.statement").Value);
    }

    [Fact]
    public void Drops_sql_when_capture_is_disabled()
    {
        var options = new TraceProfilerOptions();
        options.Capture.CaptureSql = false;
        var redactor = new DefaultDataRedactor(Options.Create(options));
        var redacted = redactor.Redact(SampleSpan([new TraceTag { Key = "db.statement", Value = "SELECT 1" }]));

        Assert.DoesNotContain(redacted.Tags, tag => tag.Key == "db.statement");
    }

    private static SpanRecord SampleSpan(List<TraceTag> tags) => new()
    {
        TraceId = new TraceId("0123456789abcdef0123456789abcdef"),
        SpanId = new SpanId("0123456789abcdef"),
        Name = "GET /api/orders",
        Tags = tags
    };
}
