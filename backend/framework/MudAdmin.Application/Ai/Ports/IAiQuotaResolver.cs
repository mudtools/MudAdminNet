using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// AI 额度解析端口：对某「用户 + 部门 + 角色集合」× 某模型，按
/// 「用户直配 → 组织/授权层取严（部门链就近 + 全部角色）→ 全局默认 → 模型默认」解析生效上限。
/// <para>
/// 实现位于 <c>MudAdmin.Ai</c>（进程内短 TTL 缓存 + 变更广播失效）；角色来自会话快照，解析不查目录。
/// </para>
/// </summary>
public interface IAiQuotaResolver
{
    /// <summary>
    /// 解析生效额度（缓存命中直接返回；未命中查库并回填缓存）。
    /// <paramref name="explain"/> = true 时额外返回全部候选来源（未生效的更严候选也保留），
    /// 主结果与普通模式完全一致，供管理端试算复用同一核心函数。
    /// </summary>
    Task<AiQuotaLimit> ResolveAsync(AiQuotaSubject subject, string modelKey, bool explain = false,
        CancellationToken ct = default);

    /// <summary>本机快照失效 + 广播其它节点（写命令调用；广播失败仅告警，TTL 兜底）</summary>
    void Invalidate();
}

/// <summary>
/// 未装配 AI 适配器时的空实现（如 JobWorker、模块 DI 冒烟）：
/// 一律返回模型默认的 0 = 不限，保证引用本端口的用例可解析且不影响主链路。
/// </summary>
public sealed class NullAiQuotaResolver : IAiQuotaResolver
{
    public Task<AiQuotaLimit> ResolveAsync(AiQuotaSubject subject, string modelKey, bool explain = false,
        CancellationToken ct = default)
        => Task.FromResult(new AiQuotaLimit(0, 0, AiQuotaSource.ModelDefault));

    public void Invalidate()
    {
    }
}
