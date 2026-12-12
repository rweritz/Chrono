using Chrono.Workbench.Persistence;
using Chrono.Workbench.ServiceDefaults;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateApplicationBuilder(args);
builder.AddServiceDefaults();

// Check connectivity at startup. Recalculation jobs are introduced with formula support.
await using var database = WorkbenchDatabase.CreateDataSource(builder.Configuration.GetConnectionString("workbench"));
await using (var probe = database.CreateCommand("SELECT 1"))
{
    await probe.ExecuteScalarAsync();
}

await builder.Build().RunAsync();
