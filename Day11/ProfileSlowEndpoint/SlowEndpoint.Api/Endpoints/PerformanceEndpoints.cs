
using Microsoft.EntityFrameworkCore;
using SlowEndpoint.Api.Data;

namespace SlowEndpoint.Api.Endpoints;

public static class PerformanceEndpoints
{
    public static IEndpointRouteBuilder MapPerformanceEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/performance/slow", async (
            PerformanceDbContext context,
            CancellationToken cancellationToken) =>
        {
            // Query 1: Retrieve all authors.
            var authors = await context.Authors
                .AsNoTracking()
                .OrderBy(author => author.Id)
                .ToListAsync(cancellationToken);

            var results = new List<object>();

            // N+1: One additional database query per author.
            foreach (var author in authors)
            {
                var latestQuote = await context.Quotes
                    .AsNoTracking()
                    .Where(quote => quote.AuthorId == author.Id)
                    .OrderByDescending(quote => quote.CreatedAt)
                    .Select(quote => new
                    {
                        quote.Id,
                        quote.Text,
                        quote.CreatedAt
                    })
                    .FirstOrDefaultAsync(cancellationToken);

                results.Add(new
                {
                    author.Id,
                    author.Name,
                    LatestQuote = latestQuote
                });
            }

            // Missing-index query: CreatedAt has no index.
            var cutoff = DateTime.UtcNow.AddDays(-30);

            var recentQuoteCount = await context.Quotes
                .AsNoTracking()
                .CountAsync(
                    quote => quote.CreatedAt >= cutoff,
                    cancellationToken);

            return Results.Ok(new
            {
                TotalAuthors = authors.Count,
                RecentQuoteCount = recentQuoteCount,
                Authors = results
            });
        });
        app.MapGet("/api/performance/query-plan", async (
            PerformanceDbContext context,
            CancellationToken cancellationToken) =>
        {
            await context.Database.OpenConnectionAsync(cancellationToken);

            try
            {
                var connection = context.Database.GetDbConnection();

                async Task<List<string>> ReadPlanAsync(
                    string sql,
                    string parameterName,
                    object parameterValue)
                {
                    await using var command = connection.CreateCommand();

                    command.CommandText = $"EXPLAIN QUERY PLAN {sql}";

                    var parameter = command.CreateParameter();
                    parameter.ParameterName = parameterName;
                    parameter.Value = parameterValue;
                    command.Parameters.Add(parameter);

                    var details = new List<string>();

                    await using var reader =
                        await command.ExecuteReaderAsync(cancellationToken);

                    while (await reader.ReadAsync(cancellationToken))
                    {
                        details.Add(reader.GetString(3));
                    }

                    return details;
                }

                var latestQuotePlan = await ReadPlanAsync(
                    """
                    SELECT "q"."Id", "q"."Text", "q"."CreatedAt"
                    FROM "Quotes" AS "q"
                    WHERE "q"."AuthorId" = @authorId
                    ORDER BY "q"."CreatedAt" DESC
                    LIMIT 1;
                    """,
                    "@authorId",
                    1);

                var cutoff = DateTime.UtcNow.AddDays(-30);

                var recentQuotesPlan = await ReadPlanAsync(
                    """
                    SELECT COUNT(*)
                    FROM "Quotes"
                    WHERE "CreatedAt" >= @cutoff;
                    """,
                    "@cutoff",
                    cutoff);

                return Results.Ok(new
                {
                    LatestQuoteQueryPlan = latestQuotePlan,
                    RecentQuotesCountQueryPlan = recentQuotesPlan
                });
            }
            finally
            {
                await context.Database.CloseConnectionAsync();
            }
        });

        return app;
    }
}
