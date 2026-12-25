using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;

namespace MudAdmin.Modules.AiOrchestration.Persistence;

/// <summary>
/// 内置智能体模板读存储（sys_ai_agent_template）：列表按主键升序，分类过滤；
/// 逻辑删除由全局过滤器兜底，读取口径与安装种子回写保持同一张表同一套映射。
/// </summary>
public sealed class AiAgentTemplateStore(IFreeSql fsql) : IAiAgentTemplateStore
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<SysAiAgentTemplate>> ListAsync(string? canvasCategory,
        CancellationToken ct = default)
    {
        var category = canvasCategory?.Trim();
        var query = string.IsNullOrEmpty(category)
            ? fsql.Select<SysAiAgentTemplate>()
            : fsql.Select<SysAiAgentTemplate>().Where(template => template.CanvasCategory == category);

        var rows = await query
            .OrderBy(template => template.Id)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return rows;
    }

    /// <inheritdoc />
    public async Task<SysAiAgentTemplate?> GetByTemplateKeyAsync(string templateKey, CancellationToken ct = default)
    {
        return await fsql.Select<SysAiAgentTemplate>()
            .Where(template => template.TemplateKey == templateKey)
            .FirstAsync(ct).ConfigureAwait(false);
    }
}
