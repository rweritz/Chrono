namespace Aion.Verify.Execution;

public interface IHostEnvironment
{
    string? GetEnvironmentVariable(string name);
    string? FindExecutable(string commandName);
}

public sealed class SystemHostEnvironment : IHostEnvironment
{
    public string? GetEnvironmentVariable(string name) =>
        Environment.GetEnvironmentVariable(name);

    public string? FindExecutable(string commandName)
    {
        if (string.IsNullOrWhiteSpace(commandName))
            return null;

        if (Path.IsPathRooted(commandName))
            return File.Exists(commandName) ? commandName : null;

        var pathValue = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathValue))
            return null;

        var isWindows = OperatingSystem.IsWindows();
        var extensions = isWindows ? GetWindowsExtensions(commandName) : [""];

        foreach (var rawDir in pathValue.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var dir = rawDir.Trim().Trim('"');
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                continue;

            foreach (var ext in extensions)
            {
                var candidate = Path.Combine(dir, commandName + ext);
                if (File.Exists(candidate))
                    return candidate;
            }
        }

        return null;
    }

    private static string[] GetWindowsExtensions(string commandName)
    {
        if (Path.HasExtension(commandName))
            return [""];

        var pathExt = Environment.GetEnvironmentVariable("PATHEXT");
        if (string.IsNullOrWhiteSpace(pathExt))
            return [".exe", ".cmd", ".bat", ".com"];

        return pathExt
            .Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(e => e.Trim())
            .Where(e => e.Length > 0)
            .ToArray();
    }
}
