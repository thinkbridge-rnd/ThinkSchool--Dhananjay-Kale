
using Microsoft.EntityFrameworkCore;
using SlowEndpoint.Api.Data;
using SlowEndpoint.Api.Models;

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
            var authorRows = await context.Database
                .SqlQueryRaw<AuthorLatestQuoteDto>(
                    """
                    SELECT
                        a.Id AS AuthorId,
                        a.Name AS AuthorName,
                        q.Id AS LatestQuoteId,
                        q.Text AS LatestQuoteText,
                        q.CreatedAt AS LatestQuoteCreatedAt
                    FROM Authors AS a
                    LEFT JOIN Quotes AS q
                        ON q.Id = (
                            SELECT q2.Id
                            FROM Quotes AS q2
                            WHERE q2.AuthorId = a.Id
                            ORDER BY q2.CreatedAt DESC
                            LIMIT 1
                        )
                    ORDER BY a.Id;
                    """)
                .ToListAsync(cancellationToken);

            var authors = authorRows.Select(author => new
            {
                Id = author.AuthorId,
                Name = author.AuthorName,

                LatestQuote = author.LatestQuoteId == null
                    ? null
                    : new
                    {
                        Id = author.LatestQuoteId,
                        Text = author.LatestQuoteText,
                        CreatedAt = author.LatestQuoteCreatedAt
                    }
            }).ToList();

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
                Authors = authors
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

                async Task<List<string>> ReadPlanAsync(string sql)
                {
                    await using var command = connection.CreateCommand();

                    command.CommandText = $"EXPLAIN QUERY PLAN {sql}";

                    var details = new List<string>();

                    await using var reader =
                        await command.ExecuteReaderAsync(cancellationToken);

                    while (await reader.ReadAsync(cancellationToken))
                    {
                        details.Add(reader.GetString(3));
                    }

                    return details;
                }

                var optimizedLatestQuotePlan = await ReadPlanAsync(
                    """
                    SELECT
                        a.Id AS AuthorId,
                        a.Name AS AuthorName,
                        q.Id AS LatestQuoteId,
                        q.Text AS LatestQuoteText,
                        q.CreatedAt AS LatestQuoteCreatedAt
                    FROM Authors AS a
                    LEFT JOIN Quotes AS q
                        ON q.Id = (
                            SELECT q2.Id
                            FROM Quotes AS q2
                            WHERE q2.AuthorId = a.Id
                            ORDER BY q2.CreatedAt DESC
                            LIMIT 1
                        )
                    ORDER BY a.Id;
                    """);

                var recentQuotesPlan = await ReadPlanAsync(
                    """
                    SELECT COUNT(*)
                    FROM Quotes
                    WHERE CreatedAt >= datetime('now', '-30 days');
                    """);

                return Results.Ok(new
                {
                    OptimizedLatestQuoteQueryPlan = optimizedLatestQuotePlan,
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
