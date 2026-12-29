using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.Hosting;

namespace AspireLlmMetrics.AppHost.Messaging;

public static class MessagingResourceBuilderExtensions
{
    public static void AddMessagingPipeline(this IDistributedApplicationBuilder builder)
    {
        // Mode: "dev" or "production" (default is "dev" in development, "production" otherwise).
        var mode = (builder.Configuration["RabbitMQ:Mode"]
            ?? (builder.Environment.IsDevelopment() ? "dev" : "production")).ToLowerInvariant();
        var nodeCount = mode switch
        {
            "dev" => 1,
            "production" => 3,
            _ => throw new InvalidOperationException("RabbitMQ:Mode must be 'dev' or 'production'.")
        };

        // Add the RabbitMQ cluster parameters and credentials.
        var username = builder.AddParameter("rabbitmq-user", "messaging");
        var password = builder.AddParameter("rabbitmq-password", new GenerateParameterDefault
        {
            MinLength = 32, Special = false
        }, secret: true, persist: true);
        var cookie = builder.AddParameter("rabbitmq-erlang-cookie", new GenerateParameterDefault
        {
            MinLength = 48, Special = false
        }, secret: true, persist: true);

        // Add the producer and worker services that will use the RabbitMQ cluster.
        var producer = builder.AddDotnetProject("producer-api", "../AspireLlmMetrics.Producer/AspireLlmMetrics.Producer.csproj")
            .WithEnvironment("RabbitMQ__QuorumSize", nodeCount.ToString())
            .WithHttpHealthCheck("/health");
        var worker = builder.AddDotnetProject("message-worker", "../AspireLlmMetrics.Worker/AspireLlmMetrics.Worker.csproj")
            .WithEnvironment("RabbitMQ__QuorumSize", nodeCount.ToString());

        // Add a RabbitMQ broker for each node in the cluster.
        for (var index = 1; index <= nodeCount; index++)
        {
            var name = $"rabbitmq-{index}";
            var node = builder.AddRabbitMQ(name, username, password)
                .WithImageTag("4.3")
                .WithManagementPlugin()
                .WithDataVolume($"aspirellm-rabbitmq-{mode}-{index}")
                .WithContainerRuntimeArgs("--hostname", name)
                .WithEnvironment("RABBITMQ_NODENAME", $"rabbit@{name}")
                .WithEnvironment("RABBITMQ_ERLANG_COOKIE", cookie)
                .WithBindMount($"./config/rabbitmq/{mode}.conf", "/etc/rabbitmq/conf.d/20-cluster.conf", isReadOnly: true);

            // Start brokers concurrently: serial health waits can deadlock a persisted quorum cluster.
            // Services wait for every node so initial queue declaration includes the full replica set.
            producer.WithReference(node).WaitFor(node);
            worker.WithReference(node).WaitFor(node);
        }
    }
}
