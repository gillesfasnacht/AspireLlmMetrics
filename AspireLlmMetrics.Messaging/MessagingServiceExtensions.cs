using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace AspireLlmMetrics.Messaging;

public static class MessagingServiceExtensions
{
    public static TBuilder AddRabbitMqMessaging<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.Services.AddOptions<RabbitMqOptions>()
            .BindConfiguration(RabbitMqOptions.SectionName)
            .Validate(options => options.QuorumSize is 1 or 3, "RabbitMQ:QuorumSize must be 1 or 3.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.QueueName), "RabbitMQ:QueueName is required.")
            .Validate(options => options.PrefetchCount > 0 && options.DeliveryLimit > 0,
                "RabbitMQ prefetch and delivery limits must be positive.")
            .ValidateOnStart();
        builder.Services.AddSingleton<RabbitMqConnection>();
        builder.Services.AddHostedService(services => services.GetRequiredService<RabbitMqConnection>());
        builder.Services.AddHealthChecks().AddCheck<RabbitMqHealthCheck>("rabbitmq", tags: ["ready"]);

        return builder;
    }

    private sealed class RabbitMqHealthCheck(RabbitMqConnection connection) : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
            Task.FromResult(connection.IsOpen ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("RabbitMQ connection unavailable."));
    }
}
