using System.Reflection;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using FluentValidation;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Modules.AiKnowledge.ReadModels;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge;

public static class AiKnowledgeModule
{
    public static Assembly Assembly => typeof(AiKnowledgeModule).Assembly;

    public static IServiceCollection AddMudAdminAiKnowledgeModule(this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddValidatorsFromAssembly(Assembly);
        services.Configure<AiRagOptions>(configuration.GetSection("Ai:Rag"));
        services.AddOptions<AiVectorStoreOptions>()
            .Bind(configuration.GetSection("Ai:VectorStore"))
            .Validate(value => string.Equals(value.Provider, AiVectorStoreOptions.BuiltIn, StringComparison.OrdinalIgnoreCase),
                "当前仅支持 BuiltIn 向量存储")
            .ValidateOnStart();
        services.AddScoped<IVectorStore, BuiltInVectorStore>();
        services.AddScoped<AiKnowledgeIndexer>();
        services.AddScoped<IKnowledgeRetriever, AiKnowledgeRetriever>();
        services.AddScoped<IAiCitationAccessChecker, AiCitationAccessChecker>();
        services.AddScoped<IAiKnowledgeRepository, AiKnowledgeRepository>();
        services.AddScoped<IAiKnowledgeContentReader, AiKnowledgeContentReader>();
        services.AddScoped<IAiKnowledgeCatalog, AiKnowledgeCatalog>();
        services.AddScoped<IDocumentKnowledgeImportReader, AiKnowledgeDocumentImportReader>();
        services.AddScoped<IDocumentKnowledgeReferenceReader, AiKnowledgeDocumentReferenceReader>();
        return services;
    }
}
