using AlgoriaCore.TraceProfiler.Benchmarks;
using BenchmarkDotNet.Running;

if (args is ["--probe"])
{
    await QuickProbe.RunAsync();
    return;
}

BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
