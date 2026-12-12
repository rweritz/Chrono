using Chrono.Workbench.Persistence;
using Chrono.Workbench.ServiceDefaults;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateApplicationBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddSingleton(_ => WorkbenchDatabase.CreateDataSource(
    builder.Configuration.GetConnectionString("workbench")));
builder.Services.AddSingleton<CalculationRunner>();
builder.Services.AddHostedService<CalculationWorker>();
await builder.Build().RunAsync();
