using System.Reflection;
using System.Text;
using System.Text.Json;
using AspireLlmMetrics.Messaging;
using AspireLlmMetrics.Worker;
using Microsoft.Extensions.Logging.Abstractions;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Xunit;

namespace AspireLlmMetrics.Tests;

public sealed class MessageProcessorTests
{
    [Fact]
    public async Task Delivery_is_acknowledged_only_after_processing_completes()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var channel = DispatchProxy.Create<IChannel, RecordingChannel>();
        var processor = new MessageProcessor(new Handler(completion.Task), NullLogger<MessageProcessor>.Instance);
        var processing = processor.HandleAsync(channel, Delivery(), CancellationToken.None);
        Assert.Empty(((RecordingChannel)channel).Calls);
        completion.SetResult();
        await processing;
        var call = Assert.Single(((RecordingChannel)channel).Calls);
        Assert.Equal(nameof(IChannel.BasicAckAsync), call.Name);
        Assert.Equal(42UL, call.Arguments[0]);
        Assert.Equal(false, call.Arguments[1]);
    }

    [Fact]
    public async Task Failed_processing_uses_reject_so_RabbitMQ_43_counts_the_failure()
    {
        var channel = DispatchProxy.Create<IChannel, RecordingChannel>();
        var processor = new MessageProcessor(new Handler(Task.FromException(new InvalidOperationException("Processing failed"))),
            NullLogger<MessageProcessor>.Instance);
        await processor.HandleAsync(channel, Delivery(), CancellationToken.None);
        var call = Assert.Single(((RecordingChannel)channel).Calls);
        Assert.Equal(nameof(IChannel.BasicRejectAsync), call.Name);
        Assert.Equal(true, call.Arguments[1]);
    }

    [Fact]
    public async Task Malformed_message_is_dead_lettered_without_processing()
    {
        var channel = DispatchProxy.Create<IChannel, RecordingChannel>();
        var handler = new Handler(Task.CompletedTask);
        var processor = new MessageProcessor(handler, NullLogger<MessageProcessor>.Instance);
        await processor.HandleAsync(channel, Delivery("not-json"), CancellationToken.None);
        Assert.False(handler.Called);
        var call = Assert.Single(((RecordingChannel)channel).Calls);
        Assert.Equal(nameof(IChannel.BasicRejectAsync), call.Name);
        Assert.Equal(false, call.Arguments[1]);
    }

    [Fact]
    public async Task Shutdown_leaves_delivery_unacknowledged_for_broker_redelivery()
    {
        var channel = DispatchProxy.Create<IChannel, RecordingChannel>();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var processor = new MessageProcessor(new Handler(Task.FromCanceled(cancellation.Token)),
            NullLogger<MessageProcessor>.Instance);
        await processor.HandleAsync(channel, Delivery(), cancellation.Token);
        Assert.Empty(((RecordingChannel)channel).Calls);
    }

    private static BasicDeliverEventArgs Delivery(string? payload = null) => new(
        "test-consumer", 42, false, "", "work-items", new BasicProperties(),
        payload is null ? JsonSerializer.SerializeToUtf8Bytes(new WorkMessage(Guid.NewGuid(), "Work", DateTimeOffset.UtcNow))
            : Encoding.UTF8.GetBytes(payload), CancellationToken.None);

    private sealed class Handler(Task completion) : IWorkMessageHandler
    {
        public bool Called { get; private set; }
        public Task HandleAsync(WorkMessage message, CancellationToken cancellationToken)
        {
            Called = true;
            return completion;
        }
    }

    public class RecordingChannel : DispatchProxy
    {
        public List<(string Name, object?[] Arguments)> Calls { get; } = [];
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name is not (nameof(IChannel.BasicAckAsync) or nameof(IChannel.BasicRejectAsync)))
                throw new NotSupportedException(targetMethod?.Name);
            Calls.Add((targetMethod.Name, args!));
            return ValueTask.CompletedTask;
        }
    }
}
