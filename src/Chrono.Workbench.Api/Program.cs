using Chrono.Workbench.Api;
using Chrono.Workbench.Persistence;
using Chrono.Workbench.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddProblemDetails();
builder.Services.AddDataProtection();
builder.Services.AddSingleton(services => WorkbenchDatabase.CreateDataSource(
    services.GetRequiredService<IConfiguration>().GetConnectionString("workbench")));
builder.Services.AddHostedService<ImportPublisher>();

var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();
var group = app.MapGroup("/api/v1");
group.MapHealthChecks("/health");
group.MapImports();
group.MapSheets();
group.MapHistory();
group.MapFormulas();
group.MapStatuses();
app.Run();

public partial class Program;
