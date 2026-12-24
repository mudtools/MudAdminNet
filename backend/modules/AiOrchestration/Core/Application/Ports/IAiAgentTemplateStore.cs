using MudAdmin.Modules.AiOrchestration.Domain;

namespace MudAdmin.Modules.AiOrchestration.Application.Ports;

/// <summary>
/// 内置智能体模板读端口（FR-E.3/E.4）：只服务管理端模板库列表、预览与「从模板创建」套用。
/// 模板是种子声明的只读资产，本端口不提供写入——升级随版本由 <c>IInstallSeedContributor</c> 幂等回写。
/// 实现位于模块 Persistence，模块外只依赖本接口。
/// </summary>
public interface IAiAgentTemplateStore
{
    /// <summary>按画布分类筛选模板（空 = 全部），按主键升序；逻辑删除行不可见。</summary>
    Task<IReadOnlyList<SysAiAgentTemplate>> ListAsync(string? canvasCategory, CancellationToken ct = default);

    /// <summary>按模板键读取单套模板；不存在返回 null。</summary>
    Task<SysAiAgentTemplate?> GetByTemplateKeyAsync(string templateKey, CancellationToken ct = default);
}
