using System.Text;

namespace HelveticRolls.Core.Data;

/// <summary>返回可直接传给 ReadText 的路径。目录枚举仅一层，文件枚举递归；目录不存在时返回空序列。</summary>
public interface IDataFileProvider
{
    bool FileExists(string path);
    IEnumerable<string> Directories(string directory);
    IEnumerable<string> Files(string directory);
    string ReadText(string path);
}

public sealed class PhysicalFileProvider : IDataFileProvider
{
    public bool FileExists(string path) => File.Exists(path);
    public IEnumerable<string> Directories(string directory) => Directory.Exists(directory)
        ? Directory.EnumerateDirectories(directory) : [];
    public IEnumerable<string> Files(string directory) => Directory.Exists(directory)
        ? Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories) : [];
    public string ReadText(string path) => File.ReadAllText(path, Encoding.UTF8);
}

public sealed class InMemoryFileProvider : IDataFileProvider
{
    private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);

    public InMemoryFileProvider(IEnumerable<KeyValuePair<string, string>> files)
    {
        foreach (var (path, text) in files)
            _files.Add(path.Replace('\\', '/'), text);
    }

    public bool FileExists(string path) => _files.ContainsKey(path.Replace('\\', '/'));
    public string ReadText(string path) => _files[path.Replace('\\', '/')];

    public IEnumerable<string> Files(string directory)
    {
        string prefix = directory.Replace('\\', '/').TrimEnd('/') + "/";
        return _files.Keys.Where(path => path.StartsWith(prefix, StringComparison.Ordinal));
    }

    public IEnumerable<string> Directories(string directory)
    {
        string prefix = directory.Replace('\\', '/').TrimEnd('/') + "/";
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string path in Files(directory))
        {
            int end = path.IndexOf('/', prefix.Length);
            if (end >= 0 && seen.Add(path[..end])) yield return path[..end];
        }
    }
}
