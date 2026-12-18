using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Install;

/// <summary>安装状态取值（与前端约定一致）。</summary>
public static class InstallStatuses
{
    public const string NotInstalled = "notInstalled";
    public const string Installing = "installing";
    public const string Failed = "failed";
    public const string Installed = "installed";
}

/// <summary>安装步骤状态取值。</summary>
public static class InstallStepStatuses
{
    public const string Pending = "pending";
    public const string Running = "running";
    public const string Success = "success";
    public const string Failed = "failed";
}

/// <summary>单个安装步骤的持久化状态。</summary>
public sealed class InstallStepState
{
    public string Key { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Status { get; set; } = InstallStepStatuses.Pending;

    public string? Message { get; set; }

    public long? ElapsedMs { get; set; }
}

/// <summary>脱敏后的连接配置摘要（写入状态与报告，不含密码）。</summary>
public sealed class InstallConnectionState
{
    /// <summary>数据库类型（mysql / sqlserver / postgresql / oracle / sqlite）</summary>
    public string? DatabaseProvider { get; set; }

    public string? DatabaseHost { get; set; }

    public int? DatabasePort { get; set; }

    public string? DatabaseName { get; set; }

    public string? DatabaseUserName { get; set; }

    public string? RedisHost { get; set; }

    public int? RedisPort { get; set; }

    public int? RedisDatabase { get; set; }
}

/// <summary>种子步骤的分模块结果（写入安装报告 seedModules）。</summary>
public sealed class InstallSeedModuleState
{
    public string ModuleName { get; set; } = string.Empty;

    public string SeedVersion { get; set; } = string.Empty;

    public int Menus { get; set; }

    public int DictTypes { get; set; }

    public int DictData { get; set; }

    public int Configs { get; set; }

    /// <summary>模块自有表种子摘要（如“工作流演示数据已就绪（新增 42 条、恢复 0 条）”）</summary>
    public string? Message { get; set; }

    /// <summary>该模块本次是否成功应用</summary>
    public bool Applied { get; set; }
}

/// <summary>安装状态（部署目录 JSON，不依赖数据库）。</summary>
public sealed class InstallState
{
    public string Status { get; set; } = InstallStatuses.NotInstalled;

    /// <summary>一次性安装令牌</summary>
    public string Token { get; set; } = string.Empty;

    /// <summary>令牌连续校验失败次数</summary>
    public int TokenFailures { get; set; }

    public DateTimeOffset? LockedUntil { get; set; }

    /// <summary>本次安装配置指纹（配置变化时重置步骤进度）</summary>
    public string? ConfigFingerprint { get; set; }

    public List<InstallStepState> Steps { get; set; } = [];

    public string? AdminUserName { get; set; }

    public string? Version { get; set; }

    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public string? ErrorStepKey { get; set; }

    public string? ErrorCategory { get; set; }

    public string? ErrorMessage { get; set; }

    public string? ErrorAdvice { get; set; }

    public bool RequiresRestart { get; set; }

    public string? RestartHint { get; set; }

    /// <summary>本次安装是否自动生成了部署密钥（JWT 签名密钥/字段加密口令，完成页提示备份）</summary>
    public bool SecretsProvisioned { get; set; }

    /// <summary>本次安装是否写入了演示数据（完成页与安装报告回显）</summary>
    public bool DemoData { get; set; }

    /// <summary>本次安装生效的向量存储提供程序</summary>
    public string? VectorStoreProvider { get; set; }

    /// <summary>当前数据库目标是否已开始执行演示种子（配置指纹重置步骤后仍保留，防止误关闭演示开关）</summary>
    public bool DemoDataSeedStarted { get; set; }

    public InstallConnectionState? LastConfig { get; set; }

    /// <summary>种子步骤的分模块结果（报告 seedModules 明细）</summary>
    public List<InstallSeedModuleState> SeedModules { get; set; } = [];
}

/// <summary>
/// 安装状态文件存储：原子替换写入，避免安装过程中断电导致文件损坏。
/// </summary>
public sealed class InstallStateStore : IInstallStateReader, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions =
        JsonDefaults.CreateLocalFile(o => o.Converters.Add(new JsonStringEnumConverter()));

    private readonly InstallOptions _options;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public InstallStateStore(IOptions<InstallOptions> options)
    {
        _options = options.Value;
    }

