using FreeSql;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Persistence;

/// <summary>
/// 知识库用户态可见性：无登录用户即系统任务（索引 Job、事件消费），保持系统级读写；
/// 有登录用户时统一叠加资源授权守卫。收口后各存储不再各自复制权限判断。
/// </summary>
public sealed class AiKnowledgeQueryScope(
    ICurrentUser currentUser,
    IAiKnowledgeAccessGuard accessGuard)
{
    /// <summary>把资源授权守卫下推到任意知识库查询。</summary>
    public Task<ISelect<AiKnowledgeRow>> ApplyPermissionsAsync(ISelect<AiKnowledgeRow> select,
        CancellationToken ct)
        => currentUser.LoginUser is null ? Task.FromResult(select) : accessGuard.ApplyAnyAccessAsync(select, ct);

    /// <summary>判断指定知识库对当前用户是否可见（不存在与无权等价）。</summary>
    public async Task<bool> IsVisibleAsync(IFreeSql fsql, long id, CancellationToken ct)
    {
        var select = await ApplyPermissionsAsync(fsql.Select<AiKnowledgeRow>().Where(a => a.Id == id), ct);
        return await select.AnyAsync(ct);
    }
}
