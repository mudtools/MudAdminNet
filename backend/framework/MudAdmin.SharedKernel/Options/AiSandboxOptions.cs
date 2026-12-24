namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// 代码执行沙箱配置（<c>Ai:Sandbox</c>，FR-C）：默认关闭。
/// 放在 SharedKernel 是为了让 <c>MudAdmin.AI</c>（工具源/provider）与
/// <c>modules/AiOrchestration</c>（Code 节点编译门禁）共用同一节且各自绑定校验。
/// <para><c>Enabled=false</c> 时 execute_code 工具不产出、Code 节点编译拒绝。</para>
/// </summary>
public sealed class AiSandboxOptions
{
    /// <summary>配置节名。</summary>
    public const string SectionName = "Ai:Sandbox";

    /// <summary>总闸：默认关闭（生产启用前需安全评审签字）。</summary>
    public bool Enabled { get; set; }

    /// <summary>provider：local（仅开发环境）/ docker / remote；未知值启动期拒绝。</summary>
    public string Provider { get; set; } = "local";

    /// <summary>同时执行的代码任务上限。</summary>
    public int MaxConcurrent { get; set; } = 2;

    /// <summary>单次执行墙钟超时（秒），节点可在 1~300 内覆盖。</summary>
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>校验取值区间与 provider；启动期 ValidateOnStart 调用。</summary>
    public string? GetValidationError()
    {
        if (Provider is not ("local" or "docker" or "remote"))
        {
            return $"{SectionName}:Provider 必须是 local/docker/remote";
        }
        if (MaxConcurrent is <= 0 or > 8)
        {
            return $"{SectionName}:MaxConcurrent 必须在 1~8 之间";
        }
        if (TimeoutSeconds is <= 0 or > 300)
        {
            return $"{SectionName}:TimeoutSeconds 必须在 1~300 之间";
        }

        // local 仅为开发兜底：生产启用必须换成隔离 provider，由部署 checklist/上线签字拦截。
        return null;
    }
}
