using QuotesApi.Models;

namespace QuotesApi.Abstractions.Messaging;

/// <summary>
/// Hands out pending outbox messages to relays. A claim is a lease: only its holder can
/// change the message, and when it expires another relay can claim the message again.
/// </summary>
public interface IOutboxStore
{
    /// <summary>
    /// Claims up to <paramref name="maxMessages"/> messages that are due, unpublished and
    /// not claimed by anyone else, oldest first. The lease must be longer than it takes to
    /// publish all of them. The result can be empty while other relays are claiming.
    /// </summary>
    Task<IReadOnlyList<OutboxMessage>> ClaimAsync(
        int maxMessages, TimeSpan lease, CancellationToken cancellationToken);

    /// <summary>
    /// Marks a claimed message as published. Returns false, and changes nothing, when
    /// <paramref name="lockId"/> is not the current claim.
    /// </summary>
    Task<bool> MarkPublishedAsync(long id, Guid lockId, CancellationToken cancellationToken);

    /// <summary>
    /// Releases a claimed message after a failed attempt, counts the attempt and makes the
    /// message due again after <paramref name="delay"/>. Returns false, and changes nothing,
    /// when <paramref name="lockId"/> is not the current claim.
    /// </summary>
    Task<bool> RescheduleAsync(long id, Guid lockId, TimeSpan delay, CancellationToken cancellationToken);
}
