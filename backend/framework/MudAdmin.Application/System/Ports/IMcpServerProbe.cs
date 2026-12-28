using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>MCP 服务连通性探针端口；实际网络连接由 AI 适配器实现。</summary>
public interface IMcpServerProbe
{
    ValueTask<SysAiMcpServerProbeVo> ProbeAsync(SysAiMcpServerProbeBo body, CancellationToken ct = default);
}
