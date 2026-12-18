using CollectionsApi.DependencyInjection;
using CollectionsApi.Endpoints;

var builder = WebApplication.CreateBuilder(args);

// Composition root: the only place where abstractions are mapped to implementations.
builder.Services.AddCollectionServices(builder.Configuration);

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

await app.ApplyDatabaseMigrationsAsync();

app.MapCollectionEndpoints();

app.Run();

// Exposes the entry point to WebApplicationFactory in the test project.
public partial class Program;
