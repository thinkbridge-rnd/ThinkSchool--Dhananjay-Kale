using CollectionsApi.Domain;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace CollectionsApi.Middleware;

/// <summary>The single place where exceptions become ProblemDetails responses.</summary>
public sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var (status, title, detail) = exception switch
        {
            IBusinessRuleViolation and ArgumentException =>
                (StatusCodes.Status400BadRequest, "Invalid collection data.", exception.Message),

            IBusinessRuleViolation =>
                (StatusCodes.Status400BadRequest, "Collection rule violated.", exception.Message),

            QuoteNotInCollectionException =>
                (StatusCodes.Status404NotFound, "Quote not found in collection.", exception.Message),

            // Raised by ASP.NET Core for malformed JSON or a missing body.
            BadHttpRequestException badRequest =>
                (badRequest.StatusCode, "Invalid request.", "The request could not be read."),

            _ => (StatusCodes.Status500InternalServerError,
                "An unexpected error occurred.",
                "The server could not process the request.")
        };

        if (status >= StatusCodes.Status500InternalServerError)
            logger.LogError(exception, "Unhandled exception for {Path}", httpContext.Request.Path);
        else
            logger.LogWarning("Rejected request for {Path}: {Reason}",
                httpContext.Request.Path, exception.Message);

        var problem = new ProblemDetails
        {
            Status = status,
            Title = title,
            Detail = detail,
            Instance = httpContext.Request.Path
        };

        httpContext.Response.StatusCode = status;

        await httpContext.Response.WriteAsJsonAsync(
            problem,
            options: null,
            contentType: "application/problem+json",
            cancellationToken);

        return true;
    }
}
