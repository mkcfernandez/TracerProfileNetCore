using System.Diagnostics;
using AlgoriaCore.TraceProfiler.Abstractions;

namespace AlgoriaCore.TraceProfiler.Http;

internal static class HttpClientTagWriter
{
    public const string InstrumentedTag = "algoria.http.instrumented";

    private static readonly string[] SensitiveHeaderFragments =
    [
        "authorization", "cookie", "set-cookie", "password", "pwd", "secret", "token", "api-key", "apikey"
    ];

    public static bool IsOutgoingHttpActivity(Activity? activity)
    {
        if (activity is not { Recorded: true, Kind: ActivityKind.Client })
        {
            return false;
        }

        if (activity.GetTagItem(InstrumentedTag) is true or "true")
        {
            return true;
        }

        if (activity.GetTagItem("http.request.method") is not null ||
            activity.GetTagItem("http.method") is not null)
        {
            return true;
        }

        var source = activity.Source.Name;
        return source.Equals("System.Net.Http", StringComparison.Ordinal) ||
               source.Contains("Http", StringComparison.OrdinalIgnoreCase) &&
               (source.Contains("OpenTelemetry", StringComparison.OrdinalIgnoreCase) ||
                source.Contains("System.Net", StringComparison.OrdinalIgnoreCase));
    }

    public static string BuildSpanName(HttpRequestMessage request)
    {
        var method = request.Method.Method;
        var uri = request.RequestUri;
        var host = uri?.IdnHost ?? uri?.Host ?? "unknown";
        var path = string.IsNullOrEmpty(uri?.AbsolutePath) ? "/" : uri!.AbsolutePath;
        return $"HTTP {method} {host}{path}";
    }

    public static void ApplyRequestTags(ISpanScope scope, HttpRequestMessage request, TraceProfilerOptions options)
    {
        var uri = request.RequestUri;
        scope.SetTag(InstrumentedTag, true);
        scope.SetTag("http.request.method", request.Method.Method);
        scope.SetTag("url.full", UrlSanitizer.Sanitize(uri, options));
        scope.SetTag("url.path", uri?.AbsolutePath ?? "/");
        scope.SetTag("url.scheme", uri?.Scheme ?? "http");
        scope.SetTag("server.address", uri?.IdnHost ?? uri?.Host ?? "");
        if (uri is { IsDefaultPort: false })
        {
            scope.SetTag("server.port", uri.Port);
        }

        scope.SetTag("algoria.component", "http.client");
        if (request.Content?.Headers.ContentLength is { } length)
        {
            scope.SetTag("http.request.body.size", length);
        }

        if (ShouldCaptureHeaders(options))
        {
            foreach (var header in request.Headers)
            {
                if (IsSensitiveHeader(header.Key))
                {
                    continue;
                }

                scope.SetTag($"http.request.header.{header.Key.ToLowerInvariant()}", header.Value.FirstOrDefault());
            }
        }
    }

    public static void ApplyRequestTags(Activity activity, HttpRequestMessage request, TraceProfilerOptions options)
    {
        var uri = request.RequestUri;
        activity.SetTag(InstrumentedTag, true);
        activity.SetTag("http.request.method", request.Method.Method);
        activity.SetTag("url.full", UrlSanitizer.Sanitize(uri, options));
        activity.SetTag("url.path", uri?.AbsolutePath ?? "/");
        activity.SetTag("url.scheme", uri?.Scheme ?? "http");
        activity.SetTag("server.address", uri?.IdnHost ?? uri?.Host ?? "");
        if (uri is { IsDefaultPort: false })
        {
            activity.SetTag("server.port", uri.Port);
        }

        activity.SetTag("algoria.component", "http.client");
        activity.DisplayName = BuildSpanName(request);
    }

    public static void ApplyResponseTags(ISpanScope scope, HttpResponseMessage response)
    {
        var status = (int)response.StatusCode;
        scope.SetTag("http.response.status_code", status);
        if (response.Content.Headers.ContentLength is { } length)
        {
            scope.SetTag("http.response.body.size", length);
        }

        if (status >= 500)
        {
            scope.SetStatus(SpanStatus.Error, $"HTTP {status}");
        }
        else if (status < 400)
        {
            scope.SetStatus(SpanStatus.Ok);
        }
    }

    public static void ApplyResponseTags(Activity activity, HttpResponseMessage response)
    {
        var status = (int)response.StatusCode;
        activity.SetTag("http.response.status_code", status);
        activity.SetStatus(status >= 500 ? ActivityStatusCode.Error : ActivityStatusCode.Ok,
            status >= 500 ? $"HTTP {status}" : null);
    }

    public static bool IsSensitiveHeader(string key) =>
        SensitiveHeaderFragments.Any(fragment => key.Contains(fragment, StringComparison.OrdinalIgnoreCase));

    public static bool IsHostExcluded(Uri? uri, TraceProfilerOptions options)
    {
        if (uri is null || options.Http.ExcludedHosts.Length == 0)
        {
            return false;
        }

        var host = uri.IdnHost ?? uri.Host;
        return options.Http.ExcludedHosts.Any(excluded =>
            host.Equals(excluded, StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith("." + excluded, StringComparison.OrdinalIgnoreCase));
    }

    private static bool ShouldCaptureHeaders(TraceProfilerOptions options) =>
        options.Http.CaptureHeaders || options.CaptureHeaders || options.Capture.CaptureHeaders ||
        options.Capture.CaptureHttpHeaders;
}
