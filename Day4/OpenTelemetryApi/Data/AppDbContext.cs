using Microsoft.EntityFrameworkCore;
using OpenTelemetryApi.Models;

namespace OpenTelemetryApi.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : DbContext(options)
{
    public DbSet<RecommendationItem> Recommendations => Set<RecommendationItem>();
}
