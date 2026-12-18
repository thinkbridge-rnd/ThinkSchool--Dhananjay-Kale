
using QueryTranslationProjections.Data;
using QueryTranslationProjections.Demonstrations;

var environment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
                  ?? "Development";

var isDevelopment = environment.Equals(
    "Development",
    StringComparison.OrdinalIgnoreCase);

var connectionString = "Data Source=query-translation.db";

var options = DatabaseConfiguration.CreateOptions(
    connectionString,
    isDevelopment);

await using var context = new AppDbContext(options);

await DatabaseInitializer.InitializeAsync(context);

Console.WriteLine("==========================================");
Console.WriteLine(" EF CORE QUERY TRANSLATION DEMONSTRATION");
Console.WriteLine("==========================================");

await EntityQueryDemo.RunAsync(context);

await ProjectionDemo.RunAsync(context);

await ClientEvaluationDemo.RunAsync(context);

Console.WriteLine("\nAll demonstrations completed.");
