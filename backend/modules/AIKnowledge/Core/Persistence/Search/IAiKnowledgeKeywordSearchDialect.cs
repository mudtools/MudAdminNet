using FreeSql;

using MudAdmin.Modules.AiKnowledge.Application.Ports;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Search;

/// <summary>关键词召回方言：只负责按自身 SQL/表达式能力产出候选行；模式选择、短词与异常回退由 Reader 统一处理。</summary>
public interface IAiKnowledgeKeywordSearchDialect
{
    /// <summary>方言标识，取值与混合检索模式名对齐。</summary>
    string Mode { get; }

    /// <summary>当前数据库类型是否具备该方言所需的索引能力。</summary>
    bool Supports(DataType dataType);

    /// <summary>按知识库、术语与文档范围检索候选分段。</summary>
    Task<IReadOnlyList<AiKnowledgeKeywordChunk>> SearchAsync(IFreeSql fsql, IReadOnlyList<long> knowledgeIds,
        IReadOnlyList<string> terms, int limit, IReadOnlyList<long>? documentIds, CancellationToken ct);
}
