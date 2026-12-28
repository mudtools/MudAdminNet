using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>
/// 编译证据探测数据源：装配期取首个可用的检索器与 Claim 读取器。
/// 供工具集构建探测使用，避免构建器直接依赖两类实现集合。
/// </summary>
internal sealed record AiTurnProbeSources(
    IKnowledgeRetriever? Retriever,
    IAiKnowledgeClaimReader? ClaimReader);
