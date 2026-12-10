
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using QuotesApi.Data;

namespace QuotesApi.SqlServerMigrations;

public sealed class SqlServerDesignTimeFactory
    : IDesignTimeDbContextFactory<ApplicationDbContext>
{
    public ApplicationDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(
                "Server=localhost;Database=QuotesDesignTime;User Id=sa;Password=DesignTime_Password123!;TrustServerCertificate=True",
                sql => sql.MigrationsAssembly("QuotesApi.SqlServerMigrations"))
            .Options;

        return new ApplicationDbContext(options);
    }
}
