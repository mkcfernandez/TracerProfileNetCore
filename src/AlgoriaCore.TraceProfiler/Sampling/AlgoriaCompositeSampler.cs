using System.Globalization;
using AlgoriaCore.TraceProfiler.Abstractions;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.Sampling;

public sealed class AlgoriaCompositeSampler : ITraceSampler
{
    private readonly TraceProfilerOptions _options;
    private readonly string[] _excludedPaths;
    private readonly SamplingRule[] _rules;

    public AlgoriaCompositeSampler(IOptions<TraceProfilerOptions> options)
    {
        _options = options.Value;
        _excludedPaths = _options.ExcludedPaths
            .Concat(_options.Instrumentation.ExcludedPaths)
            .Concat(_options.Instrumentation.ExcludedPathPrefixes)
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        _rules = _options.Sampling.Rules.Count == 0
            ? []
            : _options.Sampling.Rules.OrderBy(item => item.Order).ToArray();
    }

    public SamplingDecision ShouldSample(in SamplingParameters parameters)
    {
        if (!_options.Enabled)
        {
            return new SamplingDecision(false, false, "Disabled", "profiler disabled");
        }

        for (var i = 0; i < _excludedPaths.Length; i++)
        {
            var prefix = _excludedPaths[i];
            if (PathMatches(parameters.HttpPath, prefix))
            {
                return new SamplingDecision(false, false, "ExcludedPath", prefix);
            }
        }

        for (var i = 0; i < _rules.Length; i++)
        {
            var rule = _rules[i];
            if (!RuleMatches(rule, parameters))
            {
                continue;
            }

            return rule.Decision == SamplingRuleDecision.Always
                ? new SamplingDecision(true, true, "RuleBased", rule.PathPrefix ?? rule.HttpMethod ?? "rule")
                : new SamplingDecision(false, false, "RuleBased", rule.PathPrefix ?? rule.HttpMethod ?? "rule");
        }

        return _options.Sampling.Strategy switch
        {
            SamplingStrategy.Always => new SamplingDecision(true, true, "Always", "always"),
            SamplingStrategy.Never => new SamplingDecision(false, false, "Never", "never"),
            SamplingStrategy.Probability => ParentOrProbability(parameters),
            SamplingStrategy.RuleBased => ParentOrDefault(parameters, new SamplingDecision(false, false, "RuleBased", "no matching rule")),
            _ => new SamplingDecision(true, true, "Always", "default")
        };
    }

    private SamplingDecision ParentOrProbability(in SamplingParameters parameters)
    {
        if (IsParentRecorded(parameters.ParentContext))
        {
            return new SamplingDecision(true, true, "ParentBased", "parent recorded");
        }

        return DecideProbability(parameters.TraceId);
    }

    private static SamplingDecision ParentOrDefault(in SamplingParameters parameters, SamplingDecision fallback) =>
        IsParentRecorded(parameters.ParentContext)
            ? new SamplingDecision(true, true, "ParentBased", "parent recorded")
            : fallback;

    private static bool IsParentRecorded(ActivityContext parent) =>
        parent != default && parent.TraceFlags.HasFlag(ActivityTraceFlags.Recorded);

    private SamplingDecision DecideProbability(TraceId traceId)
    {
        var probability = Math.Clamp(_options.Sampling.Probability, 0, 1);
        if (probability >= 1)
        {
            return new SamplingDecision(true, true, "Probability", "1.0");
        }

        if (probability <= 0)
        {
            return new SamplingDecision(false, false, "Probability", "0.0");
        }

        var sampled = HashRatio(traceId.Value) < probability;
        return new SamplingDecision(sampled, sampled, "Probability", probability.ToString("0.###", CultureInfo.InvariantCulture));
    }

    internal static double HashRatio(string traceId)
    {
        ulong value = 0;
        var length = traceId.Length;
        for (var i = 0; i < 16; i++)
        {
            var digit = i < length ? HexNibble(traceId[i]) : 0;
            value = (value << 4) | digit;
        }

        return value / (double)ulong.MaxValue;
    }

    private static ulong HexNibble(char character)
    {
        if (character is >= '0' and <= '9')
        {
            return (ulong)(character - '0');
        }

        if (character is >= 'a' and <= 'f')
        {
            return (ulong)(character - 'a' + 10);
        }

        if (character is >= 'A' and <= 'F')
        {
            return (ulong)(character - 'A' + 10);
        }

        return 0;
    }

    private static bool RuleMatches(SamplingRule rule, in SamplingParameters parameters)
    {
        if (!string.IsNullOrWhiteSpace(rule.HttpMethod) &&
            !string.Equals(rule.HttpMethod, parameters.HttpMethod, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return PathMatches(parameters.HttpPath, rule.PathPrefix);
    }

    private static bool PathMatches(string? path, string? prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(path) &&
               path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }
}
