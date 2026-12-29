using AspireLlmMetrics.Messaging;
using RabbitMQ.Client.Exceptions;

namespace AspireLlmMetrics.Producer;

public sealed record PublishMessageRequest(string Content, Guid? MessageId = null);

public static class MessageEndpoints
{
    public static async Task<IResult> PublishAsync(PublishMessageRequest request, IMessagePublisher publisher,
        ILoggerFactory loggerFactory, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Content) || request.Content.Length > 16_384 || request.MessageId == Guid.Empty)
            return Results.BadRequest(new { error = "Content must contain 1 to 16384 characters and MessageId must not be empty." });

        var message = new WorkMessage(request.MessageId ?? Guid.NewGuid(), request.Content, DateTimeOffset.UtcNow);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            await publisher.PublishAsync(message, timeout.Token);
            // Only acknowledge acceptance after the broker's publisher confirm.
            return Results.Accepted(value: new { message.Id, status = "queued" });
        }
        catch (Exception exception) when (exception is RabbitMQClientException or IOException
            || exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            loggerFactory.CreateLogger("MessagePublisher").LogWarning(exception, "Publish was not confirmed for {MessageId}.", message.Id);
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "RabbitMQ did not confirm publication.",
                detail: $"Delivery is uncertain. If retrying, reuse message ID {message.Id} and handle duplicates in the consumer.");
        }
    }
}
