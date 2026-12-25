using Chrono.TimeSeries.Benchmark;
using BenchmarkDotNet.Running;

if (args is ["--adaptive-matrix", ..])
{
    ProfileMatrix.Run(args);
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
