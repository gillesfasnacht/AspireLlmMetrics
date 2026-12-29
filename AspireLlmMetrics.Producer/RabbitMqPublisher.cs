using System.Text.Json;
using AspireLlmMetrics.Messaging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace AspireLlmMetrics.Producer;

public sealed class RabbitMqPublisher(RabbitMqConnection connection, IOptions<RabbitMqOptions> options) : IMessagePublisher
{
    public async Task PublishAsync(WorkMessage message, CancellationToken cancellationToken)
    {
        // A channel per operation avoids sharing an AMQP channel across concurrent HTTP requests.
        await using var channel = await connection.Connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
            cancellationToken);

        var properties = new BasicProperties
        {
            Persistent = true,
            ContentType = "application/json",
            MessageId = message.Id.ToString(),
            Timestamp = new AmqpTimestamp(message.CreatedAt.ToUnixTimeSeconds())
        };

        await channel.BasicPublishAsync(exchange: "", routingKey: options.Value.QueueName, mandatory: true,
            basicProperties: properties, body: JsonSerializer.SerializeToUtf8Bytes(message), cancellationToken: cancellationToken);
    }
}
