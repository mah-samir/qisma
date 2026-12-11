// Runs the whole app locally with one command (`dotnet run --project src/Qisma.AppHost`):
// Postgres in a container, the API, and the Angular dev server, with the Aspire dashboard for logs and traces.
var builder = DistributedApplication.CreateBuilder(args);

var postgres = builder.AddPostgres("postgres")
    .WithDataVolume("qisma-postgres")
    .WithLifetime(ContainerLifetime.Persistent);
var database = postgres.AddDatabase("qisma");

var api = builder.AddDotnetProject("api", "../Qisma.Api/Qisma.Api.csproj")
    .WithReference(database)
    .WaitFor(database)
    .WithHttpHealthCheck("/health/ready");

builder.AddJavaScriptApp("client", "../../client", "start")
    .WithReference(api)
    .WaitFor(api)
    .WithHttpEndpoint(port: 4200, env: "PORT")
    .WithExternalHttpEndpoints();

builder.Build().Run();
