using System.ComponentModel.DataAnnotations;

namespace QuotesApi.BackgroundJobs;

/// <summary>Settings from the "BackgroundJobs" configuration section. They can change at runtime.</summary>
public sealed class BackgroundJobOptions
{
    public const string SectionName = "BackgroundJobs";

    /// <summary>
    /// Retry-After value sent when the background queue cannot accept a job. It has no default:
    /// a value lost in a reload must fail validation, so that the last valid one is kept.
    /// </summary>
    [Range(1, 3600)]
    public int RetryAfterSeconds { get; init; }
}
