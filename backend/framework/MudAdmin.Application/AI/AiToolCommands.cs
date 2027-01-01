using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Commands;

namespace MudAdmin.Application.AI;

/// <summary>
/// 保存 AI 工具授权（PUT /ai/tool/grant）：
/// 覆盖式——该工具的可见角色即为 <see cref="RoleIds"/>；空集合表示仅超管可见。
/// 覆盖 = 删除 + 插入，两条语句由事务管道保证原子。
/// <para>
/// 处理器位于宿主 <c>MudAdmin.Api.AI</c>（需要工具目录判定工具是否存在/是否需授权），
/// 本层只保留契约，保持 Application 不依赖运行时工具装配。
/// </para>
/// </summary>
public sealed record SaveAiToolGrantCommand(string ToolKey, IReadOnlyList<long>? RoleIds)
    : ICommand<bool>;

/// <summary>
/// 批量差集调整工具授权（PUT /ai/tool/grants）：
/// 增量语义——只加/减显式指定的角色，不抹平工具已有其他角色授权；
/// 不实现 <c>INonTransactionalCommand</c>，由默认事务管道保证整批原子提交。
/// </summary>
public sealed record ApplyAiToolGrantDeltaCommand(IReadOnlyList<AiToolGrantDeltaItem> Items)
    : ICommand<AiToolGrantDeltaResult>;
