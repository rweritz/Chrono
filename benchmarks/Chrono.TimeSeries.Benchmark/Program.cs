using System.Diagnostics;
using BenchmarkDotNet.Running;
using Chrono.TimeSeries.Benchmark;

// Run each layout/backend in a fresh process so peak RSS is independent.
if (args is ["--storage-memory", var layout, var backend])
{
    var workload = new SlotStorageBenchmarks
    {
        Data = Enum.Parse<SlotStorageBenchmarks.Layout>(layout),
        Storage = Enum.Parse<SlotStorageBenchmarks.Backend>(backend)
    };
    workload.Setup();
    var series = new object[32];
    var baseline = GC.GetTotalMemory(true);
    for (var i = 0; i < series.Length; i++)
        series[i] = workload.Build();
    var retained = GC.GetTotalMemory(true) - baseline;
    using var process = Process.GetCurrentProcess();
    Console.WriteLine($"{layout} {backend} {retained / series.Length} B/series {process.PeakWorkingSet64} B peak RSS");
    GC.KeepAlive(series);
    GC.KeepAlive(workload);
    return;
}

var switcher = BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly);

if (args.Length == 0)
{
    switcher.RunAll();
}
else
{
    switcher.Run(args);
}
