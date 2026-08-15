using AlgoriaCore.TraceProfiler.Samples.WebApi.Data;
using Microsoft.EntityFrameworkCore;

namespace AlgoriaCore.TraceProfiler.Samples.WebApi.Orders;

public interface IOrderRepository
{
    Task<Order?> GetAsync(int id, CancellationToken cancellationToken);
}

public sealed class OrderRepository : IOrderRepository
{
    private readonly AppDbContext _db;

    public OrderRepository(AppDbContext db)
    {
        _db = db;
    }

    public Task<Order?> GetAsync(int id, CancellationToken cancellationToken) =>
        _db.Orders.AsNoTracking().FirstOrDefaultAsync(order => order.Id == id, cancellationToken);
}

public interface IPaymentService
{
    Task<bool> AuthorizeAsync(int orderId, decimal amount, CancellationToken cancellationToken);
}

public sealed class PaymentService : IPaymentService
{
    private readonly IHttpClientFactory _httpClientFactory;

    public PaymentService(IHttpClientFactory httpClientFactory)
    {
        _httpClientFactory = httpClientFactory;
    }

    public async Task<bool> AuthorizeAsync(int orderId, decimal amount, CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient("payments");
        using var response = await client.PostAsJsonAsync(
            "/external/payments",
            new { orderId, amount },
            cancellationToken).ConfigureAwait(false);
        return response.IsSuccessStatusCode;
    }
}

public interface IOrderManager
{
    Task<OrderResponse> GetAsync(int id, CancellationToken cancellationToken);
}

public sealed class OrderManager : IOrderManager
{
    private readonly IOrderRepository _repository;
    private readonly IPaymentService _payments;

    public OrderManager(IOrderRepository repository, IPaymentService payments)
    {
        _repository = repository;
        _payments = payments;
    }

    public async Task<OrderResponse> GetAsync(int id, CancellationToken cancellationToken)
    {
        var order = await _repository.GetAsync(id, cancellationToken).ConfigureAwait(false)
                    ?? throw new KeyNotFoundException($"Pedido {id} no existe.");

        var authorized = await _payments.AuthorizeAsync(order.Id, order.Total, cancellationToken)
            .ConfigureAwait(false);

        return new OrderResponse(order.Id, order.Customer, order.Total, authorized);
    }
}

public sealed record OrderResponse(int Id, string Customer, decimal Total, bool PaymentAuthorized);
