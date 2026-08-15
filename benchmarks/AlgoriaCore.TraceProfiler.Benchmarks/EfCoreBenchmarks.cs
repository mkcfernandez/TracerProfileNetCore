using AlgoriaCore.TraceProfiler;
using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.Enrichment;
using AlgoriaCore.TraceProfiler.EntityFramework;
using AlgoriaCore.TraceProfiler.Mapping;
using AlgoriaCore.TraceProfiler.Processing;
using AlgoriaCore.TraceProfiler.Redaction;
using AlgoriaCore.TraceProfiler.Sampling;
using AlgoriaCore.TraceProfiler.Storage;
using BenchmarkDotNet.Attributes;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.Benchmarks;

[MemoryDiagnoser]
public class EfCoreBenchmarks : IAsyncDisposable
{
    private SqliteConnection _plainConnection = null!;
    private SqliteConnection _instrumentedConnection = null!;
    private SqliteConnection _noSqlConnection = null!;
    private SqliteConnection _sampledConnection = null!;
    private BenchDbContext _plain = null!;
    private BenchDbContext _instrumented = null!;
    private BenchDbContext _noSql = null!;
    private BenchDbContext _sampled = null!;
    private readonly List<IAsyncDisposable> _disposables = [];

    [GlobalSetup]
    public void Setup()
    {
        _plain = CreateContext("plain", instrument: false, out _plainConnection, _ => { });
        _instrumented = CreateContext("instrumented", instrument: true, out _instrumentedConnection, options =>
            options.Sampling.Strategy = SamplingStrategy.Always);
        _noSql = CreateContext("nosql", instrument: true, out _noSqlConnection, options =>
        {
            options.EntityFramework.CaptureSql = false;
            options.Capture.CaptureSql = false;
        });
        _sampled = CreateContext("sampled", instrument: true, out _sampledConnection, options =>
            options.Sampling.Strategy = SamplingStrategy.Never);
    }

    [Benchmark(Baseline = true)]
    public Task<int> Query_without_instrumentation() => _plain.Orders.CountAsync();

    [Benchmark]
    public Task<int> Query_instrumented() => _instrumented.Orders.CountAsync();

    [Benchmark]
    public Task<int> Query_instrumented_without_sql_text() => _noSql.Orders.CountAsync();

    [Benchmark]
    public Task<int> Query_instrumented_sampling_disabled() => _sampled.Orders.CountAsync();

    public async ValueTask DisposeAsync()
    {
        await _plain.DisposeAsync();
        await _instrumented.DisposeAsync();
        await _noSql.DisposeAsync();
        await _sampled.DisposeAsync();
        await _plainConnection.DisposeAsync();
        await _instrumentedConnection.DisposeAsync();
        await _noSqlConnection.DisposeAsync();
        await _sampledConnection.DisposeAsync();
        foreach (var disposable in _disposables)
        {
            await disposable.DisposeAsync();
        }
    }

    private BenchDbContext CreateContext(
        string name,
        bool instrument,
        out SqliteConnection connection,
        Action<TraceProfilerOptions> configure)
    {
        connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var builder = new DbContextOptionsBuilder<BenchDbContext>().UseSqlite(connection);
        if (instrument)
        {
            var options = new TraceProfilerOptions
            {
                Enabled = true,
                ServiceName = $"ef-bench-{name}",
                ActivitySourceName = $"Algoria.TraceProfiler.EfBench.{name}.{Guid.NewGuid():N}"
            };
            options.Sampling.Strategy = SamplingStrategy.Always;
            options.Storage.MaxTraces = 32;
            options.Storage.CleanupInterval = TimeSpan.FromHours(1);
            configure(options);
            var opts = Options.Create(options);
            var storage = new InMemoryTraceStorage(opts);
            var collector = new DefaultTraceCollector(storage, new DefaultDataRedactor(opts), opts);
            var profiler = new TraceProfiler(
                opts,
                new AlgoriaCompositeSampler(opts),
                new ActivitySpanMapper(opts),
                collector,
                [new ResourceSpanEnricher(opts)],
                options.ActivitySourceName);
            _disposables.Add(profiler);
            _disposables.Add(storage);
            var processor = new EfCommandSpanProcessor(profiler, opts, new DefaultDataRedactor(opts), new EfQueryCorrelation());
            builder.AddAlgoriaTraceProfiler(new AlgoriaEfCommandInterceptor(processor));
        }

        var db = new BenchDbContext(builder.Options);
        db.Database.EnsureCreated();
        db.Orders.Add(new BenchOrder { Id = 1, Name = "Ada" });
        db.SaveChanges();
        return db;
    }
}

public sealed class BenchOrder
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public sealed class BenchDbContext : DbContext
{
    public BenchDbContext(DbContextOptions<BenchDbContext> options) : base(options)
    {
    }

    public DbSet<BenchOrder> Orders => Set<BenchOrder>();
}
