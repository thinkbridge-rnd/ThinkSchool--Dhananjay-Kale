
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace QueryTranslationProjections.Data;

public static class DatabaseConfiguration
{
    public static DbContextOptions<AppDbContext> CreateOptions(
        string connectionString,
        bool isDevelopment)
    {
        var optionsBuilder = new DbContextOptionsBuilder<AppDbContext>();

        optionsBuilder
            .UseSqlite(connectionString)
            .LogTo(Console.WriteLine, LogLevel.Information);

        if (isDevelopment)
        {
            optionsBuilder.EnableSensitiveDataLogging();
        }

        return optionsBuilder.Options;
    }
}
