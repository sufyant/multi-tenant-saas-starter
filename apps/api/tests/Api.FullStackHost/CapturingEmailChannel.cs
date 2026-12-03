using System.Collections.Concurrent;
using Notifications.Application.Email;

namespace Api.FullStackHost;

/// <summary>The email service: each email the application sends is kept, and a journey reads it at <c>/e2e/emails</c>.</summary>
internal sealed class CapturingEmailChannel : IEmailChannel
{
    public ConcurrentQueue<EmailMessage> Sent { get; } = [];

    public Task SendAsync(EmailMessage email, CancellationToken cancellationToken)
    {
        Sent.Enqueue(email);
        return Task.CompletedTask;
    }
}
