using Chrono.Workbench.Persistence;
using Chrono.Workbench.ServiceDefaults;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateApplicationBuilder(args);
builder.AddServiceDefaults();
using var host = builder.Build();
await host.StartAsync();

var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
await using var database = WorkbenchDatabase.CreateDataSource(builder.Configuration.GetConnectionString("workbench"));
await WorkbenchSchema.ApplyAsync(database, lifetime.ApplicationStopping);
await host.StopAsync();
