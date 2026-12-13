using System.Text;
using Godot;
using HelveticRolls.Core.Data;

namespace HelveticRollsPixelDungeon.Bootstrap;

/// <summary>
/// 跨平台（桌面 + 安卓）双路数据读取器：
/// 1. res:// 内置基础包走 Godot DirAccess/FileAccess（兼容打包进 APK/PCK 的虚拟文件系统）；
/// 2. 外部 Mod 目录在桌面端由 user://mods 映射到用户数据目录，在安卓端优先映射到应用专属外部存储
///    （/storage/emulated/0/Android/data/&lt;包名&gt;/files/mods，无需 Root 即可通过文件管理器导入 Mod），再使用 System.IO.Directory 扫描。
/// </summary>
public sealed class GodotDataFileProvider : IDataFileProvider
{
    private const string ExternalFilesDirEnvVar = "HPD_EXTERNAL_FILES_DIR";

    public string BaseDataVirtualPath { get; }
    public string ModsVirtualPath { get; }
    public string GlobalizedModsPath { get; }

    public GodotDataFileProvider(string baseDataVirtualPath = "res://data/" + DataCategories.BaseNamespace,
        string modsVirtualPath = "user://" + DataCategories.Mods)
    {
        BaseDataVirtualPath = NormalizeVirtual(baseDataVirtualPath);
        ModsVirtualPath = NormalizeVirtual(modsVirtualPath);
        GlobalizedModsPath = ResolveModsRootPath(ModsVirtualPath);

        // 启动时自动确保外部 Mod 根目录存在，方便玩家直接复制 Mod 文件夹进来。
        try
        {
            if (!string.IsNullOrWhiteSpace(GlobalizedModsPath))
                Directory.CreateDirectory(GlobalizedModsPath);
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[Data] Failed to create external mods directory ({GlobalizedModsPath}): {ex.Message}");
        }
    }

    public bool FileExists(string path)
    {
        if (IsVirtualResPath(path))
            return Godot.FileAccess.FileExists(path);
        return TryResolveSafePhysicalPath(path, out string physical) && File.Exists(physical);
    }

    public IEnumerable<string> Directories(string directory)
    {
        if (IsVirtualResPath(directory))
            return EnumerateGodotDirectories(directory);

        if (!TryResolveSafePhysicalPath(directory, out string physical) || !Directory.Exists(physical))
            return [];

        return Directory.EnumerateDirectories(physical)
            .OrderBy(p => p, StringComparer.Ordinal);
    }

    public IEnumerable<string> Files(string directory)
    {
        if (IsVirtualResPath(directory))
            return EnumerateGodotFilesRecursive(directory);

        if (!TryResolveSafePhysicalPath(directory, out string physical) || !Directory.Exists(physical))
            return [];

        return Directory.EnumerateFiles(physical, "*", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal);
    }

    public string ReadText(string path)
    {
        if (IsVirtualResPath(path))
        {
            using var file = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read);
            if (file == null)
                throw new FileNotFoundException($"Failed to read built-in resource file: {path} (error: {Godot.FileAccess.GetOpenError()})");
            return file.GetAsText();
        }

