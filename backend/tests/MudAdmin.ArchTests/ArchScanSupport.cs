using System.Collections.Concurrent;

namespace MudAdmin.ArchTests;

/// <summary>
/// 架构门禁共享支撑：仓库根定位、构建产物剪枝遍历、执行宿主清单与按根缓存的源码快照。
/// 快照在一次测试进程内不变，缓存安全；并行集合下经 ConcurrentDictionary + Lazy 保证线程安全。
/// </summary>
internal static class ArchScan
{
    /// <summary>执行宿主清单（Config 组曾因漏扫合并执行端 MudAdmin.Worker 漂移，宿主变化只改这里）</summary>
    public static readonly string[] ExecutionHosts =
    [
        "MudAdmin.Api", "MudAdmin.JobWorker", "MudAdmin.AiWorker", "MudAdmin.Worker"
    ];

    /// <summary>遍历时整树剪枝的目录名（不进入即不计 IO，先于文件枚举生效）</summary>
    private static readonly string[] PrunedDirectories =
    [
        "bin", "obj", "node_modules", ".git", "dist", "artifacts", "publish", ".turbo", ".vite"
    ];

    private static readonly ConcurrentDictionary<string, Lazy<IReadOnlyList<string>>> FileCache = new(StringComparer.Ordinal);

    private static readonly ConcurrentDictionary<string, Lazy<IReadOnlyList<SourceText>>> SnapshotCache = new(StringComparer.Ordinal);

    public static string BackendRoot { get; } = LocateBackendRoot();

    public static string RepositoryRoot { get; } = Path.GetDirectoryName(BackendRoot)!;

    public static string HostRoot(string host) => Path.Combine(BackendRoot, "hosts", host);

    public static bool IsBuildOutput(string path)
    {
        var normalized = path.Replace('\\', '/');
        return normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>root 下递归全部文件（剪枝后），带缓存；调用方按扩展名/内容自行过滤。</summary>
    public static IReadOnlyList<string> Files(string root)
        => FileCache.GetOrAdd(Path.GetFullPath(root), static key => new Lazy<IReadOnlyList<string>>(() =>
        {
            var files = new List<string>();
            CollectFiles(key, "*", files);
            return files;
        })).Value;

    /// <summary>root 下递归全部 .cs 文件的行快照，带缓存；同一根的多个 Fact 共享一次磁盘 IO。</summary>
    public static IReadOnlyList<SourceText> Snapshots(string root)
        => SnapshotCache.GetOrAdd(Path.GetFullPath(root), static key => new Lazy<IReadOnlyList<SourceText>>(() =>
        {
            var snapshots = new List<SourceText>();
            foreach (var file in Files(key))
            {
                if (file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                {
                    snapshots.Add(new SourceText(file, File.ReadAllLines(file)));
                }
            }

            return snapshots;
        })).Value;

    /// <summary>与 Files 相同的剪枝语义但不缓存，用于 BrandNaming 等自带扩展名过滤的定制遍历。</summary>
    public static IEnumerable<string> EnumerateFiles(string root, string pattern = "*")
    {
        var files = new List<string>();
        CollectFiles(Path.GetFullPath(root), pattern, files);
        return files;
    }

    private static void CollectFiles(string directory, string pattern, List<string> files)
    {
        var pending = new Stack<string>();
        pending.Push(directory);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (!TryEnumerate(current, out var subDirectories, out var localFiles))
            {
                continue;
            }

            foreach (var subDirectory in subDirectories)
            {
                if (!PrunedDirectories.Contains(Path.GetFileName(subDirectory), StringComparer.OrdinalIgnoreCase))
                {
                    pending.Push(subDirectory);
                }
            }

            foreach (var file in localFiles)
            {
                files.Add(file);
            }
        }
    }

    private static bool TryEnumerate(
        string directory,
        out IEnumerable<string> subDirectories,
        out IEnumerable<string> files)
    {
        try
        {
            subDirectories = Directory.EnumerateDirectories(directory);
            files = Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (DirectoryNotFoundException)
        {
        }

        subDirectories = [];
        files = [];
        return false;
    }

    /// <summary>bin/Debug/netX/ 向上定位 backend/（以 MudAdmin.slnx 为锚，目录深度变化不影响）。</summary>
    private static string LocateBackendRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "MudAdmin.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException($"未能从 {AppContext.BaseDirectory} 向上定位 backend/（MudAdmin.slnx）");
    }
}

/// <summary>单文件行快照（绝对路径 + 全部行）。</summary>
internal sealed record SourceText(string Path, string[] Lines);
