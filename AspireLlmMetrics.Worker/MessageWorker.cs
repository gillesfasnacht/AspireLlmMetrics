using AspireLlmMetrics.Messaging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace AspireLlmMetrics.Worker;

public sealed class MessageWorker(RabbitMqConnection connection, IOptions<RabbitMqOptions> options,
    MessageProcessor processor, ILogger<MessageWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await using var channel = await connection.Connection.CreateChannelAsync(cancellationToken: stoppingToken);
        await channel.BasicQosAsync(0, options.Value.PrefetchCount, global: false, stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);

        consumer.ReceivedAsync += (_, delivery) => processor.HandleAsync(channel, delivery, stoppingToken);
        await channel.BasicConsumeAsync(options.Value.QueueName, autoAck: false, consumer, stoppingToken);

        logger.LogInformation("Consuming {Queue} with manual acknowledgements.", options.Value.QueueName);

        try { await Task.Delay(Timeout.Infinite, stoppingToken); }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
