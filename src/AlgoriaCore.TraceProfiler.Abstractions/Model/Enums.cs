namespace AlgoriaCore.TraceProfiler.Abstractions;

public enum SpanKind
{
    Internal = 0,
    Server = 1,
    Client = 2,
    Producer = 3,
    Consumer = 4
}

public enum SpanStatus
{
    Unset = 0,
    Ok = 1,
    Error = 2
}

public enum SamplingStrategy
{
    Always = 0,
    Never = 1,
    Probability = 2,
    RuleBased = 3
}

public enum SamplingRuleDecision
{
    Always = 0,
    Never = 1
}

public enum ArgumentCaptureMode
{
    Off = 0,
    NamesOnly = 1,
    AllowList = 2
}

public enum ProfilerSessionStatus
{
    Starting = 0,
    Running = 1,
    Stopped = 2
}
