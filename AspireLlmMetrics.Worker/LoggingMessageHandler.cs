using AspireLlmMetrics.Messaging;

namespace AspireLlmMetrics.Worker;

// Replace this sample handler with the application's business processing.
// Delivery is at least once: durable side effects must be idempotent using message.Id.
public sealed class LoggingMessageHandler(ILogger<LoggingMessageHandler> logger) : IWorkMessageHandler
{
    public Task HandleAsync(WorkMessage message, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        logger.LogInformation("Processed message {MessageId} ({Length} characters), created at {CreatedAt}.",
            message.Id, message.Content.Length, message.CreatedAt);

        return Task.CompletedTask;
    }
}
