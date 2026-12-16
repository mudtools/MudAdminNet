using Microsoft.Extensions.Options;

using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Security;

namespace MudAdmin.Modules.Workflow.Application.Integration;

/// <summary>
/// 连接器出站策略适配：保存期同步校验与发送期异步复核的唯一入口，内部只委托 <see cref="OutboundPolicyGuard"/>。
/// 不读取白名单成员、不复制匹配算法（由 OutboundPolicyArchitectureTests 守护）。
/// </summary>
public sealed class WorkflowConnectorOutboundPolicy(IOptionsMonitor<OutboundPolicyOptions> outbound)
{
    /// <summary>保存期校验：主机白名单/公网判定违规直接抛领域异常。</summary>
    public void EnsureHostAllowed(Uri uri, string purpose)
    {
        OutboundPolicyGuard.EnsureHostAllowed(uri, outbound.CurrentValue.Workflow, purpose);
    }

    /// <summary>发送期复核（含防 DNS 重绑定）：每次实际发送前调用。</summary>
    public Task EnsureAllowedAsync(Uri uri, string purpose, CancellationToken ct)
        => OutboundPolicyGuard.EnsureAllowedAsync(uri, outbound.CurrentValue.Workflow, purpose, ct);
}
