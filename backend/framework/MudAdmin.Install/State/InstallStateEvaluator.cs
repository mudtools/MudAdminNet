using System.Security.Cryptography;
using System.Text;

using MudAdmin.Api.Contracts.Dtos.Install;

namespace MudAdmin.Install;

/// <summary>
/// 安装状态的纯规则：续跑判定、目标匹配、演示开关保护、指纹与脱敏连接视图。
/// 全部无状态，输入为状态对象与本次规格，不做 IO。
/// </summary>
public static partial class InstallStateEvaluator
{
    /// <summary>仅允许上次已通过目标校验的未完成安装续跑（首次校验失败后重试不能绕过冲突保护）。</summary>
    public static bool CanResumeInterruptedInstall(InstallState state, DbSpec database)
        => state.Status is InstallStatuses.Failed or InstallStatuses.Installing
           && SameTarget(state.LastConfig, database)
           && state.Steps.Any(step => step.Key == InstallSteps.Validate
                                      && step.Status == InstallStepStatuses.Success);

    /// <summary>已安装状态必须记录了与当前部署配置一致的数据库目标。</summary>
    public static bool InstalledTargetMatches(InstallState state, DbSpec database)
        => state.LastConfig is not null && SameTarget(state.LastConfig, database);

    /// <summary>演示种子一旦开始写入或库中已有演示痕迹，禁止在同一目标库关闭演示开关。</summary>
    public static bool CanDisableDemoData(InstallState state, DbSpec database)
        => !SameTarget(state.LastConfig, database)
           || (!state.DemoDataSeedStarted
               && (!state.DemoData
                   || !state.Steps.Any(step => step.Key == InstallSteps.Seed
                                               && step.Status != InstallStepStatuses.Pending)));

    /// <summary>判断上次安装的目标库是否与本次一致（忽略密码），用于允许失败重试。</summary>
    public static bool SameTarget(InstallConnectionState? previous, DbSpec database)
        => previous is not null
           && string.Equals(previous.DatabaseProvider ?? "mysql", database.Provider, StringComparison.OrdinalIgnoreCase)
           && string.Equals(previous.DatabaseHost, database.Host, StringComparison.OrdinalIgnoreCase)
           && (previous.DatabasePort ?? 0) == database.Port
           && string.Equals(previous.DatabaseName, database.Database, StringComparison.Ordinal)
           && string.Equals(previous.DatabaseUserName, database.UserName, StringComparison.OrdinalIgnoreCase);

    public static InstallConnectionState ToConnectionState(DbSpec database, RedisSpec redis) => new()
    {
        DatabaseProvider = database.Provider,
        DatabaseHost = database.Host,
        DatabasePort = database.IsSqlite ? null : database.Port,
        DatabaseName = database.Database,
        DatabaseUserName = database.UserName,
        RedisHost = redis.Host,
        RedisPort = redis.Port,
        RedisDatabase = redis.Database
    };

    public static InstallConnectionVo? ToConnectionVo(InstallConnectionState? state)
        => state is null
            ? null
            : new InstallConnectionVo(state.DatabaseHost, state.DatabasePort, state.DatabaseName,
                state.DatabaseUserName, state.RedisHost, state.RedisPort, state.RedisDatabase,
                state.DatabaseProvider ?? "mysql");

    /// <summary>本次安装配置的指纹：任何键变化都重置步骤进度（含向量配置）。</summary>
    public static string Fingerprint(InstallSpec spec)
    {
        var text = string.Join('\n',
            spec.Database.Provider,
            spec.Database.Host,
            spec.Database.Port,
            spec.Database.Database,
            spec.Database.UserName,
            spec.Database.Password,
            spec.Database.AutoCreate,
            spec.Redis.Host,
            spec.Redis.Port,
            spec.Redis.Password,
            spec.Redis.Database,
            spec.Admin.UserName,
            spec.Admin.NickName,
            spec.Admin.Password,
            spec.Admin.Email,
            spec.DemoData,
            // 向量配置变化必须重置步骤进度：改了提供程序/连接串后不能跳过向量校验与配置写入
            spec.VectorStore.Provider,
            spec.VectorStore.PgVectorConnectionString,
            spec.VectorStore.QdrantEndpoint,
            spec.VectorStore.QdrantApiKey ?? string.Empty);

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    }

    /// <summary>完成态重启提示：连接热加载结果与向量存储快照语义（向量节必须重启才生效）。</summary>
    public static string BuildRestartHint(bool useCurrentConfig, bool reloadOk, bool vectorChanged, string provider)
    {
        if (!vectorChanged)
        {
            if (useCurrentConfig)
            {
                return "连接配置来自部署配置，无需重启，可直接使用管理员账号登录";
            }

            return reloadOk
                ? "运行配置已自动生效，无需重启，可直接使用管理员账号登录"
                : "连接配置已写入，但运行期热加载未通过自检，请重启服务后登录";
        }

        var connection = useCurrentConfig
            ? "连接配置来自部署配置，无需重启"
            : reloadOk
                ? "数据库与缓存连接已热加载生效"
                : "连接配置已写入但热加载未通过自检，需重启";
        return $"{connection}；向量存储已配置为 {provider}，该节属启动期快照，必须重启 Api 与 JobWorker 后才生效。" +
               "若更换了提供程序，旧向量目标将失效，需在知识库中重新建立索引。";
    }

    /// <summary>把已失效的安装记录重置为未安装（保留令牌）。</summary>
    public static void ResetToNotInstalled(InstallState state)
    {
        state.Status = InstallStatuses.NotInstalled;
        state.Steps = InstallSteps.Create();
        state.CompletedAt = null;
        state.RequiresRestart = false;
        state.RestartHint = null;
        state.ErrorStepKey = null;
        state.ErrorCategory = null;
        state.ErrorMessage = null;
        state.ErrorAdvice = null;
        state.SeedModules = [];
        if (string.IsNullOrEmpty(state.Token))
        {
            state.Token = InstallStateStore.CreateToken();
        }
    }
}
