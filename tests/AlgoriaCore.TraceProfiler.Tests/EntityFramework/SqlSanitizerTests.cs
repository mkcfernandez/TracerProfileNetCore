using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Redaction;

namespace AlgoriaCore.TraceProfiler.Tests.EntityFramework;

public sealed class SqlSanitizerTests
{
    [Fact]
    public void Replaces_string_literals_and_redacts_password_assignments()
    {
        var options = new TraceProfilerOptions();
        var sql = "SELECT * FROM Users WHERE Email = 'ada@example.com' AND password = 'hunter2'";
        var sanitized = SqlSanitizer.Sanitize(sql, options);

        Assert.DoesNotContain("ada@example.com", sanitized);
        Assert.DoesNotContain("hunter2", sanitized);
        Assert.Contains("password=[REDACTED]", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Email = ?", sanitized);
    }

    [Fact]
    public void Fingerprint_normalizes_literals_for_n_plus_one()
    {
        var options = new TraceProfilerOptions();
        var first = SqlSanitizer.Fingerprint("SELECT * FROM Orders WHERE Id = 1", options);
        var second = SqlSanitizer.Fingerprint("SELECT * FROM Orders WHERE Id = 99", options);
        Assert.Equal(first, second);
    }

    [Fact]
    public void Truncates_to_max_sql_length()
    {
        var options = new TraceProfilerOptions();
        options.EntityFramework.MaxSqlLength = 32;
        options.Capture.MaxSqlLength = 32;
        var sanitized = SqlSanitizer.Sanitize(new string('A', 80), options);
        Assert.Equal(32, sanitized.Length);
    }
}
