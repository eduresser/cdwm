namespace Cdwm.Core.Settings;

public interface IFileSystem
{
    // Null when the file does not exist.
    byte[]? ReadAllBytes(string path);

    // Creates the directory if needed and flushes to disk before returning.
    void WriteAllBytes(string path, byte[] bytes);

    // Atomically moves source over destination.
    void Replace(string source, string destination);

    void Copy(string source, string destination);
}

public sealed class PhysicalFileSystem : IFileSystem
{
    public static PhysicalFileSystem Instance { get; } = new();

    public byte[]? ReadAllBytes(string path)
    {
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    public void WriteAllBytes(string path, byte[] bytes)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    public void Replace(string source, string destination) => File.Move(source, destination, overwrite: true);

    public void Copy(string source, string destination) => File.Copy(source, destination, overwrite: true);
}
