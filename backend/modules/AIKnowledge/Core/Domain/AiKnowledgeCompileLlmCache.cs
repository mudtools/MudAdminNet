using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>编译 LLM 结果缓存行：按内容寻址哈希复用已成功且非降级的模型输出。</summary>
public sealed class AiKnowledgeCompileLlmCache : EntityBase
{
    public const int MaxCacheKeyLength = 64;
    public const int MaxKindLength = 32;
    public const int MaxModelKeyLength = 100;
    public const int MaxPromptVersionLength = 32;

    public long Id { get; set; }

    public string CacheKey { get; set; } = "";

    public string Kind { get; set; } = "";

    public string ModelKey { get; set; } = "";

    public string PromptVersion { get; set; } = "";

    public string ResponseJson { get; set; } = "";

    public int InputTokens { get; set; }

    public int OutputTokens { get; set; }

    public DateTime ExpiresAt { get; set; }

    public DateTime CreateTime { get; set; }
}
