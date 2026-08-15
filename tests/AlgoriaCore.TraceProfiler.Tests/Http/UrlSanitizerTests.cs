using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Http;

namespace AlgoriaCore.TraceProfiler.Tests.Http;

public sealed class UrlSanitizerTests
{
    [Fact]
    public void Redacts_sensitive_query_parameters_and_keeps_safe_ones()
    {
        var options = new TraceProfilerOptions();
        options.Http.CaptureQueryString = true;
        var uri = new Uri("https://payments.example/authorize?orderId=9&access_token=super-secret&api_key=k");
        var sanitized = UrlSanitizer.Sanitize(uri, options);

        Assert.Contains("orderId=9", sanitized);
        Assert.Contains("access_token=[REDACTED]", sanitized);
        Assert.Contains("api_key=[REDACTED]", sanitized);
        Assert.DoesNotContain("super-secret", sanitized);
        Assert.DoesNotContain("user:pass", sanitized);
    }

    [Fact]
    public void Strips_userinfo_from_url()
    {
        var options = new TraceProfilerOptions();
        var sanitized = UrlSanitizer.Sanitize(new Uri("https://user:pass@payments.example/pay"), options);
        Assert.Equal("https://payments.example/pay", sanitized);
        Assert.DoesNotContain("user", sanitized);
        Assert.DoesNotContain("pass", sanitized);
    }

    [Fact]
    public void Omits_query_when_capture_is_disabled()
    {
        var options = new TraceProfilerOptions();
        options.Http.CaptureQueryString = false;
        options.CaptureQueryString = false;
        options.Capture.CaptureQueryString = false;
        var sanitized = UrlSanitizer.Sanitize(new Uri("https://api.example/items?id=1&token=abc"), options);
        Assert.Equal("https://api.example/items", sanitized);
        Assert.DoesNotContain("token", sanitized);
    }
}
