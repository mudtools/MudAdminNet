using MudAdmin.Api.Contracts.AI;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>
/// Claim 编译派生行：锚定到来源分段的陈述与逐字引文；只读派生，随文档编译先删后插。
/// <c>QuoteStatus=unverified</c> 时引文与区间必须为空，禁止冒充逐字原文。
/// </summary>
public sealed class AiKnowledgeClaim : AuditableEntity
{
    public const int MaxStatementLength = 512;
    public const int MaxQuoteLength = 512;
    public const int MaxQuoteStatusLength = 16;

    public long Id { get; set; }

    public long KnowledgeId { get; set; }

    public long DocumentId { get; set; }

    public long ChunkId { get; set; }

    public string Statement { get; set; } = "";

    public string? EvidenceQuote { get; set; }

    public int? QuoteStart { get; set; }

    public int? QuoteEnd { get; set; }

    public string QuoteStatus { get; set; } = AiKnowledgeClaimQuoteStatus.Unverified;

    public static AiKnowledgeClaim Create(long knowledgeId, long documentId, long chunkId,
        string statement, string? evidenceQuote, int? quoteStart, int? quoteEnd, string quoteStatus)
    {
        var trimmedStatement = (statement ?? "").Trim();
        var exact = string.Equals(quoteStatus, AiKnowledgeClaimQuoteStatus.Exact,
                        StringComparison.Ordinal)
                    && !string.IsNullOrEmpty(evidenceQuote)
                    && quoteStart is >= 0 && quoteEnd > quoteStart;
        return new AiKnowledgeClaim
        {
            KnowledgeId = knowledgeId,
            DocumentId = documentId,
            ChunkId = chunkId,
            Statement = trimmedStatement.Length <= MaxStatementLength
                ? trimmedStatement
                : trimmedStatement[..MaxStatementLength],
            EvidenceQuote = exact
                ? evidenceQuote!.Length <= MaxQuoteLength ? evidenceQuote : evidenceQuote[..MaxQuoteLength]
                : null,
            QuoteStart = exact ? quoteStart : null,
            QuoteEnd = exact ? quoteEnd : null,
            QuoteStatus = exact
                ? AiKnowledgeClaimQuoteStatus.Exact
                : AiKnowledgeClaimQuoteStatus.Unverified
        };
    }
}
