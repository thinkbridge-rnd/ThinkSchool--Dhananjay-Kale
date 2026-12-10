using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using QuotesApi.Middleware;

namespace QuotesApi.Tests;

public sealed class ApiExceptionHandlerTests
{
    [Fact]
    public async Task TryHandleAsync_ForArgumentException_Returns400Problem()
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/test";
        context.Response.Body = new MemoryStream();
        var handler = new ApiExceptionHandler(
            NullLogger<ApiExceptionHandler>.Instance);

        var handled = await handler.TryHandleAsync(
            context,
            new ArgumentException("invalid argument"),
            CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);

        context.Response.Body.Position = 0;
        using var body = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal(
            "Invalid collection operation.",
            body.RootElement.GetProperty("title").GetString());
        Assert.Equal(
            "invalid argument",
            body.RootElement.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task TryHandleAsync_ForUnexpectedException_ReturnsGeneric500Problem()
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/test";
        context.Response.Body = new MemoryStream();
        var handler = new ApiExceptionHandler(
            NullLogger<ApiExceptionHandler>.Instance);

        var handled = await handler.TryHandleAsync(
            context,
            new Exception("sensitive exception details"),
            CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
        Assert.Equal("application/problem+json", context.Response.ContentType);

        context.Response.Body.Position = 0;
        using var body = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal(
            "An unexpected error occurred.",
            body.RootElement.GetProperty("title").GetString());
        var detail = body.RootElement.GetProperty("detail").GetString();
        Assert.Equal("An internal server error occurred.", detail);
        Assert.DoesNotContain("sensitive exception details", detail);
    }
}
