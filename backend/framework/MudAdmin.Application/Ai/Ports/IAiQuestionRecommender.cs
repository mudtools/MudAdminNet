namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// 推荐问题生成请求：由对话链路在主回答成功后调用；
/// <paramref name="Prompt"/> 为智能体级自定义提示词（可空）。
/// </summary>
public sealed record AiQuestionRecommendRequest(
    AiModelDescriptor Model,
    string UserQuestion,
    string Answer,
    string? Prompt = null);

/// <summary>
/// 推荐问题端口（实现见 MudAdmin.Ai）：
/// 独立超时、失败静默；<b>不写用量、不占配额</b>，不参与对话上下文。
/// </summary>
public interface IAiQuestionRecommender
{
    /// <summary>基于本轮问答生成 1..N 条简短追问（失败返回空集合）</summary>
    Task<IReadOnlyList<string>> RecommendAsync(AiQuestionRecommendRequest request,
        CancellationToken ct = default);
}
