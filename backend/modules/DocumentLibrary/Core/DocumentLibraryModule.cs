using System.Reflection;

using FluentValidation;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.DocumentLibrary.Application;
using MudAdmin.Modules.DocumentLibrary.Application.Ports;
using MudAdmin.Modules.DocumentLibrary.Install;
using MudAdmin.Modules.DocumentLibrary.Persistence;
using MudAdmin.Modules.DocumentLibrary.ReadModels;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.DocumentLibrary;

/// <summary>文档中心模块装配入口；实体映射经 DI 注册到映射汇聚，Handler 由宿主模块清单扫描。</summary>
public static class DocumentLibraryModule
{
    public static Assembly Assembly => typeof(DocumentLibraryModule).Assembly;

    public static IServiceCollection AddMudAdminDocumentLibraryModule(this IServiceCollection services,
        IConfiguration configuration)
    {
        // 实体映射贡献者经 DI 汇聚（TryAddEnumerable 幂等）：组合根构建 FreeSql 实例时一次性取用
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityMappingContributor, DocumentLibraryEntityMappings>());

        services.AddValidatorsFromAssembly(Assembly);
        services.Configure<DocumentLibraryOptions>(configuration.GetSection(DocumentLibraryOptions.SectionName));
        services.AddScoped<IDocumentAccessChecker, DocumentAccessChecker>();
        services.AddScoped<IDocumentRepository, DocumentRepository>();
        services.AddScoped<IDocumentCategoryRepository, DocumentCategoryRepository>();
        services.AddScoped<IDocumentTagRepository, DocumentTagRepository>();
        services.AddScoped<IDocumentShareRepository, DocumentShareRepository>();
        services.AddScoped<IDocumentAccessLogRepository, DocumentAccessLogRepository>();
        services.AddScoped<IDocumentFavoriteRepository, DocumentFavoriteRepository>();
        // 真实实现显式覆盖宿主组合根的 Null 兜底，不依赖模块与基础设施的装配顺序
        services.RemoveAll<IDocumentKnowledgeImportGuard>();
        services.AddScoped<IDocumentKnowledgeImportGuard, DocumentKnowledgeImportGuard>();
        services.AddSingleton<IInstallSeedContributor, DocumentLibraryInstallSeedContributor>();
        services.AddSingleton(DocumentResourceAccess.Descriptor);
        // AI 文档只读端口（可选端口：AI 适配器只依赖 Contracts，本模块被裁剪时工具自动消失）
        services.AddScoped<IAiDocumentReader, DocumentAiReader>();
        // 原文下载能力端口：知识库侧判"导入文档的原文能否下载"，与文档中心下载同权
        services.RemoveAll<IDocumentDownloadAccessReader>();
        services.AddScoped<IDocumentDownloadAccessReader, DocumentDownloadAccessReader>();
        // AI 文档草稿写入端口（确认端点专用 复用既有生成命令）
        services.AddScoped<IDocumentDraftWriter, DocumentDraftWriter>();
        return services;
    }
}
