using System.Diagnostics;
using Npgsql;
using Tenancy;
using Testcontainers.PostgreSql;

namespace Api.FullStackHost;

/// <summary>
/// One PostgreSQL server, set up the way a deployment is: the bootstrap script creates the roles, and the migration step runs as
/// <c>dotnet Api.dll migrate</c> with the owner role (as Api.EndToEndTests' Database does).
/// </summary>
internal sealed class Database : IAsyncDisposable
{
    private const string Password = "full-stack-password";

    // The web host and the worker host each keep pools for requests and for Wolverine's listeners; together they pass PostgreSQL's
    // default of 100 connections (53300), as the integration tests' hosts do.
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "postgres-image")).Trim())
        .WithCommand("-c", "max_connections=500")
        .Build();

    public string ApplicationConnectionString => ConnectionStringFor(DatabaseRoles.Application);

    public async Task StartAsync()
    {
        await _container.StartAsync();
        await RunBootstrapAsync();
        await MigrateAsync();
        await PriceTheTeamPlanAsync();
    }

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();

    private string ConnectionStringFor(string role) =>
        new NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { Username = role, Password = Password }.ConnectionString;

    private async Task RunBootstrapAsync()
    {
        await _container.CopyAsync(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "bootstrap.sql")), "/tmp/bootstrap.sql");
        var result = await _container.ExecAsync(
        [
            "psql", "--username", "postgres", "--dbname", new NpgsqlConnectionStringBuilder(_container.GetConnectionString()).Database!,
            "-v", $"owner_password={Password}", "-v", $"application_password={Password}", "-v", "ON_ERROR_STOP=1",
            "--file", "/tmp/bootstrap.sql",
        ]);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"bootstrap.sql failed: {result.Stderr}");
        }
    }

    // The seeded plans cost nothing, and a free plan has no checkout (billing.plan_free), so Team gets the prices that a product's
    // system admin would give it: 12.00 a person a month, 120.00 a year. The hosts start after this, so no cache holds the old prices.
    private async Task PriceTheTeamPlanAsync()
    {
        await using var connection = new NpgsqlConnection(ConnectionStringFor(DatabaseRoles.Owner));
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "UPDATE control_plane.plans SET per_person_monthly = 1200, per_person_yearly = 12000 WHERE name = 'Team'", connection);
        if (await command.ExecuteNonQueryAsync() != 1)
        {
            throw new InvalidOperationException("The seeded plan Team was not found.");
        }
    }

    // The host is built into this project's output folder.
    private async Task MigrateAsync()
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add("Api.dll");
        start.ArgumentList.Add("migrate");
        start.Environment["ConnectionStrings__Migrations"] = ConnectionStringFor(DatabaseRoles.Owner);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("The migration step did not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"The migration failed: {await output}{await error}");
        }
    }
}