        if (!TryResolveSafePhysicalPath(path, out string physical) || !File.Exists(physical))
            throw new FileNotFoundException($"Failed to read external mod file: {path}");
        return File.ReadAllText(physical, Encoding.UTF8);
    }

    private static bool IsVirtualResPath(string path) =>
        path.StartsWith("res://", StringComparison.OrdinalIgnoreCase);

    /// <summary>将虚拟路径或物理路径统一解析为物理文件系统路径；外部 Mod 虚拟前缀会重定向到当前平台的外部 Mod 根目录。</summary>
    /// <param name="path">待解析的路径（如 user://mods/...、user://... 或物理路径）。</param>
    /// <returns>对应的物理路径。</returns>
    public string ResolvePhysicalPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";

        string normalized = path.Replace('\\', '/');
        if (string.Equals(normalized.TrimEnd('/'), ModsVirtualPath, StringComparison.OrdinalIgnoreCase))
            return GlobalizedModsPath;

        string modsPrefix = ModsVirtualPath + "/";
        if (normalized.StartsWith(modsPrefix, StringComparison.OrdinalIgnoreCase))
        {
            string relative = normalized[modsPrefix.Length..];
            return Path.Combine(GlobalizedModsPath, relative.Replace('/', Path.DirectorySeparatorChar));
        }

        if (normalized.StartsWith("user://", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith("res://", StringComparison.OrdinalIgnoreCase))
            return ProjectSettings.GlobalizePath(path);

        return path;
    }

    /// <summary>解析当前平台外部 Mod 根目录：桌面沿用 user://mods，安卓优先使用原生层导出的应用专属外部存储目录。</summary>
    /// <param name="modsVirtualPath">虚拟 Mod 根路径。</param>
    /// <returns>外部 Mod 物理根目录。</returns>
    private static string ResolveModsRootPath(string modsVirtualPath)
    {
        if (!GamePlatform.IsAndroid)
            return ProjectSettings.GlobalizePath(modsVirtualPath);

        string? externalFilesDir = System.Environment.GetEnvironmentVariable(ExternalFilesDirEnvVar);
        if (!string.IsNullOrWhiteSpace(externalFilesDir))
            return Path.Combine(externalFilesDir, DataCategories.Mods);

        try
        {
            string userDir = ProjectSettings.GlobalizePath("user://").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(Path.GetFileName(userDir), "files", StringComparison.OrdinalIgnoreCase))
            {
                string? packageName = Path.GetFileName(Path.GetDirectoryName(userDir));
                if (!string.IsNullOrWhiteSpace(packageName) && packageName.Contains('.'))
                {
                    string candidate = Path.Combine("/storage/emulated/0/Android/data", packageName, "files", DataCategories.Mods);
                    Directory.CreateDirectory(candidate);
                    return candidate;
                }
            }
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[Data] Failed to resolve Android external mods fallback path: {ex.Message}");
        }

        return ProjectSettings.GlobalizePath(modsVirtualPath);
    }

    private bool TryResolveSafePhysicalPath(string path, out string resolved)
    {
        resolved = "";
        if (string.IsNullOrWhiteSpace(path)) return false;

        string candidate = ResolvePhysicalPath(path);

        try
        {
            string full = Path.GetFullPath(candidate);
            // 禁止通过 ".." 越界读取外部系统目录。若在 mods 根目录内（或全局化用户目录内）才允许访问。
            string modsRoot = Path.GetFullPath(GlobalizedModsPath);
            string userRoot = Path.GetFullPath(ProjectSettings.GlobalizePath("user://"));
            if (IsUnderRoot(full, modsRoot) || IsUnderRoot(full, userRoot))
            {
                resolved = full;
                return true;
            }
        }
        catch
        {
            return false;
        }
        return false;
    }

    private static bool IsUnderRoot(string candidateFullPath, string rootFullPath)
    {
        string normalizedRoot = rootFullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        return string.Equals(candidateFullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                   rootFullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                   StringComparison.OrdinalIgnoreCase)
            || candidateFullPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> EnumerateGodotDirectories(string virtualDir)
    {
        string normalized = NormalizeVirtual(virtualDir);
        using var dir = DirAccess.Open(normalized);
        if (dir == null) yield break;

        dir.ListDirBegin();
        while (true)
        {
            string entry = dir.GetNext();
            if (string.IsNullOrEmpty(entry)) break;
            if (entry is "." or "..") continue;
            if (dir.CurrentIsDir()) yield return $"{normalized}/{entry}";
        }
        dir.ListDirEnd();
    }

    private static List<string> EnumerateGodotFilesRecursive(string virtualDir)
    {
        var results = new List<string>();
        void Walk(string current)
        {
            using var dir = DirAccess.Open(current);
            if (dir == null) return;
            dir.ListDirBegin();
            var subDirs = new List<string>();
            while (true)
            {
                string entry = dir.GetNext();
                if (string.IsNullOrEmpty(entry)) break;
                if (entry is "." or "..") continue;
                string full = $"{current}/{entry}";
                if (dir.CurrentIsDir()) subDirs.Add(full);
                else results.Add(full);
            }
            dir.ListDirEnd();
            foreach (string sub in subDirs.OrderBy(s => s, StringComparer.Ordinal))
                Walk(sub);
        }

        Walk(NormalizeVirtual(virtualDir));
        results.Sort(StringComparer.Ordinal);
        return results;
    }

    private static string NormalizeVirtual(string path) => path.Replace('\\', '/').TrimEnd('/');
}
