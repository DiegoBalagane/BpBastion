using BpBastion.Domain.Common;

namespace BpBastion.Application.Messaging;

/// <summary>Stable error codes of the messaging administration (ADR 0005 taxonomy).</summary>
public static class DeadLetterErrors
{
    public const int DefaultMaxMessages = 50;

    public const int MaxMessagesLimit = 500;

    public static readonly Error UnknownQueue = Error.Validation(
        "messaging.unknown_queue",
        "The queue is not one of the replayable consumer queues.");

    public static readonly Error InvalidCount = Error.Validation(
        "messaging.invalid_count",
        $"The number of messages must be 1-{MaxMessagesLimit}.");

    public static readonly Error QueueNotFound = Error.NotFound(
        "messaging.queue_not_found",
        "The queue or its error queue does not exist on the broker.");
}

/// <summary>What one replay did. Ids only: message ids are Guids that identify an alert, never content.</summary>
/// <param name="Queue">The consumer queue the messages went back to.</param>
/// <param name="ErrorQueue">The <c>_error</c> queue they were taken from.</param>
/// <param name="Moved">How many messages were re-delivered.</param>
/// <param name="Remaining">Messages still in the error queue afterwards.</param>
/// <param name="MessageIds">Ids of the moved messages (those that carry a Guid message id).</param>
public sealed record DeadLetterReplayResult(
    string Queue,
    string ErrorQueue,
    int Moved,
    long Remaining,
    IReadOnlyList<Guid> MessageIds);

/// <summary>The broker could not be reached (down, wrong credentials, network).</summary>
public sealed class MessageBrokerUnavailableException : Exception
{
    public MessageBrokerUnavailableException()
    {
    }

    public MessageBrokerUnavailableException(string message)
        : base(message)
    {
    }

    public MessageBrokerUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Spec 5.5: move poison messages from a consumer queue's <c>_error</c> queue back to the queue they failed in.
/// </summary>
public interface IDeadLetterReplayer
{
    /// <param name="queue">Consumer queue name (not the <c>_error</c> name); must be on the allowlist.</param>
    /// <param name="maxMessages">Upper bound for this call, 1-<see cref="DeadLetterErrors.MaxMessagesLimit"/>.</param>
    /// <exception cref="MessageBrokerUnavailableException">The broker is unreachable.</exception>
    Task<Result<DeadLetterReplayResult>> ReplayAsync(string queue, int maxMessages, CancellationToken cancellationToken);
}
