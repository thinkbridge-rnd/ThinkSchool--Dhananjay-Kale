using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Features.Authors.Commands;
using QuotesApi.Features.Quotes.Commands;
using QuotesApi.Features.Quotes.Queries;
using QuotesApi.Features.Authors.Queries;
using QuotesApi.Features.Authors.Dapper;
using System.Diagnostics;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration
    .GetConnectionString("DefaultConnection");

builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(connectionString));

// Register command handlers
builder.Services.AddScoped<CreateAuthorHandler>();
builder.Services.AddScoped<CreateQuoteHandler>();

// Register query handlers
builder.Services.AddScoped<GetQuoteByIdHandler>();
builder.Services.AddScoped<GetAuthorSummaryHandler>();
builder.Services.AddScoped<GetAuthorSummaryDapperHandler>();

var app = builder.Build();

app.MapGet("/", () => "ThinkSchool Day 12 - CQRS Lite API");

// Create Author
app.MapPost("/api/authors", async (
    CreateAuthorCommand command,
    CreateAuthorHandler handler,
    CancellationToken cancellationToken) =>
{
    try
    {
        var authorId = await handler.Handle(command, cancellationToken);

        return Results.Created(
            $"/api/authors/{authorId}",
            new { Id = authorId, command.Name });
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { Error = exception.Message });
    }
});

// Create Quote
app.MapPost("/api/quotes", async (
    CreateQuoteCommand command,
    CreateQuoteHandler handler,
    CancellationToken cancellationToken) =>
{
    try
    {
        var quoteId = await handler.Handle(command, cancellationToken);

        return Results.Created(
            $"/api/quotes/{quoteId}",
            new { Id = quoteId, command.Text, command.AuthorId });
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { Error = exception.Message });
    }
});
// Get Quote By Id
app.MapGet("/api/quotes/{id:int}", async (
    int id,                                     //{id:int} — accepts an integer quote ID from the URL.
    GetQuoteByIdHandler handler,
    CancellationToken cancellationToken) =>
{
    var quote = await handler.Handle(        //- handler.Handle() — executes the read operation.
        new GetQuoteByIdQuery(id),           //GetQuoteByIdQuery(id) — creates the query request.
        cancellationToken);

    return quote is null
        ? Results.NotFound()            //- Results.NotFound() — returns HTTP 404 if the quote doesn't exist.
        : Results.Ok(quote);              //- Results.Ok(quote) — returns HTTP 200 with the quote data if found.    
});
// Get Author Summary
app.MapGet("/api/authors/{id:int}/summary", async (
    int id,
    GetAuthorSummaryHandler handler,               
    CancellationToken cancellationToken) =>
{
    var summary = await handler.Handle(
        new GetAuthorSummaryQuery(id),
        cancellationToken);

    return summary is null
        ? Results.NotFound()
        : Results.Ok(summary);
});

// Get Author Summary using Dapper
app.MapGet("/api/authors/{id:int}/summary/dapper", async (
    int id,
    GetAuthorSummaryDapperHandler handler,
    CancellationToken cancellationToken) =>
{
    var summary = await handler.Handle(
        new GetAuthorSummaryDapperQuery(id),
        cancellationToken);

    return summary is null
        ? Results.NotFound()
        : Results.Ok(summary);
});


// Temporary EF Core vs Dapper benchmark
app.MapGet("/api/benchmark/author-summary/{id:int}", async (
    int id,
    GetAuthorSummaryHandler efHandler,
    GetAuthorSummaryDapperHandler dapperHandler,
    CancellationToken cancellationToken) =>
{
    const int warmupIterations = 10;
    const int iterations = 100;

    var query = new GetAuthorSummaryQuery(id);
    var dapperQuery = new GetAuthorSummaryDapperQuery(id);

    // Warm-up both implementations
    for (var i = 0; i < warmupIterations; i++)
    {
        await efHandler.Handle(query, cancellationToken);
        await dapperHandler.Handle(dapperQuery, cancellationToken);
    }

    // Measure EF Core
    var efStopwatch = Stopwatch.StartNew();

    for (var i = 0; i < iterations; i++)
    {
        await efHandler.Handle(query, cancellationToken);
    }

    efStopwatch.Stop();

    // Measure Dapper
    var dapperStopwatch = Stopwatch.StartNew();

    for (var i = 0; i < iterations; i++)
    {
        await dapperHandler.Handle(dapperQuery, cancellationToken);
    }

    dapperStopwatch.Stop();

    return Results.Ok(new
    {
        AuthorId = id,
        WarmupIterations = warmupIterations,
        MeasuredIterations = iterations,

        EfCoreTotalMs = efStopwatch.Elapsed.TotalMilliseconds,
        EfCoreAverageMs = efStopwatch.Elapsed.TotalMilliseconds / iterations,

        DapperTotalMs = dapperStopwatch.Elapsed.TotalMilliseconds,
        DapperAverageMs = dapperStopwatch.Elapsed.TotalMilliseconds / iterations
    });
});


app.Run();

public partial class Program
{
}
