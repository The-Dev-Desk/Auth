using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

var builder = DistributedApplication.CreateBuilder(args);

var sqlPassword = builder.AddParameter("sql-password", secret: true);
var server = builder.AddSqlServer("sql", password: sqlPassword, port: 14334)
    .WithImage("mssql/server", "2022-latest")
    .WithImageRegistry("mcr.microsoft.com")
    .WithImageSHA256("aa8b3d8c1fcfbc2613c30c9f47df4cdb83cca7d1af3793809be23d9268dc8aff")
    .WithDataVolume();

var database = server.AddDatabase("Identity", "Identity");

var migration = builder.AddDockerfile("identity-migrate", @"..\..", @"infra\Dockerfile.migrate")
    .WithEnvironment("IDENTITY_MIGRATION_CONNECTION", database)
    .WaitFor(database);

builder.AddDotnetProject("identity-api", @"..\Identity.Api\Identity.Api.csproj")
    .WithReference(database)
    .WaitForCompletion(migration);

var worker = builder.AddDotnetProject("identity-worker", @"..\Identity.Worker\Identity.Worker.csproj")
    .WithReference(database)
    .WaitForCompletion(migration);

if (builder.Environment.IsDevelopment())
{
    worker.WithEnvironment("DOTNET_ENVIRONMENT", "Development");
}

if (builder.Configuration.GetValue<bool>("AppHost:ProviderLogsEnabled"))
{
    var providerConnection = builder.Configuration.GetConnectionString("IdentityProviderLogs");
    if (string.IsNullOrWhiteSpace(providerConnection))
    {
        throw new InvalidOperationException("ConnectionStrings:IdentityProviderLogs is required for provider-log ingestion.");
    }

    var providerDatabase = builder.AddConnectionString("IdentityProviderLogs");
    worker.WithReference(providerDatabase, connectionName: "IdentityProviderLogs")
        .WithEnvironment("Worker__ProviderLogsEnabled", "true");
}
else
{
    worker.WithEnvironment("Worker__ProviderLogsEnabled", "false");
}

builder.Build().Run();
