using RabbitMQ.Client;

namespace AspireLlmMetrics.Messaging;

public static class RabbitMqTopology
{
    public static async Task DeclareAsync(IChannel channel, RabbitMqOptions options, CancellationToken cancellationToken)
    {
        await channel.QueueDeclareAsync(options.DeadLetterQueueName, durable: true, exclusive: false,
            autoDelete: false, arguments: new Dictionary<string, object?>
            {
                ["x-queue-type"] = "quorum",
                ["x-quorum-initial-group-size"] = options.QuorumSize
            }, cancellationToken: cancellationToken);

        await channel.QueueDeclareAsync(options.QueueName, durable: true, exclusive: false,
            autoDelete: false, arguments: CreateQueueArguments(options), cancellationToken: cancellationToken);
    }

    public static Dictionary<string, object?> CreateQueueArguments(RabbitMqOptions options) => new()
    {
        ["x-queue-type"] = "quorum",
        ["x-quorum-initial-group-size"] = options.QuorumSize,
        ["x-delivery-limit"] = options.DeliveryLimit,
        ["x-dead-letter-exchange"] = "",
        ["x-dead-letter-routing-key"] = options.DeadLetterQueueName,
        ["x-dead-letter-strategy"] = "at-least-once",
        ["x-overflow"] = "reject-publish"
    };
}
