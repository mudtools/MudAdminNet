namespace MudAdmin.Api.Contracts.Ai;

/// <summary>AI 模型用途；默认模型、能力位与降级均按类型隔离</summary>
public static class AiModelTypes
{
    public const string Chat = "Chat";
    public const string Embedding = "Embedding";
    public const string Rerank = "Rerank";

    public static bool IsValid(string? value)
        => value is Chat or Embedding or Rerank;
}
