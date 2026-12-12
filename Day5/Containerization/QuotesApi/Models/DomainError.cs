namespace QuotesApi.Models;

/// <summary>A broken domain rule, tied to the field that caused it.</summary>
public sealed record DomainError(string Field, string Message);
