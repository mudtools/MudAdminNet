using MudAdmin.Api.Contracts.Commands;

namespace MudAdmin.Application.Ai;

/// <summary>
/// 保存 AI 工具授权（PUT /ai/tool/grant；ADR-13）：
/// 覆盖式——该工具的可见角色即为 <see cref="RoleIds"/>；空集合表示仅超管可见。
/// 覆盖 = 删除 + 插入，两条语句由事务管道保证原子。
/// <para>
/// 处理器位于 <c>MudAdmin.Ai</c>（需要工具目录判定工具是否存在/是否需授权），
/// 本层只保留契约，保持 Application 不依赖运行时工具装配。
/// </para>
/// </summary>
public sealed record SaveAiToolGrantCommand(string ToolName, IReadOnlyList<long>? RoleIds)
    : ICommand<bool>, ITransactionalCommand;
