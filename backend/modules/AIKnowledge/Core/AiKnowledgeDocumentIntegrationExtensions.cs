using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.ReadModels;

namespace MudAdmin.Modules.AiKnowledge;

/// <summary>
/// 文档中心跨模块端口的 AiKnowledge 侧适配器装配（docs/需求说明-01-系统基础设施.md-D22）。
/// 只读适配器（导入状态 / 引用检查）只依赖 IFreeSql + 本模块实体，不拖入 Ai / Documents 重能力，
/// JobWorker 也必须注册真实实现：回收站清理任务要按知识库引用判断是否可彻底删除，
/// Null 兜底会导致误删被引用文档或任务必失败。
/// 导入授权器依赖 <c>IAiKnowledgeAccessGuard</c>，属于 Web 用户操作链路，执行端不装配。
/// </summary>
public static class AiKnowledgeDocumentIntegrationExtensions
{
    public static IServiceCollection AddMudAdminAiKnowledgeDocumentReaders(this IServiceCollection services)
    {
        // TryAdd：宿主与模块可能都调用本方法，真实实现只能有一份（幂等装配）
        services.TryAddScoped<IDocumentKnowledgeImportReader, AiKnowledgeDocumentImportReader>();
        services.TryAddScoped<IDocumentKnowledgeReferenceReader, AiKnowledgeDocumentReferenceReader>();
        return services;
    }

    public static IServiceCollection AddMudAdminAiKnowledgeDocumentAuthorizer(this IServiceCollection services)
    {
        services.AddScoped<IDocumentKnowledgeImportAuthorizer, AiKnowledgeDocumentImportAuthorizer>();
        return services;
    }
}
