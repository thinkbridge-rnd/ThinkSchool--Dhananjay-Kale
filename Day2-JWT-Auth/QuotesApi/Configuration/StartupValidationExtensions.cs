using Microsoft.Extensions.Options;

namespace QuotesApi.Configuration;

public static class StartupValidationExtensions
{
    /// <summary>
    /// Runs every ValidateOnStart check now. The host itself runs them only when it starts,
    /// which is after Program has migrated and seeded the database.
    /// </summary>
    public static void ValidateStartupOptions(this WebApplication app) =>
        app.Services.GetRequiredService<IStartupValidator>().Validate();
}
