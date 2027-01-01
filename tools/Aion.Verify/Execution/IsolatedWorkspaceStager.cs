namespace Aion.Verify.Execution;

/// <summary>
/// Stages a clean, isolated Core workspace (excluding build and mutation tool output directories)
/// and provides best-effort cleanup for disposable staging directories.
/// </summary>
public static class IsolatedWorkspaceStager
{
    private static readonly string[] _stagedRootFiles =
    [
        "Directory.Build.props",
        "Directory.Packages.props",
        "global.json",
        ".editorconfig",
        "README.md",
        "nuget.config",
        "NuGet.Config"
    ];

    private static readonly string[] _stagedDirectories =
    [
        ".config",
        "src/Aion",
        "src/Aion.Assertions",
        "tests/Aion.Test",
        "tests/Shared",
        "verification/vectors"
    ];

    private static readonly HashSet<string> _excludedDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin",
        "obj",
        ".mutato",
        "TestResults",
        "StrykerOutput",
        "artifacts",
        ".git"
    };

    private static readonly string[] _buildOutputDirectoryNames =
    [
        "bin",
        "obj",
        "TestResults",
        "StrykerOutput",
        ".mutato"
    ];

    public static void StageCoreWorkspace(string repoRoot, string workspaceDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceDir);

        Directory.CreateDirectory(workspaceDir);

        foreach (var file in _stagedRootFiles)
        {
            var source = Path.Combine(repoRoot, file);
            if (File.Exists(source))
                File.Copy(source, Path.Combine(workspaceDir, file), overwrite: true);
        }

        foreach (var relativeDir in _stagedDirectories)
        {
            var sourceDir = Path.Combine(repoRoot, relativeDir.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(sourceDir))
                continue;

            var destinationDir = Path.Combine(workspaceDir, relativeDir.Replace('/', Path.DirectorySeparatorChar));
            CopyDirectoryFiltered(sourceDir, destinationDir);
        }
    }

    public static void CleanBuildOutputs(string workspaceDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceDir);

        foreach (var relativeDir in _stagedDirectories)
        {
            var root = Path.Combine(workspaceDir, relativeDir.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(root))
                continue;

            foreach (var dirName in _buildOutputDirectoryNames)
                TryDeleteDirectory(Path.Combine(root, dirName));
        }
    }

    public static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Best-effort cleanup of disposable staging directory; never mask verification results.
        }
    }

    private static void CopyDirectoryFiltered(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);

        foreach (var filePath in Directory.EnumerateFiles(sourceDir))
        {
            var fileName = Path.GetFileName(filePath);
            File.Copy(filePath, Path.Combine(destinationDir, fileName), overwrite: true);
        }

        foreach (var subDir in Directory.EnumerateDirectories(sourceDir))
        {
            var dirName = Path.GetFileName(subDir);
            if (_excludedDirectoryNames.Contains(dirName))
                continue;

            CopyDirectoryFiltered(subDir, Path.Combine(destinationDir, dirName));
        }
    }
}
