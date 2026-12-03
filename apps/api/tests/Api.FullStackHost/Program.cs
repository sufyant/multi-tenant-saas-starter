namespace Api.FullStackHost;

// The API for the web's full-stack journeys (step 43, part 43c-full-stack; scripts/ci/test-e2e-full-stack.sh): the application as
// Program composes it, as a web host on port 8080 and a worker host in one process, as production runs them (W5), against a PostgreSQL that the deployment's steps set up.
// Clerk is the development instance of the page tests; Stripe and the email service are fakes (FakeBillingProvider, CapturingEmailChannel)
// that the journeys drive through the paths of TestEndpoints. It runs until the process is stopped.
//
// Inputs, from the environment: CLERK_PUBLISHABLE_KEY and CLERK_SECRET_KEY of the development instance, and WEB_APP_URL, the web app's
// origin. Run it from apps/api, with Docker:
//   CLERK_PUBLISHABLE_KEY=pk_test_... CLERK_SECRET_KEY=sk_test_... WEB_APP_URL=http://localhost:3000 \
//     dotnet run --project tests/Api.FullStackHost
internal static class Entry
{
    public static async Task Main()
    {
        // WebApplicationFactory finds the application's content root by the manifest beside this program, from the current folder.
        Directory.SetCurrentDirectory(AppContext.BaseDirectory);
        var publishableKey = Required("CLERK_PUBLISHABLE_KEY");
        var settings = new HostSettings(
            Issuer: ClerkIssuer.Of(publishableKey),
            SecretKey: Required("CLERK_SECRET_KEY"),
            WebAppUrl: new Uri(Required("WEB_APP_URL")));

        await using var database = new Database();
        await database.StartAsync();
        var email = new CapturingEmailChannel();
        var billing = new FakeBillingProvider();
        await using var worker = new FullStackApp(database, settings, "worker", email, billing);
        _ = worker.Services;
        await using var web = new FullStackApp(database, settings, "web", email, billing);
        web.UseKestrel(FullStackApp.Port);
        web.StartServer();
        Console.WriteLine($"The full-stack API listens on http://localhost:{FullStackApp.Port}.");

        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, args) =>
        {
            args.Cancel = true;
            stop.Cancel();
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => stop.Cancel();
        try
        {
            await Task.Delay(Timeout.Infinite, stop.Token);
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine("The full-stack API stops.");
        }
    }

    private static string Required(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : throw new InvalidOperationException($"Set {name}.");
}
