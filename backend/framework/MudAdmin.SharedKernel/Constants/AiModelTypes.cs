namespace MudAdmin.SharedKernel.Constants;

/// <summary>AI 模型用途；默认模型、能力位与降级均按类型隔离（与 sys_ai_model.model_type 取值一致）</summary>
public static class AiModelTypes
{
    /// <summary>对话模型</summary>
    public const string Chat = "Chat";

    /// <summary>向量模型</summary>
    public const string Embedding = "Embedding";

    /// <summary>重排模型</summary>
    public const string Rerank = "Rerank";

    /// <summary>是否合法取值</summary>
    public static bool IsValid(string? value)
        => value is Chat or Embedding or Rerank;
}
