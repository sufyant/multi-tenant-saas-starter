using Billing.Application.Provider;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Notifications.Application.Email;

namespace Api.FullStackHost;

/// <summary>
/// The application as Program composes it, in Production, in one role (<c>web</c> or <c>worker</c>), with sign-up and billing on. Clerk's
/// development instance signs the tokens and answers the Backend API; Stripe and the email service are the host's fakes, the same instances
/// in both roles. Only the web serves the paths of TestEndpoints.
/// </summary>
internal sealed class FullStackApp(
    Database database, HostSettings settings, string role, CapturingEmailChannel email, FakeBillingProvider billing)
    : WebApplicationFactory<Program>
{
    public const int Port = 8080;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var web = settings.WebAppUrl.GetLeftPart(UriPartial.Authority);
        builder.UseEnvironment(Environments.Production);
        builder.UseSetting("Host:Role", role);
        builder.UseSetting("ConnectionStrings:Database", database.ApplicationConnectionString);
        builder.UseSetting("Host:Authentication:Issuer", settings.Issuer.ToString().TrimEnd('/'));
        builder.UseSetting("Host:Authentication:AuthorizedParties:0", web);
        builder.UseSetting("ControlPlane:Clerk:SecretKey", settings.SecretKey);
        builder.UseSetting("ControlPlane:SystemAdmins:RootEmails:0", "admin@example.invalid");
        // An email carries only https links (EmailTemplate), so the invitation's link names the web's origin with https. The journey opens its
        // path and query on the web's own origin.
        builder.UseSetting("ControlPlane:Invitations:AcceptUrl", $"{new UriBuilder(web) { Scheme = Uri.UriSchemeHttps, Port = settings.WebAppUrl.Port }.Uri.GetLeftPart(UriPartial.Authority)}/invitations/accept");
        builder.UseSetting("ControlPlane:SignUp:Enabled", "true");
        builder.UseSetting("Billing:Payments:Enabled", "true");
        builder.UseSetting("Billing:Payments:WebUrl", $"{web}/");
        builder.UseSetting("Billing:Stripe:SecretKey", "sk_test_full_stack_unused");
        builder.UseSetting("Billing:Stripe:WebhookSecret", "whsec_full_stack_unused");
        builder.UseSetting("Notifications:Links:WebUrl", "https://app.example.invalid/");
        builder.UseSetting("Notifications:Links:PlatformUrl", "https://platform.example.invalid/");
        builder.UseSetting("Notifications:Resend:ApiKey", "re_full_stack_unused");
        builder.UseSetting("Notifications:Resend:FromAddress", "no-reply@example.invalid");

        // The journeys keep no file, so the file store is never called; its settings are required all the same.
        builder.UseSetting("Host:Storage:Endpoint", "http://storage.example.invalid/");
        builder.UseSetting("Host:Storage:Bucket", "starter-full-stack");
        builder.UseSetting("Host:Storage:AccessKeyId", "unused");
        builder.UseSetting("Host:Storage:SecretAccessKey", "unused");

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(email);
            services.AddSingleton(billing);
            services.Replace(ServiceDescriptor.Singleton<IEmailChannel>(email));
            services.Replace(ServiceDescriptor.Singleton<IBillingProvider>(billing));
            if (role == "web")
            {
                services.AddHttpClient(nameof(TestEndpoints));
                services.AddTransient<IStartupFilter, TestEndpoints>();
            }
        });
    }
}
