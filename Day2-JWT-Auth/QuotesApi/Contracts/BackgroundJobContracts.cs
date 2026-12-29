namespace QuotesApi.Contracts;

/// <summary>A job that was accepted for background processing. It has not run yet.</summary>
public sealed record BackgroundJobAcceptedResponse(Guid JobId, string Status);
