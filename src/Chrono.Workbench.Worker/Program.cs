using Chrono.Workbench.Persistence;
using Chrono.Workbench.ServiceDefaults;
using Npgsql;

namespace Chrono.Workbench.Worker;

public static class WorkerHost
{
    public static Task Main(string[] args) => Build(args).RunAsync();

    public static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        if (string.IsNullOrEmpty(builder.Configuration["urls"]))
            builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.AddServiceDefaults();
        builder.Services.AddSingleton(_ => WorkbenchDatabase.CreateDataSource(
            builder.Configuration.GetConnectionString("workbench")));
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<WorkerProgress>();
        builder.Services.AddDatabaseReadiness<NpgsqlDataSource>()
            .AddCheck<WorkerProgress>("scheduler");
        builder.Services.AddSingleton<CalculationRunner>();
        builder.Services.AddHostedService<CalculationWorker>();

        var app = builder.Build();
        app.MapServiceHealth();
        return app;
    }
}
