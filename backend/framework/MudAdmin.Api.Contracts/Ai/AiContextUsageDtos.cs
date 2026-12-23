namespace MudAdmin.Api.Contracts.Ai;

/// <summary>上下文分类用量键：固定 6 类，前后端共享字符串值。</summary>
public static class AiContextUsageCategoryKeys
{
    public const string SystemPrompt = "systemPrompt";

    public const string Knowledge = "knowledge";

    public const string Tools = "tools";

    public const string Mcp = "mcp";

    public const string Skills = "skills";

    public const string Messages = "messages";
}

/// <summary>上下文单个分类的估算 token 占用。</summary>
public sealed record AiContextUsageCategory(string Key, int Tokens);
