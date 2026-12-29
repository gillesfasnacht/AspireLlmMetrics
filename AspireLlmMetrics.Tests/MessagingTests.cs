using AspireLlmMetrics.Messaging;
using AspireLlmMetrics.Producer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AspireLlmMetrics.Tests;

public sealed class MessagingTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Invalid_content_does_not_publish(string? content)
    {
        var publisher = new TestPublisher();
        var result = await MessageEndpoints.PublishAsync(new PublishMessageRequest(content!), publisher,
            NullLoggerFactory.Instance, CancellationToken.None);
        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        Assert.Null(publisher.Message);
    }

    [Fact]
    public async Task Acceptance_waits_for_confirmation_and_preserves_caller_message_id()
    {
        var confirmation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var publisher = new TestPublisher { Confirmation = confirmation.Task };
        var id = Guid.NewGuid();
        var pending = MessageEndpoints.PublishAsync(new PublishMessageRequest("Work", id), publisher,
            NullLoggerFactory.Instance, CancellationToken.None);
        Assert.False(pending.IsCompleted);
        confirmation.SetResult();
        var result = await pending;
        Assert.Equal(202, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        Assert.Equal(id, publisher.Message!.Id);
    }

    [Fact]
    public async Task Unconfirmed_publish_returns_unavailable_instead_of_accepted()
    {
        var publisher = new TestPublisher { Confirmation = Task.FromException(new IOException("Disconnected")) };
        var result = await MessageEndpoints.PublishAsync(new PublishMessageRequest("Work"), publisher,
            NullLoggerFactory.Instance, CancellationToken.None);
        Assert.Equal(503, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task Oversized_message_is_rejected()
    {
        var publisher = new TestPublisher();
        var result = await MessageEndpoints.PublishAsync(new PublishMessageRequest(new string('x', 16_385)), publisher,
            NullLoggerFactory.Instance, CancellationToken.None);
        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        Assert.Null(publisher.Message);
    }

    private sealed class TestPublisher : IMessagePublisher
    {
        public WorkMessage? Message { get; private set; }
        public Task Confirmation { get; init; } = Task.CompletedTask;
        public Task PublishAsync(WorkMessage message, CancellationToken cancellationToken)
        {
            Message = message;
            return Confirmation;
        }
    }
}