    /// <summary>释放本实例创建的状态文件写入锁（重复释放安全）。</summary>
    public void Dispose()
    {
        try
        {
            _writeLock.Dispose();
        }
        catch (ObjectDisposedException)
        {
            // 容器可能多次触发释放，忽略
        }
    }

    /// <summary>状态文件路径</summary>
    public string StateFile => _options.StateFile;

    /// <summary>是否已完成安装（端口实现：供基础设施服务判断目标库就绪）。</summary>
    public async Task<bool> IsInstalledAsync(CancellationToken ct = default)
        => (await ReadAsync(ct))?.Status == InstallStatuses.Installed;

    /// <summary>读取状态；文件不存在时返回 null；文件损坏时备份后按未安装处理。</summary>
    public async Task<InstallState?> ReadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_options.StateFile))
        {
            return null;
        }

        try
        {
            await using var stream = new FileStream(_options.StateFile, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, bufferSize: 4096, useAsync: true);
            return await JsonSerializer.DeserializeAsync<InstallState>(stream, JsonOptions, cancellationToken);
        }
        catch (JsonException)
        {
            // 状态文件损坏时备份并重新生成，已安装状态可由数据库标记重新识别
            var backup = $"{_options.StateFile}.corrupt-{DateTime.UtcNow:yyyyMMddHHmmss}";
            try
            {
                File.Move(_options.StateFile, backup, overwrite: true);
            }
            catch
            {
                // 备份失败时忽略，后续写入会覆盖
            }
            return null;
        }
    }

    /// <summary>读取状态；文件不存在时创建初始状态（含安装令牌）。</summary>
    public async Task<InstallState> EnsureAsync(CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            var state = await ReadAsync(cancellationToken);
            if (state is not null)
            {
                return state;
            }

            state = new InstallState
            {
                Status = InstallStatuses.NotInstalled,
                Token = CreateToken(),
                Steps = InstallSteps.Create()
            };
            await WriteCoreAsync(state, cancellationToken);
            return state;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>写入状态（先写临时文件再原子替换）。</summary>
    public async Task WriteAsync(InstallState state, CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await WriteCoreAsync(state, cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task WriteCoreAsync(InstallState state, CancellationToken cancellationToken)
    {
        var path = _options.StateFile;
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temp = path + ".tmp";
        await using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true))
        {
            await JsonSerializer.SerializeAsync(stream, state, JsonOptions, cancellationToken);
            await stream.FlushAsync(cancellationToken);
        }

        // 目标文件可能被并发读取或杀毒实时扫描短暂占用，瞬时冲突重试后仍失败才抛出
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(temp, path, overwrite: true);
                break;
            }
            catch (Exception ex) when (attempt < ReplaceRetryCount && ex is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(ReplaceRetryDelay * attempt, cancellationToken);
            }
        }
    }

    private const int ReplaceRetryCount = 5;

    private static readonly TimeSpan ReplaceRetryDelay = TimeSpan.FromMilliseconds(50);

    /// <summary>生成一次性安装令牌（去掉易混淆字符）。</summary>
    public static string CreateToken()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        return System.Security.Cryptography.RandomNumberGenerator.GetString(alphabet, 24);
    }
}

/// <summary>安装步骤定义（顺序与 PRD FR-06 一致）。</summary>
public static class InstallSteps
{
    public const string Validate = "validate";
    public const string Database = "database";

    /// <summary>向量存储校验。</summary>
    public const string VectorStore = "vectorstore";

    public const string Schema = "schema";
    public const string Seed = "seed";
    public const string Admin = "admin";
    public const string Config = "config";
    public const string Verify = "verify";

    /// <summary>全部步骤（顺序固定）。</summary>
    public static List<InstallStepState> Create() =>
    [
        new() { Key = Validate, Name = "校验配置" },
        new() { Key = Database, Name = "创建数据库" },
        new() { Key = VectorStore, Name = "校验向量存储" },
        new() { Key = Schema, Name = "同步数据表结构" },
        new() { Key = Seed, Name = "初始化基础数据" },
        new() { Key = Admin, Name = "创建超级管理员" },
        new() { Key = Config, Name = "写入运行配置" },
        new() { Key = Verify, Name = "安装后自检" }
    ];
}
