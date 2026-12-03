using System.Collections.Concurrent;
using System.Text.Json;
using Billing.Application.Provider;

namespace Api.FullStackHost;

/// <summary>
/// Stripe, as the journeys need it (as Api.IntegrationTests' fake, section 9): a customer is <c>cus_</c> and the tenant's id, a subscription
/// <c>sub_</c> and the tenant's id. A checkout's page is the host's own page at <c>/e2e/checkouts/{session}</c>, where Pay makes the
/// subscription and sends the signed event of the payment. A move of the plan changes the subscription at once, and the sync that follows
/// reads it. A webhook's body is the fake's own JSON, and only <see cref="Signature"/> proves it.
/// </summary>
internal sealed class FakeBillingProvider : IBillingProvider
{
    public const string Signature = "t=1,v1=full-stack";

    private readonly ConcurrentDictionary<string, ProviderSubscription> _subscriptions = new();

    private readonly ConcurrentDictionary<string, CheckoutOrder> _checkouts = new();

    public static string CustomerOf(Guid tenantId) => $"cus_{tenantId:N}";

    public static string SubscriptionOf(Guid tenantId) => $"sub_{tenantId:N}";

    public static string SessionOf(Guid key) => $"cs_{key:N}";

    /// <summary>A webhook's body of the fake.</summary>
    public static string Body(string eventId, string type, string? subscriptionId) =>
        JsonSerializer.Serialize(new { id = eventId, type, subscriptionId }, JsonSerializerOptions.Web);

    /// <summary>The order of an open checkout page; none for a page the fake never made.</summary>
    public CheckoutOrder? CheckoutOf(string sessionId) => _checkouts.GetValueOrDefault(sessionId);

    /// <summary>Pays the order: its subscription, monthly or yearly, starts now and is paid for one period.</summary>
    public string Pay(CheckoutOrder order, DateTimeOffset now)
    {
        var subscriptionId = SubscriptionOf(order.TenantId);
        _subscriptions[subscriptionId] = new ProviderSubscription(
            order.CustomerId,
            subscriptionId,
            order.PlanId,
            order.Yearly,
            "Active",
            order.Yearly ? now.AddYears(1) : now.AddMonths(1),
            CancelAtPeriodEnd: false,
            People: order.PerPersonAmount > 0 ? order.People : null,
            BaseAmount: order.BaseAmount,
            PerPersonAmount: order.PerPersonAmount,
            LastPaidAt: now);
        return subscriptionId;
    }

    public Task<string> CreateCustomerAsync(Guid tenantId, string? email, CancellationToken cancellationToken) =>
        Task.FromResult(CustomerOf(tenantId));

    public Task SetCustomerEmailAsync(string customerId, string email, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<CheckoutPage> OpenCheckoutAsync(CheckoutOrder order, CancellationToken cancellationToken)
    {
        var sessionId = SessionOf(order.Key);
        _checkouts[sessionId] = order;
        return Task.FromResult(new CheckoutPage(sessionId, new Uri($"http://localhost:{FullStackApp.Port}/e2e/checkouts/{sessionId}")));
    }

    public Task ExpireOpenCheckoutsAsync(string customerId, Guid key, CancellationToken cancellationToken)
    {
        _checkouts.TryRemove(SessionOf(key), out _);
        return Task.CompletedTask;
    }

    public Task<PlanChangePreview> PreviewPlanChangeAsync(PlanChangeOrder order, DateTimeOffset proratedAt, CancellationToken cancellationToken) =>
        Task.FromResult(new PlanChangePreview(order.BaseAmount + (order.PerPersonAmount * order.People), proratedAt));

    public Task<bool> ChangePlanNowAsync(PlanChangeOrder order, DateTimeOffset proratedAt, CancellationToken cancellationToken)
    {
        Change(order.SubscriptionId, held => held with
        {
            PlanId = order.PlanId,
            Yearly = order.Yearly,
            CancelAtPeriodEnd = false,
            ScheduledPlanId = null,
            ScheduledYearly = null,
            BaseAmount = order.BaseAmount,
            PerPersonAmount = order.PerPersonAmount,
        });
        return Task.FromResult(true);
    }

    public Task SchedulePlanChangeAsync(PlanChangeOrder order, CancellationToken cancellationToken)
    {
        Change(order.SubscriptionId, held => held with { CancelAtPeriodEnd = false, ScheduledPlanId = order.PlanId, ScheduledYearly = order.Yearly });
        return Task.CompletedTask;
    }

    public Task UndoScheduledChangeAsync(string subscriptionId, CancellationToken cancellationToken)
    {
        Change(subscriptionId, held => held with { CancelAtPeriodEnd = false, ScheduledPlanId = null, ScheduledYearly = null });
        return Task.CompletedTask;
    }

    public Task SetCancelAtPeriodEndAsync(string subscriptionId, bool cancelAtPeriodEnd, CancellationToken cancellationToken)
    {
        Change(subscriptionId, held => held with { CancelAtPeriodEnd = cancelAtPeriodEnd, ScheduledPlanId = null, ScheduledYearly = null });
        return Task.CompletedTask;
    }

    public Task CancelSubscriptionAsync(string subscriptionId, CancellationToken cancellationToken)
    {
        Change(subscriptionId, held => held with { Status = "Canceled" });
        return Task.CompletedTask;
    }

    public Task SetSeatsAsync(string subscriptionId, int people, CancellationToken cancellationToken)
    {
        Change(subscriptionId, held => held.People is null ? held : held with { People = people });
        return Task.CompletedTask;
    }

    public Task MovePricesAsync(PlanChangeOrder order, CancellationToken cancellationToken)
    {
        Change(order.SubscriptionId, held => held with { BaseAmount = order.BaseAmount, PerPersonAmount = order.PerPersonAmount });
        return Task.CompletedTask;
    }

    public Task EndAndRefundAsync(string subscriptionId, CancellationToken cancellationToken) =>
        CancelSubscriptionAsync(subscriptionId, cancellationToken);

    public Task AddExtraAsync(ExtraCharge charge, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<Uri> OpenPortalAsync(string customerId, Uri returnUrl, CancellationToken cancellationToken) => Task.FromResult(returnUrl);

    public Uri CustomerPageOf(string customerId) => new($"https://dashboard.example/customers/{customerId}");

    public Task<ProviderSubscription?> FindSubscriptionAsync(string subscriptionId, CancellationToken cancellationToken) =>
        Task.FromResult(_subscriptions.GetValueOrDefault(subscriptionId));

    public ProviderEvent? ReadEvent(string body, string? signature)
    {
        if (signature != Signature)
        {
            return null;
        }

        var read = JsonSerializer.Deserialize<FakeEvent>(body, JsonSerializerOptions.Web)!;
        return new ProviderEvent(read.Id, read.Type, read.SubscriptionId);
    }

    private void Change(string subscriptionId, Func<ProviderSubscription, ProviderSubscription> change)
    {
        if (_subscriptions.TryGetValue(subscriptionId, out var held))
        {
            _subscriptions[subscriptionId] = change(held);
        }
    }

    private sealed record FakeEvent(string Id, string Type, string? SubscriptionId);
}
