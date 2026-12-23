namespace HEngine.Architecture.Tests;

internal static class RepositoryProjects
{
    public static IEnumerable<string> Enumerate(string repoRoot) =>
        Directory.EnumerateFiles(repoRoot, "*.csproj", SearchOption.AllDirectories)
            .Where(path => !Path.GetRelativePath(repoRoot, path)
                .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Any(IsOutsideSourceTree));

    private static bool IsOutsideSourceTree(string segment) =>
        segment is "bin" or "obj" || segment.StartsWith('.');
}
