namespace Cdwm.Core.Tests.Distribution;

internal static class RepoFiles
{
    private static readonly Lazy<string> RootPath = new(FindRoot);

    public static string Root => RootPath.Value;

    public static string PathOf(string relativePath) =>
        Path.Combine([Root, .. relativePath.Split('/')]);

    public static string ReadText(string relativePath) => File.ReadAllText(PathOf(relativePath));

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Cdwm.slnx")))
                return dir.FullName;
        }

        throw new InvalidOperationException(
            $"Cdwm.slnx not found in any parent of '{AppContext.BaseDirectory}'.");
    }
}
