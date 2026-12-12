namespace OpenTelemetryApi.Models;

public sealed class RecommendationItem
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int Score { get; set; }
}
