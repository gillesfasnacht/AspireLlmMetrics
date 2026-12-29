namespace AspireLlmMetrics.Messaging;

public sealed record WorkMessage(Guid Id, string Content, DateTimeOffset CreatedAt);

public interface IMessagePublisher
{
    Task PublishAsync(WorkMessage message, CancellationToken cancellationToken);
}

public interface IWorkMessageHandler
{
    Task HandleAsync(WorkMessage message, CancellationToken cancellationToken);
}
