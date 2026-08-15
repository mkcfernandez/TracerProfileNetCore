using AlgoriaCore.TraceProfiler.Samples.WebApi.Orders;
using Microsoft.AspNetCore.Mvc;

namespace AlgoriaCore.TraceProfiler.Samples.WebApi.Controllers;

[ApiController]
[Route("api/orders")]
public sealed class OrdersController : ControllerBase
{
    private readonly IOrderManager _orders;

    public OrdersController(IOrderManager orders)
    {
        _orders = orders;
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<OrderResponse>> Get(int id, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _orders.GetAsync(id, cancellationToken).ConfigureAwait(false));
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    [HttpGet("boom")]
    public Task<OrderResponse> Boom() =>
        throw new InvalidOperationException("Error de demostración del profiler.");
}
