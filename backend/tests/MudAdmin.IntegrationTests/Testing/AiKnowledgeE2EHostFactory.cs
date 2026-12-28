using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using MudAdmin.AI;
using MudAdmin.SharedKernel.Options;

using MudAdmin.AI.Models;
namespace MudAdmin.IntegrationTests.Testing;

/// <summary>
/// AI 知识库端到端宿主：复用工作流宿主的真实组合根 + SQLite + Redis，叠加 Agentic 检索与声明过滤开关，
/// 并把模型客户端替换为脚本化实现（<see cref="ScriptedAiChatClient"/>），使工具调用序列与核验回执可断言。
/// </summary>
public class AiKnowledgeE2EHostFactory : WorkflowE2EHostFactory
{
    private string _claimFilterMode = AiRagOptions.ClaimFilterModeWarning;

    /// <summary>声明过滤模式（Warning/Strict）；需在首次构建宿主前设置。</summary>
    public string ClaimFilterMode
    {
        get => _claimFilterMode;
        set => _claimFilterMode = value;
    }

    /// <summary>脚本化模型客户端；用例在发起对话前编排回合脚本。</summary>
    public ScriptedAiChatClient ScriptedClient { get; } = new();

    protected override void ConfigureExtraSettings(IWebHostBuilder builder)
    {
        builder.UseSetting("Ai:Enabled", "true");
        builder.UseSetting("Ai:Rag:AgenticRetrievalEnabled", "true");
        builder.UseSetting("Ai:Rag:ClaimFilterEnabled", "true");
        builder.UseSetting("Ai:Rag:ClaimFilterMode", _claimFilterMode);
    }

    protected override void ConfigureExtraTestServices(IServiceCollection services)
    {
        // 真实提供者会按模型端点建连；端到端用脚本化客户端接管，保持单例语义
        services.RemoveAll<IAiChatClientProvider>();
        services.AddSingleton<IAiChatClientProvider>(new ScriptedAiChatClientProvider(ScriptedClient));
    }
}
