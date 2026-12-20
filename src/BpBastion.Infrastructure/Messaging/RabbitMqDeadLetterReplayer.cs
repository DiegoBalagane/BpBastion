using BpBastion.Application.Messaging;
using BpBastion.Domain.Common;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace BpBastion.Infrastructure.Messaging;

/// <summary>
/// Replays poison messages over plain AMQP (the RabbitMQ.Client that MassTransit already brings), so it needs no
/// management plugin and no extra credentials. Per message: read from <c>&lt;queue&gt;_error</c> without auto-ack,
/// publish to the original queue through the default exchange with publisher confirms and mandatory routing, and only
/// then ack. A crash between publish and ack duplicates a message; the consumer inbox drops the duplicate by message id.
/// MassTransit's fault and redelivery headers are removed, otherwise the redelivery filter would see an exhausted
/// redelivery count and fault the message again at once.
/// </summary>
internal sealed class RabbitMqDeadLetterReplayer(MessagingOptions options) : IDeadLetterReplayer
{
    private const ushort NotFoundReplyCode = 404;

    public async Task<Result<DeadLetterReplayResult>> ReplayAsync(string queue, int maxMessages, CancellationToken cancellationToken)
    {
        if (!QueueNames.Replayable.Contains(queue, StringComparer.Ordinal))
        {
            return DeadLetterErrors.UnknownQueue;
        }

        if (maxMessages is < 1 or > DeadLetterErrors.MaxMessagesLimit)
        {
            return DeadLetterErrors.InvalidCount;
        }

        var errorQueue = queue + QueueNames.ErrorSuffix;
        var rabbit = options.RabbitMq;
        var factory = new ConnectionFactory
        {
            HostName = rabbit.Host,
            Port = rabbit.Port,
            VirtualHost = rabbit.VirtualHost,
            UserName = rabbit.Username,
            Password = rabbit.Password,
            ClientProvidedName = "bpbastion-dlq-replay",
        };

        try
        {
            await using var connection = await factory.CreateConnectionAsync(cancellationToken);

            // Never create queues: a passive declare fails (and closes its channel) when a queue is missing.
            await using (var probe = await connection.CreateChannelAsync(cancellationToken: cancellationToken))
            {
                try
                {
                    await probe.QueueDeclarePassiveAsync(errorQueue, cancellationToken);
                    await probe.QueueDeclarePassiveAsync(queue, cancellationToken);
                }
                catch (OperationInterruptedException e) when (e.ShutdownReason?.ReplyCode == NotFoundReplyCode)
                {
                    return DeadLetterErrors.QueueNotFound;
                }
            }

            var channelOptions = new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true);
            await using var channel = await connection.CreateChannelAsync(channelOptions, cancellationToken);

            var ids = new List<Guid>();
            var moved = 0;
            while (moved < maxMessages)
            {
                var message = await channel.BasicGetAsync(errorQueue, autoAck: false, cancellationToken);
                if (message is null)
                {
                    break;
                }

                try
                {
                    // Scheduled redelivery gives the broker message a new id; the original one is what the inbox and the audit know.
                    var messageId = OriginalMessageId(message.BasicProperties) ?? message.BasicProperties.MessageId;
                    var properties = new BasicProperties(message.BasicProperties)
                    {
                        Headers = CleanHeaders(message.BasicProperties.Headers),
                        MessageId = messageId,
                    };
                    await channel.BasicPublishAsync(
                        exchange: string.Empty,
                        routingKey: queue,
                        mandatory: true,
                        basicProperties: properties,
                        body: message.Body,
                        cancellationToken);
                }
                catch
                {
                    // Not re-delivered: leave it in the error queue (the channel may already be gone; the broker requeues then).
                    await TryNackAsync(channel, message.DeliveryTag);
                    throw;
                }

                await channel.BasicAckAsync(message.DeliveryTag, multiple: false, cancellationToken);
                moved++;
                if (Guid.TryParse(OriginalMessageId(message.BasicProperties) ?? message.BasicProperties.MessageId, out var id))
                {
                    ids.Add(id);
                }
            }

            var remaining = (await channel.QueueDeclarePassiveAsync(errorQueue, cancellationToken)).MessageCount;
            return new DeadLetterReplayResult(queue, errorQueue, moved, remaining, ids);
        }
        catch (Exception e) when (e is BrokerUnreachableException or AlreadyClosedException or PublishException
            or OperationInterruptedException or System.Net.Sockets.SocketException or IOException)
        {
            // Type name only: broker host names and addresses can appear in the exception text.
            throw new MessageBrokerUnavailableException($"The message broker rejected or dropped the request ({e.GetType().Name}).");
        }
    }

    private static Dictionary<string, object?>? CleanHeaders(IDictionary<string, object?>? headers)
    {
        if (headers is null)
        {
            return null;
        }

        var clean = new Dictionary<string, object?>(headers.Count);
        foreach (var (key, value) in headers)
        {
            var transient = key.StartsWith("MT-Fault-", StringComparison.Ordinal)
                || key.StartsWith("MT-Quartz-", StringComparison.Ordinal)
                || key.StartsWith("x-", StringComparison.Ordinal)
                || key.Equals("MT-Scheduling-TokenId", StringComparison.Ordinal)
                || key.Equals("MT-Reason", StringComparison.Ordinal)
                || key.Equals("MT-Redelivery-Count", StringComparison.Ordinal);
            if (!transient)
            {
                clean[key] = value;
            }
        }

        return clean;
    }

    private static string? OriginalMessageId(IReadOnlyBasicProperties properties)
    {
        if (properties.Headers is null || !properties.Headers.TryGetValue("MT-OriginalMessageId", out var value))
        {
            return null;
        }

        return value switch
        {
            byte[] bytes => System.Text.Encoding.UTF8.GetString(bytes),
            string text => text,
            _ => null,
        };
    }

    private static async Task TryNackAsync(IChannel channel, ulong deliveryTag)
    {
        try
        {
            await channel.BasicNackAsync(deliveryTag, multiple: false, requeue: true, CancellationToken.None);
        }
        catch (Exception e) when (e is AlreadyClosedException or OperationInterruptedException or IOException)
        {
            // The channel is closed: RabbitMQ requeues unacknowledged messages on its own.
        }
    }
}
