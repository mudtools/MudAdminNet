using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Modules.AiKnowledge;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;
using NSubstitute;

namespace MudAdmin.Modules.AiKnowledge.Tests.Module;

public sealed class AiKnowledgeModuleTests
{
    [Fact]
    public void 模块应绑定部署级RAG与向量存储配置()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Ai:Rag:ChunkTargetChars"] = "320",
            ["Ai:Rag:IndexLeaseMinutes"] = "8",
            ["Ai:VectorStore:CollectionPrefix"] = "rag_test"
        }).Build();
        var services = new ServiceCollection();
        services.AddMudAdminAiKnowledgeModule(configuration);
        using var provider = services.BuildServiceProvider();

        var rag = provider.GetRequiredService<IOptions<AiRagOptions>>().Value;
        var vectors = provider.GetRequiredService<IOptions<AiVectorStoreOptions>>().Value;

        Assert.Equal(320, rag.ChunkTargetChars);
        Assert.Equal(8, rag.IndexLeaseMinutes);
        Assert.Equal(AiVectorStoreOptions.BuiltIn, vectors.Provider);
        Assert.Equal("rag_test", vectors.CollectionPrefix);
    }
}
