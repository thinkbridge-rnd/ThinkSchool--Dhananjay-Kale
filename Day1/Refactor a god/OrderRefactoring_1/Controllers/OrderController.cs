
using Microsoft.AspNetCore.Mvc;
using OrderRefactoring_1.DTOs;
using OrderRefactoring_1.Exceptions;
using OrderRefactoring_1.Services;

namespace OrderRefactoring_1.Controllers
{
    [ApiController]
    [Route("api/orders")]
    public class OrderController : ControllerBase
    {
        private readonly IOrderService _orderService;
        private readonly ILogger<OrderController> _logger;

        public OrderController(
            IOrderService orderService,
            ILogger<OrderController> logger)
        {
            _orderService = orderService;
            _logger = logger;
        }

        [HttpPost]
        [ProducesResponseType(
            typeof(CreateOrderResponse),
            StatusCodes.Status200OK)]
        [ProducesResponseType(
            typeof(ErrorResponse),
            StatusCodes.Status400BadRequest)]
        [ProducesResponseType(
            typeof(ErrorResponse),
            StatusCodes.Status404NotFound)]
        [ProducesResponseType(
            typeof(ErrorResponse),
            StatusCodes.Status409Conflict)]
        [ProducesResponseType(
            typeof(ProblemDetails),
            StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<CreateOrderResponse>> CreateOrder(
            [FromBody] CreateOrderRequest request,
            CancellationToken cancellationToken)
        {
            try
            {
                var response = await _orderService.CreateOrderAsync(
                    request,
                    cancellationToken);

                _logger.LogInformation(
                    "Order {OrderId} created successfully.",
                    response.OrderId);

                return Ok(response);
            }
            // Only order exceptions are caught: their messages are safe for
            // clients. Anything else is logged by UseExceptionHandler and
            // returned as a ProblemDetails 500 without details.
            catch (OrderNotFoundException ex)
            {
                _logger.LogWarning(
                    ex,
                    "Customer or product not found.");

                return NotFound(new ErrorResponse
                {
                    Success = false,
                    Message = ex.Message
                });
            }
            catch (OrderConcurrencyException ex)
            {
                _logger.LogWarning(
                    ex,
                    "Order conflicted with other orders.");

                return Conflict(new ErrorResponse
                {
                    Success = false,
                    Message = ex.Message
                });
            }
            catch (OrderException ex)
            {
                _logger.LogWarning(
                    ex,
                    "Order request rejected.");

                return BadRequest(new ErrorResponse
                {
                    Success = false,
                    Message = ex.Message
                });
            }
        }
    }
}
