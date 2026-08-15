using AlgoriaCore.TraceProfiler.Abstractions;
using AlgoriaCore.TraceProfiler.EntityFramework;
using AlgoriaCore.TraceProfiler.Redaction;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AlgoriaCore.TraceProfiler.Tests.EntityFramework;

internal sealed class EfTestHost : IAsyncDisposable
{
    private readonly SqliteConnection _connection;

    public ProfilerHarness Harness { get; }
    public TestOrdersContext Db { get; }
    public AlgoriaEfCommandInterceptor Interceptor { get; }
    public EfCommandSpanProcessor Processor { get; }

    private EfTestHost(
        ProfilerHarness harness,
        TestOrdersContext db,
        SqliteConnection connection,
        AlgoriaEfCommandInterceptor interceptor,
        EfCommandSpanProcessor processor)
    {
        Harness = harness;
        Db = db;
        _connection = connection;
        Interceptor = interceptor;
        Processor = processor;
    }

    public static async Task<EfTestHost> CreateAsync(Action<TraceProfilerOptions>? configure = null)
    {
        var harness = ProfilerHarness.Create(options =>
        {
            options.ServiceName = "ef-tests";
            options.Capture.MaxTagsPerSpan = 64;
            options.EntityFramework.SlowQueryThresholdMs = 500;
            configure?.Invoke(options);
        });

        var opts = Microsoft.Extensions.Options.Options.Create(harness.Options);
        var processor = new EfCommandSpanProcessor(
            harness.Profiler,
            opts,
            new DefaultDataRedactor(opts),
            new EfQueryCorrelation());
        var interceptor = new AlgoriaEfCommandInterceptor(processor);

        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var db = new TestOrdersContext(new DbContextOptionsBuilder<TestOrdersContext>()
            .UseSqlite(connection)
            .AddAlgoriaTraceProfiler(interceptor)
            .Options);
        await db.Database.EnsureCreatedAsync();
        db.Orders.AddRange(
            new TestOrder { Id = 1, Customer = "Ada", Total = 10 },
            new TestOrder { Id = 2, Customer = "Grace", Total = 20 });
        await db.SaveChangesAsync();
        await harness.FlushAsync();

        return new EfTestHost(harness, db, connection, interceptor, processor);
    }

    public async Task FlushAsync() => await Harness.FlushAsync();

    public ITraceStorage Storage => Harness.Storage;

    public async ValueTask DisposeAsync()
    {
        await Db.DisposeAsync();
        await _connection.DisposeAsync();
        await Harness.DisposeAsync();
    }
}

internal sealed class TestOrder
{
    public int Id { get; set; }
    public string Customer { get; set; } = "";
    public decimal Total { get; set; }
}

internal sealed class TestOrdersContext : DbContext
{
    public TestOrdersContext(DbContextOptions<TestOrdersContext> options) : base(options)
    {
    }

    public DbSet<TestOrder> Orders => Set<TestOrder>();
}
