using System.Text;
using AlgoriaCore.TraceProfiler.Abstractions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace AlgoriaCore.TraceProfiler.AspNetCore;

internal static class HttpActivityTagWriter
{
    private static readonly string[] SensitiveHeaderFragments =
    [
        "authorization", "cookie", "set-cookie", "password", "pwd", "secret", "token", "api-key", "apikey"
    ];

    public static void ApplyRequestTags(Activity activity, HttpContext context, TraceProfilerOptions options)
    {
        var request = context.Request;
        activity.SetTag("http.request.method", request.Method);
        activity.SetTag("url.path", request.Path.Value ?? "/");
        activity.SetTag("server.address", request.Host.Host);
        if (request.Host.Port is { } port)
        {
            activity.SetTag("server.port", port);
        }

        activity.SetTag("url.scheme", request.Scheme);
        activity.SetTag("network.protocol.name", "http");
        activity.SetTag("http.request.protocol", request.Protocol);
        if (request.ContentLength is { } requestLength)
        {
            activity.SetTag("http.request.body.size", requestLength);
        }

        if (ShouldCaptureUserAgent(options))
        {
            var userAgent = request.Headers.UserAgent.ToString();
            if (!string.IsNullOrWhiteSpace(userAgent))
            {
                activity.SetTag("user_agent.original", Truncate(userAgent, options));
            }
        }

        if (ShouldCaptureClientIp(options))
        {
            var ip = context.Connection.RemoteIpAddress?.ToString();
            if (!string.IsNullOrWhiteSpace(ip))
            {
                activity.SetTag("client.address", ip);
            }
        }

        if (ShouldCaptureQuery(options) && request.QueryString.HasValue)
        {
            activity.SetTag("url.query", RedactQuery(request.QueryString.Value, options));
        }

        if (ShouldCaptureHeaders(options))
        {
            foreach (var header in request.Headers)
            {
                if (IsSensitive(header.Key))
                {
                    continue;
                }

                activity.SetTag($"http.request.header.{header.Key.ToLowerInvariant()}", Truncate(header.Value.ToString(), options));
            }
        }

        if (options.CaptureRequestBody || options.Capture.CaptureRequestBody)
        {
            TryCaptureBody(activity, request, "http.request.body", options);
        }
    }

    public static void ApplyResponseTags(Activity activity, HttpContext context, TraceProfilerOptions options)
    {
        var route = ResolveRoute(context);
        if (!string.IsNullOrWhiteSpace(route))
        {
            activity.SetTag("http.route", route);
        }

        activity.SetTag("http.response.status_code", context.Response.StatusCode);
        if (context.Response.ContentLength is { } responseLength)
        {
            activity.SetTag("http.response.body.size", responseLength);
        }

        var method = context.Request.Method;
        var display = $"{method} {route ?? context.Request.Path.Value ?? "/"}";
        activity.DisplayName = display;

        if (context.Response.StatusCode >= 500)
        {
            activity.SetStatus(ActivityStatusCode.Error, $"HTTP {context.Response.StatusCode}");
        }
        else if (context.Response.StatusCode < 400)
        {
            activity.SetStatus(ActivityStatusCode.Ok);
        }
    }

    public static void RecordException(Activity activity, Exception exception)
    {
        activity.SetStatus(ActivityStatusCode.Error, exception.Message);
        activity.AddEvent(new ActivityEvent("exception", tags: new ActivityTagsCollection
        {
            { "exception.type", exception.GetType().FullName },
            { "exception.message", exception.Message },
            { "exception.stacktrace", exception.StackTrace },
            { "exception.escaped", true }
        }));
    }

    public static bool CanReuseExistingActivity(Activity? activity) =>
        activity is { Recorded: true } &&
        (activity.Kind is ActivityKind.Server ||
         activity.Source.Name.Contains("AspNetCore", StringComparison.OrdinalIgnoreCase) ||
         activity.OperationName.Contains("Microsoft.AspNetCore", StringComparison.OrdinalIgnoreCase));

    public static string BuildSpanName(HttpContext context) =>
        $"{context.Request.Method} {ResolveRoute(context) ?? context.Request.Path.Value ?? "/"}";

    public static bool TryParseIncomingContext(HttpRequest request, out ActivityContext parent)
    {
        var traceparent = request.Headers.TraceParent.ToString();
        if (string.IsNullOrWhiteSpace(traceparent))
        {
            parent = default;
            return false;
        }

        return ActivityContext.TryParse(traceparent, request.Headers.TraceState.ToString(), isRemote: true, out parent);
    }

    private static string? ResolveRoute(HttpContext context)
    {
        if (context.GetEndpoint() is RouteEndpoint route)
        {
            return route.RoutePattern.RawText;
        }

        return context.Request.RouteValues.Count == 0
            ? null
            : context.Request.Path.Value;
    }

    private static bool ShouldCaptureHeaders(TraceProfilerOptions options) =>
        options.CaptureHeaders || options.Capture.CaptureHeaders || options.Capture.CaptureHttpHeaders;

    private static bool ShouldCaptureUserAgent(TraceProfilerOptions options) =>
        options.CaptureUserAgent || options.Capture.CaptureUserAgent;

    private static bool ShouldCaptureClientIp(TraceProfilerOptions options) =>
        options.CaptureClientIp || options.Capture.CaptureClientIp;

    private static bool ShouldCaptureQuery(TraceProfilerOptions options) =>
        options.CaptureQueryString || options.Capture.CaptureQueryString;

    private static bool IsSensitive(string key) =>
        SensitiveHeaderFragments.Any(fragment => key.Contains(fragment, StringComparison.OrdinalIgnoreCase));

    private static string Truncate(string value, TraceProfilerOptions options)
    {
        var max = Math.Max(32, options.Capture.MaxTagValueLength);
        return value.Length <= max ? value : value[..max];
    }

    private static string RedactQuery(string? query, TraceProfilerOptions options)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return "";
        }

        var builder = new StringBuilder();
        var text = query.TrimStart('?');
        foreach (var pair in text.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            var key = parts[0];
            var value = parts.Length > 1 && !IsSensitive(key) ? parts[1] : options.Redaction.RedactedValue;
            if (builder.Length > 0)
            {
                builder.Append('&');
            }

            builder.Append(key).Append('=').Append(value);
        }

        return Truncate(builder.ToString(), options);
    }

    private static void TryCaptureBody(Activity activity, HttpRequest request, string tag, TraceProfilerOptions options)
    {
        if (request.ContentLength is > 0 && request.ContentLength > options.MaxBodySize && options.MaxBodySize > 0)
        {
            return;
        }

        if (request.ContentType is not null &&
            request.ContentType.Contains("multipart", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            request.EnableBuffering();
            if (!request.Body.CanSeek)
            {
                return;
            }

            var limit = options.MaxBodySize > 0 ? options.MaxBodySize : options.Capture.MaxBodySize;
            limit = Math.Clamp(limit, 1, 16_384);
            var buffer = new byte[limit];
            var position = request.Body.Position;
            request.Body.Position = 0;
            var read = request.Body.Read(buffer, 0, buffer.Length);
            request.Body.Position = position;
            if (read <= 0)
            {
                return;
            }

            var text = Encoding.UTF8.GetString(buffer, 0, read);
            if (IsSensitive(text))
            {
                activity.SetTag(tag, options.Redaction.RedactedValue);
                return;
            }

            activity.SetTag(tag, Truncate(text, options));
        }
        catch
        {
            // El body no debe tumbar el request.
        }
    }
}
