using Aion.PostgreSQL.Benchmark;
using BenchmarkDotNet.Running;

if (args is ["--verify"])
{
    await BenchmarkVerification.RunAsync();
    return;
}

var switcher = BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly);
switcher.Run(args.Length == 0 ? ["--filter", "*"] : args);
