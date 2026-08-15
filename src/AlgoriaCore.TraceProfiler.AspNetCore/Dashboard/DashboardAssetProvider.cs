using System.Reflection;

namespace AlgoriaCore.TraceProfiler.AspNetCore;

internal static class DashboardAssetProvider
{
    private static readonly Assembly Assembly = typeof(DashboardAssetProvider).Assembly;
    private const string Prefix = "AlgoriaCore.TraceProfiler.AspNetCore.Dashboard.wwwroot.";

    public static bool TryGet(string file, out byte[] content, out string contentType)
    {
        content = [];
        contentType = "application/octet-stream";
        var safe = Path.GetFileName(file.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(safe) || safe.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        var resource = Prefix + safe;
        using var stream = Assembly.GetManifestResourceStream(resource);
        if (stream is null)
        {
            return false;
        }

        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        content = memory.ToArray();
        contentType = Path.GetExtension(safe).ToLowerInvariant() switch
        {
            ".html" => "text/html; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".js" => "application/javascript; charset=utf-8",
            ".svg" => "image/svg+xml",
            _ => "application/octet-stream"
        };
        return true;
    }
}
