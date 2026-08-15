namespace AlgoriaCore.TraceProfiler.Tests.Autofac;

public interface IOrderRepository
{
    Task<int> GetAsync(int id);
    ValueTask<int> GetValueAsync(int id);
    int Get(int id);
    void Touch(int id);
}

public sealed class OrderRepository : IOrderRepository
{
    public Task<int> GetAsync(int id) => Task.FromResult(id);
    public ValueTask<int> GetValueAsync(int id) => new(id);
    public int Get(int id) => id;
    public void Touch(int id) { }
}

public interface IOrderManager
{
    Task<int> GetAsync(int id);
    Task FailAsync();
    ValueTask PingAsync();
    int Get(int id);
    void Touch(int id);
}

public sealed class OrderManager : IOrderManager
{
    private readonly IOrderRepository _repository;

    public OrderManager(IOrderRepository repository)
    {
        _repository = repository;
    }

    public async Task<int> GetAsync(int id) =>
        await _repository.GetAsync(id).ConfigureAwait(false);

    public Task FailAsync() => throw new InvalidOperationException("boom");

    public ValueTask PingAsync() => ValueTask.CompletedTask;

    public int Get(int id) => _repository.Get(id);

    public void Touch(int id) => _repository.Touch(id);
}

public interface IPaymentService
{
    Task<bool> AuthorizeAsync(int orderId, string password);
}

public sealed class PaymentService : IPaymentService
{
    public Task<bool> AuthorizeAsync(int orderId, string password) =>
        Task.FromResult(password.Length > 0);
}

public interface IOrderWorker
{
    int Run(int value);
}

public sealed class OrderWorker : IOrderWorker
{
    public int Run(int value) => value * 2;
}

public interface IBillingCalculator
{
    int Add(int left, int right);
}

public sealed class BillingCalculator : IBillingCalculator
{
    public int Add(int left, int right) => left + right;
}
