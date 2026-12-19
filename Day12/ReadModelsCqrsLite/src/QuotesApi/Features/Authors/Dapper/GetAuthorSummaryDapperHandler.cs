
using Dapper;
using Microsoft.Data.SqlClient;
using QuotesApi.Features.Authors.Models;

namespace QuotesApi.Features.Authors.Dapper;

public record GetAuthorSummaryDapperQuery(int Id);

public class GetAuthorSummaryDapperHandler
{
    private readonly string _connectionString;

    public GetAuthorSummaryDapperHandler(
        IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString(
            "DefaultConnection")
            ?? throw new InvalidOperationException(
                "DefaultConnection is not configured.");
    }

    public async Task<AuthorSummaryDto?> Handle(
        GetAuthorSummaryDapperQuery query,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT
                a.Id,
                a.Name,
                COUNT(q.Id) AS QuoteCount,
                latest.Text AS MostRecentQuote,
                latest.CreatedAtUtc AS MostRecentQuoteCreatedAtUtc
            FROM Authors AS a
            LEFT JOIN Quotes AS q
                ON q.AuthorId = a.Id
            OUTER APPLY
            (
                SELECT TOP (1)
                    q2.Text,
                    q2.CreatedAtUtc
                FROM Quotes AS q2
                WHERE q2.AuthorId = a.Id
                ORDER BY q2.CreatedAtUtc DESC, q2.Id DESC
            ) AS latest
            WHERE a.Id = @Id
            GROUP BY
                a.Id,
                a.Name,
                latest.Text,
                latest.CreatedAtUtc;
            """;

        await using var connection =
            new SqlConnection(_connectionString);

        var command = new CommandDefinition(
            sql,
            new { query.Id },
            cancellationToken: cancellationToken);

        return await connection.QuerySingleOrDefaultAsync<AuthorSummaryDto>(
            command);
    }
}
