namespace AlgoriaCore.TraceProfiler.Abstractions;

public sealed class TraceProfilerOptions
{
    public const string SectionName = "AlgoriaTraceProfiler";

    public bool Enabled { get; set; } = true;
    public string ActivitySourceName { get; set; } = "Algoria.TraceProfiler";
    public string ServiceName { get; set; } = "unknown";
    public string? ServiceVersion { get; set; }
    public string Environment { get; set; } = "Production";

    public SamplingOptions Sampling { get; set; } = new();
    public CaptureOptions Capture { get; set; } = new();
    public RedactionOptions Redaction { get; set; } = new();
    public StorageOptions Storage { get; set; } = new();
    public InstrumentationOptions Instrumentation { get; set; } = new();
    public AutofacInstrumentationOptions Autofac { get; set; } = new();
    public EntityFrameworkInstrumentationOptions EntityFramework { get; set; } = new();
    public HttpClientInstrumentationOptions Http { get; set; } = new();

    public bool CaptureHeaders { get; set; }
    public bool CaptureRequestBody { get; set; }
    public bool CaptureResponseBody { get; set; }
    public bool CaptureQueryString { get; set; }
    public bool CaptureUserAgent { get; set; } = true;
    public bool CaptureClientIp { get; set; }
    public int MaxBodySize { get; set; } = 2048;
    public string[] ExcludedPaths { get; set; } = ["/health", "/algoria", "/api/traces", "/api/metrics", "/api/slow-queries"];
    public string[] IncludedPaths { get; set; } = [];
}

public sealed class SamplingOptions
{
    public SamplingStrategy Strategy { get; set; } = SamplingStrategy.Always;
    public double Probability { get; set; } = 0.1;
    public bool AlwaysRecordErrors { get; set; } = true;
    public int SlowThresholdMs { get; set; } = 1000;
    public List<SamplingRule> Rules { get; set; } = [];
}

public sealed class SamplingRule
{
    public int Order { get; set; }
    public string? PathPrefix { get; set; }
    public string? HttpMethod { get; set; }
    public SamplingRuleDecision Decision { get; set; } = SamplingRuleDecision.Never;
}

public sealed class CaptureOptions
{
    public ArgumentCaptureMode Arguments { get; set; } = ArgumentCaptureMode.Off;
    public List<string> ArgumentAllowList { get; set; } = [];
    public bool CaptureSql { get; set; } = true;
    public bool CaptureSqlParameters { get; set; } = false;
    public bool SanitizeSql { get; set; } = true;
    public int MaxSqlLength { get; set; } = 2048;
    public bool CaptureHttpHeaders { get; set; } = false;
    public bool CaptureHeaders { get; set; } = false;
    public bool CaptureRequestBody { get; set; } = false;
    public bool CaptureResponseBody { get; set; } = false;
    public bool CaptureQueryString { get; set; } = false;
    public bool CaptureUserAgent { get; set; } = true;
    public bool CaptureClientIp { get; set; } = false;
    public int MaxBodySize { get; set; } = 2048;
    public int MaxTagValueLength { get; set; } = 256;
    public int MaxTagsPerSpan { get; set; } = 32;
    public int MaxEventsPerSpan { get; set; } = 16;
    public int MaxSpansPerTrace { get; set; } = 200;
}

public sealed class RedactionOptions
{
    public List<string> DeniedKeyFragments { get; set; } =
    [
        "authorization",
        "cookie",
        "set-cookie",
        "password",
        "pwd",
        "secret",
        "token",
        "connectionstring",
        "api-key",
        "apikey"
    ];

    public string RedactedValue { get; set; } = "[REDACTED]";
}

public sealed class StorageOptions
{
    public int ChannelCapacity { get; set; } = 4096;
    public int MaxTraces { get; set; } = 1000;
    public TimeSpan Retention { get; set; } = TimeSpan.FromHours(1);
    public TimeSpan CleanupInterval { get; set; } = TimeSpan.FromSeconds(30);
}

public sealed class InstrumentationOptions
{
    public bool AspNetCore { get; set; } = true;
    public bool EntityFramework { get; set; } = true;
    public bool HttpClient { get; set; } = true;
    public bool AutofacInterceptors { get; set; } = true;
    public bool ControllerSpans { get; set; } = false;
    public string[] InterceptTypeNameSuffixes { get; set; } = ["Manager", "Service", "Repository"];
    public string[] ExcludedPathPrefixes { get; set; } = ["/health", "/algoria", "/api/traces", "/api/metrics", "/api/slow-queries"];
    public string[] ExcludedPaths { get; set; } = [];
    public string[] IncludedPaths { get; set; } = [];
}

public sealed class AutofacInstrumentationOptions
{
    public bool Enabled { get; set; } = true;
    public string SpanNameFormat { get; set; } = "{Namespace}.{Type}.{Method}";
    public string[] TypeNameSuffixes { get; set; } = ["Manager", "Service", "Repository"];
    public string[] IncludeNamespaces { get; set; } = [];
    public string[] ExcludeNamespaces { get; set; } = [];
    public string[] IncludeTypes { get; set; } = [];
    public string[] ExcludeTypes { get; set; } = [];
    public string[] IncludeMethods { get; set; } = [];
    public string[] ExcludeMethods { get; set; } = [];
    public int MinimumDurationMs { get; set; }
    public bool CaptureArguments { get; set; }
    public bool CaptureReturnValue { get; set; }
    public SamplingStrategy? Sampling { get; set; }
    public double SamplingProbability { get; set; } = 0.1;
}

public sealed class EntityFrameworkInstrumentationOptions
{
    public bool Enabled { get; set; } = true;
    public bool CaptureSql { get; set; } = true;
    public bool CaptureParameters { get; set; }
    public bool SanitizeSql { get; set; } = true;
    public int MaxSqlLength { get; set; } = 2048;
    public int SlowQueryThresholdMs { get; set; } = 500;
    public int NPlusOneThreshold { get; set; } = 5;
}

public sealed class HttpClientInstrumentationOptions
{
    public bool Enabled { get; set; } = true;
    public bool CaptureQueryString { get; set; }
    public bool CaptureHeaders { get; set; }
    public bool CaptureRequestBody { get; set; }
    public bool CaptureResponseBody { get; set; }
    public string[] ExcludedHosts { get; set; } = [];
    public string[] SensitiveQueryParameters { get; set; } =
    [
        "access_token",
        "refresh_token",
        "id_token",
        "api_key",
        "apikey",
        "auth",
        "authorization",
        "token",
        "session",
        "jwt",
        "password",
        "secret"
    ];
}
