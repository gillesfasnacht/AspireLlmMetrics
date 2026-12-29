using System.Text.Json;
using AspireLlmMetrics.Messaging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace AspireLlmMetrics.Worker;

public sealed class MessageProcessor(IWorkMessageHandler handler, ILogger<MessageProcessor> logger)
{
    public async Task HandleAsync(IChannel channel, BasicDeliverEventArgs delivery, CancellationToken stoppingToken)
    {
        try
        {
            // Deserialize before returning: RabbitMQ owns the delivery buffer.
            var message = JsonSerializer.Deserialize<WorkMessage>(delivery.Body.Span);
            if (message is null || message.Id == Guid.Empty || string.IsNullOrWhiteSpace(message.Content))
                throw new JsonException("Invalid work message.");

            await handler.HandleAsync(message, stoppingToken);
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Closing the channel requeues unacknowledged deliveries on shutdown.
        }
        catch (JsonException exception)
        {
            logger.LogWarning(exception, "Invalid message {MessageId}; moving it to the dead-letter queue.", delivery.BasicProperties.MessageId);
            await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, stoppingToken);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Processing failed for {MessageId}; retrying up to the queue delivery limit.", delivery.BasicProperties.MessageId);
            // RabbitMQ 4.3: basic.reject counts a failed delivery; basic.nack does not.
            await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: true, stoppingToken);
        }
    }
}
