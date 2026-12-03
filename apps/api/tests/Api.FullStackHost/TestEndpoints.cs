using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace Api.FullStackHost;

/// <summary>
/// The fakes' own pages, before the application's pipeline, under <c>/e2e</c>, which the application never answers:
/// <list type="bullet">
/// <item><c>GET /e2e/emails?to=</c>: the emails sent to the address, the latest first, with their subject and text.</item>
/// <item><c>GET /e2e/checkouts/{session}</c>: the fake's checkout page, with a Pay button.</item>
/// <item><c>POST /e2e/checkouts/{session}</c>: pays, sends the signed event of the payment to the application's webhook, as Stripe does,
/// and goes back to the order's address of success.</item>
/// </list>
/// </summary>
internal sealed class TestEndpoints(CapturingEmailChannel email, FakeBillingProvider billing, IHttpClientFactory clients, TimeProvider time)
    : IStartupFilter
{
    private const string Checkouts = "/e2e/checkouts/";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Map("/e2e", branch => branch.Run(AnswerAsync));
        next(app);
    };

    private async Task AnswerAsync(HttpContext context)
    {
        var path = context.Request.PathBase.Add(context.Request.Path).Value ?? string.Empty;
        if (path == "/e2e/emails" && HttpMethods.IsGet(context.Request.Method))
        {
            var to = context.Request.Query["to"].ToString();
            var sent = email.Sent.Where(message => string.Equals(message.To, to, StringComparison.OrdinalIgnoreCase))
                .Reverse()
                .Select(message => new { message.To, message.Subject, message.Text });
            await context.Response.WriteAsJsonAsync(sent);
            return;
        }

        if (path.StartsWith(Checkouts, StringComparison.Ordinal) && billing.CheckoutOf(path[Checkouts.Length..]) is { } order)
        {
            if (HttpMethods.IsGet(context.Request.Method))
            {
                context.Response.ContentType = "text/html; charset=utf-8";
                await context.Response.WriteAsync(
                    $"""
                    <!doctype html><html lang="en"><title>Checkout</title>
                    <main><h1>Pay for {WebUtility.HtmlEncode(order.PlanName)}</h1>
                    <form method="post"><button type="submit">Pay</button></form></main></html>
                    """);
                return;
            }

            if (HttpMethods.IsPost(context.Request.Method))
            {
                await PayAsync(order);
                context.Response.Redirect(order.SuccessUrl.ToString());
                return;
            }
        }

        context.Response.StatusCode = StatusCodes.Status404NotFound;
    }

    private async Task PayAsync(Billing.Application.Provider.CheckoutOrder order)
    {
        var subscriptionId = billing.Pay(order, time.GetUtcNow());
        using var webhook = new HttpRequestMessage(HttpMethod.Post, $"http://localhost:{FullStackApp.Port}/v1/public/billing/webhook")
        {
            Content = new StringContent(
                FakeBillingProvider.Body($"evt_{Guid.NewGuid():N}", "checkout.session.completed", subscriptionId),
                System.Text.Encoding.UTF8,
                "application/json"),
        };
        webhook.Headers.Add("Stripe-Signature", FakeBillingProvider.Signature);
        using var answer = await clients.CreateClient(nameof(TestEndpoints)).SendAsync(webhook);
        answer.EnsureSuccessStatusCode();
    }
}
