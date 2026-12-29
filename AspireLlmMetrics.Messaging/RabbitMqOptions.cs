namespace AspireLlmMetrics.Messaging;

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMQ";
    public string QueueName { get; set; } = "work-items";
    public int QuorumSize { get; set; } = 1;
    public ushort PrefetchCount { get; set; } = 10;
    public int DeliveryLimit { get; set; } = 5;
    public string DeadLetterQueueName => $"{QueueName}.dead-letter";
}
