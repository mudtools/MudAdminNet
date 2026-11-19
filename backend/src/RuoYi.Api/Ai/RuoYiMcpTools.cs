using System.ComponentModel;

using ModelContextProtocol.Server;

using RuoYi.Api.Contracts.Ai;

namespace RuoYi.Api.Ai;

/// <summary>
/// MCP 工具集（ModelContextProtocol 的 <c>[McpServerToolType]</c> 扫描目标，POST /mcp 暴露）：
/// 方法体统一委托 <see cref="IAiToolService"/>，与 Agent 的 AIFunction 工具共用实现。
/// 新增工具 = 加一个 [McpServerTool] 方法 + 在 AddRuoYiAiTools 里加同名 AIFunction。
/// </summary>
[McpServerToolType]
public sealed class RuoYiMcpTools(IAiToolService tools)
{
    /// <summary>当前登录用户信息</summary>
    [McpServerTool(Name = AiToolRegistration.CurrentUserToolName)]
    [Description("获取当前登录用户信息（用户id、用户名、昵称、部门id）")]
    public string GetCurrentUser() => tools.GetCurrentUserJson();

    /// <summary>服务端当前时间</summary>
    [McpServerTool(Name = AiToolRegistration.ServerTimeToolName)]
    [Description("获取服务端当前时间（ISO 8601 与时区偏移）")]
    public string GetServerTime() => tools.GetServerTimeJson();
}
