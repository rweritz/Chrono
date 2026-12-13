var builder = DistributedApplication.CreateBuilder(args);

// The volume layout depends on the PostgreSQL major version. Upgrade the data before changing it.
var database = builder.AddPostgres("postgres")
    .WithImageTag("17")
    .WithDataVolume(builder.Configuration["Workbench:DataVolume"] ?? "chrono-workbench-data")
    .AddDatabase("workbench");

var migrations = builder.AddProject<Projects.Chrono_Workbench_Migrations>("migrations")
    .WithReference(database)
    .WaitFor(database);

var api = builder.AddProject<Projects.Chrono_Workbench_Api>("api")
    .WithReference(database)
    .WaitForCompletion(migrations)
    .WithHttpEndpoint()
    .WithHttpHealthCheck("/api/v1/health");

builder.AddProject<Projects.Chrono_Workbench_Worker>("worker")
    .WithReference(database)
    .WaitForCompletion(migrations)
    .WithHttpEndpoint()
    .WithHttpHealthCheck("/health");

var web = builder.AddJavaScriptApp("web", "../Chrono.Workbench.Web", "start")
    .WithEnvironment("API_URL", api.GetEndpoint("http"))
    .WithHttpEndpoint()
    .WithHttpHealthCheck("/")
    .WaitFor(api);

web.WithArgs("--", "--port", web.GetEndpoint("http").Property(EndpointProperty.TargetPort));

builder.Build().Run();
