using System.Diagnostics;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Sandbox;

/// <summary>
/// 本地进程沙箱（FR-C.2，<c>Ai:Sandbox:Provider=local</c>）：仅开发环境使用。
/// <para>
/// 隔离手段：一次性临时目录 + 独立进程 + 墙钟超时杀进程树 + 并发信号量 + 产物白名单收集。
/// <b>不</b>提供真正的网络隔离/资源限额：生产必须切换到 docker/remote provider（由部署签字拦截）。
/// </para>
/// </summary>
internal sealed partial class LocalCodeExecutionSandbox(
    IOptionsMonitor<AiSandboxOptions> options,
    ILogger<LocalCodeExecutionSandbox> logger) : ICodeExecutionSandbox, IDisposable
{
    /// <summary>单路输出字符上限（stdout/stderr 各自截断）。</summary>
    internal const int MaxOutputChars = 64_000;

    /// <summary>文本产物内联进 stdout 的单文件字符上限。</summary>
    internal const int MaxArtifactChars = 8_000;

    /// <summary>产物白名单扩展名（FR-C.3）。</summary>
    internal static readonly IReadOnlySet<string> ArtifactExtensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".png", ".jpg", ".jpeg", ".svg", ".pdf", ".csv", ".json", ".html"
        };

    /// <summary>可内联进 stdout 的文本产物扩展名（二进制只回文件名与大小）。</summary>
    internal static readonly IReadOnlySet<string> TextArtifactExtensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".csv", ".json", ".html", ".svg" };

    public IReadOnlyList<string> SupportedLanguages { get; } = ["python", "javascript"];

    private static int ClampConcurrencyLimit(IOptionsMonitor<AiSandboxOptions> source)
        => Math.Clamp(source.CurrentValue.MaxConcurrent, 1, 8);

    /// <summary>并发闸门：容量恒为允许上限（8），初始开放 <c>MaxConcurrent</c> 个槽位。</summary>
    private readonly SemaphoreSlim _concurrency = new(
        ClampConcurrencyLimit(options), 8);

    private readonly object _concurrencySync = new();

    private int _concurrencyLimit = ClampConcurrencyLimit(options);

    public Task InitializeAsync(CancellationToken ct = default)
    {
        ApplyConcurrency();
        return Task.CompletedTask;
    }

    public Task DestroyAsync(CancellationToken ct = default) => Task.CompletedTask;

    /// <inheritdoc />
    public async Task<AiCodeExecutionResult> ExecuteCodeAsync(
        string language, string script, int timeoutSeconds, CancellationToken ct = default)
    {
        var lang = language?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!SupportedLanguages.Contains(lang))
        {
            throw new ArgumentException($"不支持的语言：{language}（支持 {string.Join("/", SupportedLanguages)}）",
                nameof(language));
        }

        if (string.IsNullOrWhiteSpace(script))
        {
            throw new ArgumentException("执行脚本不能为空", nameof(script));
        }

        var settings = options.CurrentValue;
        var limit = Math.Clamp(timeoutSeconds, 1, Math.Max(1, settings.TimeoutSeconds));
        var runtime = ResolveRuntime(lang);
        if (runtime is null)
        {
            return new AiCodeExecutionResult(string.Empty,
                $"当前环境未安装 {lang} 运行时（python/node），无法执行代码", 127, 0, []);
        }

        ApplyConcurrency();
        await _concurrency.WaitAsync(ct).ConfigureAwait(false);
        var workDir = string.Empty;
        var stopwatch = Stopwatch.StartNew();
        try
        {
            workDir = CreateWorkDirectory();
            var fileName = WriteScript(workDir, lang, script);

            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = runtime,
                    Arguments = Quote(fileName),
                    WorkingDirectory = workDir,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    StandardOutputEncoding = System.Text.Encoding.UTF8,
                    StandardErrorEncoding = System.Text.Encoding.UTF8
                },
                EnableRaisingEvents = false
            };

            process.Start();
            var stdoutTask = ReadCappedAsync(process.StandardOutput, MaxOutputChars, ct);
            var stderrTask = ReadCappedAsync(process.StandardError, MaxOutputChars, ct);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(limit));
            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                KillProcessTree(process);
                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                Log.LogSandboxTimeout(logger, lang, limit);
                var timedOutStderr = await stderrTask.ConfigureAwait(false);
                return new AiCodeExecutionResult(await stdoutTask.ConfigureAwait(false),
                    string.Concat(timedOutStderr, Environment.NewLine,
                        $"执行超过 {limit} 秒被强制终止"),
                    124, stopwatch.ElapsedMilliseconds, []);
            }
            catch (OperationCanceledException)
            {
                KillProcessTree(process);
                throw;
            }

            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            var (stdoutWithArtifacts, artifacts) = CollectArtifacts(workDir, stdout);
            return new AiCodeExecutionResult(stdoutWithArtifacts, stderr, process.ExitCode,
                stopwatch.ElapsedMilliseconds, artifacts);
        }
        finally
        {
            _concurrency.Release();
            TryCleanup(workDir);
        }
    }

    /// <inheritdoc />
    public async Task<bool> HealthCheckAsync(CancellationToken ct = default)
    {
        foreach (var lang in SupportedLanguages)
        {
            var runtime = ResolveRuntime(lang);
            if (runtime is null)
            {
                continue;
            }

            try
            {
                using var process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = runtime,
                        Arguments = "--version",
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    }
                };
                process.Start();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                if (process.ExitCode == 0)
                {
                    return true;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // 单个运行时不可用不影响其余语言探测
            }
        }

        return false;
    }

    /// <summary>
    /// local provider 的并发上限由配置控制：信号量容量固定为 8，此处仅在配置上调时把开放槽位
    /// 补齐到 <c>MaxConcurrent</c>（每次进入前调用，避免相互踩踏）。下调配置需重建实例后生效——
    /// Singleton 场景即重启宿主进程，避免在途任务被强制排队时出现额外阻塞语义。
    /// </summary>
    private void ApplyConcurrency()
    {
        var limit = ClampConcurrencyLimit(options);
        lock (_concurrencySync)
        {
            while (_concurrencyLimit < limit && _concurrency.CurrentCount < limit)
            {
                _concurrency.Release();
                _concurrencyLimit++;
            }
        }
    }

    private static string? ResolveRuntime(string language)
        => language switch
        {
            "python" => FindCommand("python") ?? FindCommand("python3"),
            "javascript" => FindCommand("node"),
            _ => null
        };

    /// <summary>按 PATH 解析可执行名；Windows 需要带扩展名匹配 PATHEXT。</summary>
    private static string? FindCommand(string command)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
        {
            return File.Exists(command) ? command : null;
        }

        var extensions = OperatingSystem.IsWindows()
            ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT;.COM")
                .Split(';', StringSplitOptions.RemoveEmptyEntries)
            : [string.Empty];

        foreach (var directory in path.Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                continue;
            }

            foreach (var extension in extensions)
            {
                var candidate = Path.Combine(directory, command + extension);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private static string CreateWorkDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(),
            "mudadmin-sandbox-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static string WriteScript(string workDir, string language, string script)
    {
        var fileName = language == "python" ? "script.py" : "script.js";
        var path = Path.Combine(workDir, fileName);
        File.WriteAllText(path, script, System.Text.Encoding.UTF8);
        return path;
    }

    /// <summary>读取并封顶：超长截断并追加标记，避免单个产物拖爆上下文。</summary>
    private static async Task<string> ReadCappedAsync(StreamReader reader, int maxChars,
        CancellationToken ct)
    {
        var builder = new System.Text.StringBuilder();
        var buffer = new char[4096];
        while (builder.Length < maxChars && await reader.ReadAsync(buffer, ct).ConfigureAwait(false) > 0)
        {
            var remaining = maxChars - builder.Length;
            var toAppend = Math.Min(remaining, buffer.Length);
            builder.Append(buffer, 0, toAppend);
        }

        var truncated = builder.Length >= maxChars;
        return truncated
            ? string.Concat(builder.ToString(), $"{Environment.NewLine}[输出超过 {maxChars} 字符已截断]")
            : builder.ToString();
    }

    private static void KillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // 进程刚好退出：无需处理
        }
        catch (Exception)
        {
            // 杀进程失败只影响回收，不改变本次超时结论
        }
    }

    /// <summary>按白名单扩展名收集产物：文本类内联进 stdout，二进制只登记文件名与大小。</summary>
    private static (string Stdout, IReadOnlyList<string> Artifacts) CollectArtifacts(string workDir,
        string stdout)
    {
        var builder = new System.Text.StringBuilder(stdout);
        var artifacts = new List<string>();
        foreach (var path in Directory.EnumerateFiles(workDir))
        {
            var extension = Path.GetExtension(path);
            if (!ArtifactExtensions.Contains(extension))
            {
                continue;
            }

            var info = new FileInfo(path);
            if (TextArtifactExtensions.Contains(extension) && info.Length <= MaxArtifactChars)
            {
                var text = File.ReadAllText(path, System.Text.Encoding.UTF8);
                builder.AppendLine();
                builder.Append("[artifact:").Append(info.Name).Append(']').AppendLine();
                builder.Append(text);
            }

            artifacts.Add(info.Name);
        }

        return (builder.ToString(), artifacts);
    }

    private static string Quote(string value) => "\"" + value.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    private static void TryCleanup(string workDir)
    {
        if (string.IsNullOrEmpty(workDir))
        {
            return;
        }

        try
        {
            if (Directory.Exists(workDir))
            {
                Directory.Delete(workDir, recursive: true);
            }
        }
        catch
        {
            // 临时目录清理失败不影响结果；系统临时目录由 OS 兜底回收
        }
    }

    public void Dispose() => _concurrency.Dispose();

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "代码沙箱执行超时，已终止进程树（语言 {Language}，上限 {Limit} 秒）")]
        public static partial void LogSandboxTimeout(ILogger logger, string language, int limit);
    }
}
