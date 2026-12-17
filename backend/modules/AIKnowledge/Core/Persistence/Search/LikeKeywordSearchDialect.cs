using System.Linq.Expressions;

using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Search;

/// <summary>LIKE 粗筛方言：任何数据库可用，同时承担全文索引不可用时的回退路径。</summary>
public sealed class LikeKeywordSearchDialect : IAiKnowledgeKeywordSearchDialect
{
    public string Mode => AiRagOptions.HybridSearchModeLike;

    public bool Supports(DataType dataType) => true;

    public async Task<IReadOnlyList<AiKnowledgeKeywordChunk>> SearchAsync(IFreeSql fsql,
        IReadOnlyList<long> knowledgeIds, IReadOnlyList<string> terms, int limit, IReadOnlyList<long>? documentIds,
        CancellationToken ct)
    {
        var predicate = BuildKeywordPredicate(terms);
        var query = fsql.Select<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeRow, AiKnowledgeVectorTarget>()
            .InnerJoin((chunk, document, knowledge, target) => chunk.DocumentId == document.Id)
            .InnerJoin((chunk, document, knowledge, target) => chunk.KnowledgeId == knowledge.Id)
            .InnerJoin((chunk, document, knowledge, target) =>
                chunk.VectorTargetId == target.Id && target.Id == document.PublishedTargetId)
            .Where(predicate)
            .Where((chunk, document, knowledge, target) => knowledgeIds.Contains(knowledge.Id)
                && chunk.IsVisible
                && chunk.IndexGeneration == target.IndexGeneration
                && document.Status == AiKnowledgeDocumentStatus.Ready
                && knowledge.Status == AiKnowledgeStatus.Enabled);
        if (documentIds is { Count: > 0 })
        {
            query = query.Where((chunk, document, knowledge, target) => documentIds.Contains(chunk.DocumentId));
        }
        return await query
            .Limit(limit)
            .ToListAsync((chunk, document, knowledge, target) => new AiKnowledgeKeywordChunk(
                chunk.Id, chunk.KnowledgeId, chunk.DocumentId, chunk.Content, chunk.Keywords, chunk.Questions),
                ct);
    }

    private static Expression<Func<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeRow, AiKnowledgeVectorTarget, bool>>
        BuildKeywordPredicate(IReadOnlyList<string> tokens)
    {
        Expression<Func<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeRow, AiKnowledgeVectorTarget, bool>>? predicate = null;
        foreach (var token in tokens)
        {
            var keyword = token;
            Expression<Func<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeRow, AiKnowledgeVectorTarget, bool>> next =
                (chunk, document, knowledge, target) => chunk.Content.Contains(keyword)
                    || (chunk.Keywords != null && chunk.Keywords.Contains(keyword))
                    || (chunk.Questions != null && chunk.Questions.Contains(keyword));
            predicate = predicate is null ? next : Or(predicate, next);
        }
        return predicate!;
    }

    private static Expression<Func<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeRow, AiKnowledgeVectorTarget, bool>>
        Or(Expression<Func<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeRow, AiKnowledgeVectorTarget, bool>> left,
            Expression<Func<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeRow, AiKnowledgeVectorTarget, bool>> right)
    {
        var visitor = new ParameterReplacer(right.Parameters, left.Parameters);
        return Expression.Lambda<Func<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeRow,
            AiKnowledgeVectorTarget, bool>>(
            Expression.OrElse(left.Body, visitor.Visit(right.Body)!), left.Parameters);
    }

    private sealed class ParameterReplacer(
        IReadOnlyList<ParameterExpression> source,
        IReadOnlyList<ParameterExpression> target)
        : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node)
        {
            for (var index = 0; index < source.Count; index++)
            {
                if (ReferenceEquals(source[index], node))
                {
                    return target[index];
                }
            }
            return base.VisitParameter(node);
        }
    }
}
