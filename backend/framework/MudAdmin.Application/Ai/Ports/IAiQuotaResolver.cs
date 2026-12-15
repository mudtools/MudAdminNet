using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// AI 额度解析端口：对某用户 × 某模型，按「用户级 → 部门链就近 → 模型级默认」解析出生效上限。
/// <para>实现位于 <c>MudAdmin.Ai</c>（进程内短 TTL 缓存 + 变更广播失效）；对话链路在调用前取额度。</para>
/// </summary>
public interface IAiQuotaResolver
{
    /// <summary>解析生效额度（缓存命中直接返回；未命中查库并回填缓存）</summary>
    Task<AiQuotaLimit> ResolveAsync(long userId, string modelKey, long? deptId, CancellationToken ct = default);

    /// <summary>本机快照失效 + 广播其它节点（写命令调用；广播失败仅告警，TTL 兜底）</summary>
    void Invalidate();
}
