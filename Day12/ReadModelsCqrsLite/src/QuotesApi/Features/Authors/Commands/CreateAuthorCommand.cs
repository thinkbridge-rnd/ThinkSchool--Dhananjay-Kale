using QuotesApi.Data;
using QuotesApi.Domain;

namespace QuotesApi.Features.Authors.Commands;

public record CreateAuthorCommand(string Name);

public class CreateAuthorHandler
{
    private readonly ApplicationDbContext _dbContext;

    public CreateAuthorHandler(ApplicationDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<int> Handle(
        CreateAuthorCommand command,
        CancellationToken cancellationToken)
    {
        var name = command.Name?.Trim();

        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Author name is required.");
        }

        if (name.Length > 100)
        {
            throw new ArgumentException(
                "Author name cannot exceed 100 characters.");
        }

        var author = new Author
        {
            Name = name
        };

        _dbContext.Authors.Add(author);

        await _dbContext.SaveChangesAsync(cancellationToken);

        return author.Id;
    }
}