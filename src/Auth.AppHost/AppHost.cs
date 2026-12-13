using Microsoft.Extensions.Configuration;

var builder = DistributedApplication.CreateBuilder(args);

var server = builder.AddSqlServer("sql")
    .WithImage("mssql/server", "2022-latest")
    .WithImageRegistry("mcr.microsoft.com")
    .WithImageSHA256("aa8b3d8c1fcfbc2613c30c9f47df4cdb83cca7d1af3793809be23d9268dc8aff")
    .WithDataVolume();

var database = server.AddDatabase("Auth", "auth");

var migration = builder.AddDockerfile("auth-migrate", @"..\..", @"infra\Dockerfile.migrate")
    .WithEnvironment("AUTH_MIGRATION_CONNECTION", database)
    .WaitFor(database);

builder.AddDotnetProject("auth-api", @"..\Auth.Api\Auth.Api.csproj")
    .WithReference(database)
    .WaitForCompletion(migration);

var worker = builder.AddDotnetProject("auth-worker", @"..\..\Auth.Worker\Auth.Worker.csproj")
    .WithReference(database)
    .WaitForCompletion(migration);

if (builder.Configuration.GetValue<bool>("AppHost:ProviderLogsEnabled"))
{
    var providerConnection = builder.Configuration.GetConnectionString("AuthProviderLogs");
    if (string.IsNullOrWhiteSpace(providerConnection))
    {
        throw new InvalidOperationException("ConnectionStrings:AuthProviderLogs is required for provider-log ingestion.");
    }

    var providerDatabase = builder.AddConnectionString("AuthProviderLogs");
    worker.WithReference(providerDatabase, connectionName: "AuthProviderLogs")
        .WithEnvironment("Worker__ProviderLogsEnabled", "true");
}
else
{
    worker.WithEnvironment("Worker__ProviderLogsEnabled", "false");
}

builder.Build().Run();
