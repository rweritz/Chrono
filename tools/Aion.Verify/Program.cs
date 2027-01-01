namespace Aion.Verify;

public static class Program
{
    public static Task<int> Main(string[] args) =>
        VerifyApplication.CreateDefault().RunAsync(args, Console.Out, Console.Error);
}
