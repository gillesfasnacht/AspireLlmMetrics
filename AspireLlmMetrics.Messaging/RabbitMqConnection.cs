using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace AspireLlmMetrics.Messaging;

public sealed class RabbitMqConnection(
    IConfiguration configuration,
    IOptions<RabbitMqOptions> options,
    IHostEnvironment environment,
    ILogger<RabbitMqConnection> logger) : IHostedService, IAsyncDisposable
{
    private IConnection? _connection;
    public bool IsOpen => _connection?.IsOpen == true;
    public IConnection Connection => _connection ?? throw new InvalidOperationException("RabbitMQ is not connected.");

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // Aspire injects one connection string per broker; all endpoints are retained for recovery.
        var uris = Enumerable.Range(1, options.Value.QuorumSize)
            .Select(index => configuration.GetConnectionString($"rabbitmq-{index}")
                ?? throw new InvalidOperationException($"ConnectionStrings:rabbitmq-{index} is missing."))
            .Select(value => new Uri(value)).ToArray();

        var factory = new ConnectionFactory
        {
            Uri = uris[0],
            AutomaticRecoveryEnabled = true,
            TopologyRecoveryEnabled = true,
            NetworkRecoveryInterval = TimeSpan.FromSeconds(3),
            RequestedHeartbeat = TimeSpan.FromSeconds(15),
            ClientProvidedName = environment.ApplicationName
        };
        var endpoints = uris.Select(uri => new ConnectionFactory { Uri = uri }.Endpoint).ToArray();

        using var startupTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        startupTimeout.CancelAfter(TimeSpan.FromMinutes(2));

        while (true)
        {
            try
            {
                _connection = await factory.CreateConnectionAsync(endpoints, startupTimeout.Token);
                break;
            }
            catch (BrokerUnreachableException) when (!startupTimeout.IsCancellationRequested)
            {
                logger.LogWarning("RabbitMQ is not available yet; retrying in 3 seconds.");
                await Task.Delay(TimeSpan.FromSeconds(3), startupTimeout.Token);
            }
        }

        await using var channel = await _connection.CreateChannelAsync(cancellationToken: startupTimeout.Token);
        await RabbitMqTopology.DeclareAsync(channel, options.Value, startupTimeout.Token);
        logger.LogInformation("RabbitMQ ready: {Queue}, quorum size {QuorumSize}, {EndpointCount} endpoints.",
            options.Value.QueueName, options.Value.QuorumSize, endpoints.Length);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_connection?.IsOpen == true)
            await _connection.CloseAsync(cancellationToken: cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null) await _connection.DisposeAsync();
    }
}
