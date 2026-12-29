using Microsoft.Extensions.AI;

using MudAdmin.Application.AI.Ports;
using MudAdmin.AI.Chat.Turns;

namespace MudAdmin.AI.Tools.Sources;

/// <summary>文档清单工具（list_documents）：每轮一次，列出当前用户可见的已就绪文档。</summary>
internal sealed class ListDocumentsRetrievalTool(
    IEnumerable<IAiKnowledgeDocumentReader> documentReaders,
    IAiContentMasker contentMasker) : IAiRetrievalTool
{
    /// <summary>列文档单次上限。</summary>
    private const int MaxListLimit = 20;

    private readonly IAiKnowledgeDocumentReader? _documentReader = documentReaders.FirstOrDefault();

    public string ToolName => AiToolCatalog.ListDocumentsToolName;

    public AIFunction CreateFunction(AiRetrievalToolContext context, string description)
        => RetrievalToolSupport.CreateFromCarrier(new Carrier(this, context), nameof(Carrier.Invoke), ToolName,
            description);

    public AIFunction CreatePlaceholder(string description)
        => RetrievalToolSupport.Placeholder(ToolName, description);

    /// <summary>列举可见文档；服务缺失、重复调用与预算耗尽各自回落对应信封。</summary>
    public async Task<string> ListDocumentsAsync(AiListDocumentsCall call, CancellationToken ct)
    {
        var scope = call.Scope;
        if (_documentReader is null)
        {
            return Error("error", "知识文档读取服务当前不可用，请稍后重试");
        }

        if (!scope.Retrieval.TryBeginSameCall("list_documents", call.Budget.MaxSameCall))
        {
            return BlockedEnvelope("retrieval_repeat_blocked", "文档清单每轮只需读取一次。");
        }

        if (RetrievalToolSupport.CheckBudget(scope, call.Budget) is { } budgetReject)
        {
            return budgetReject;
        }

        scope.Retrieval.MarkSearchStarted();
        var documents = await _documentReader.ListVisibleDocumentsAsync(scope.UserId, call.KnowledgeIds,
            MaxListLimit, ct);
        var items = new List<object>(documents.Count);
        foreach (var document in documents)
        {
            items.Add(new
            {
                documentId = RetrievalToolSupport.IdString(document.DocumentId),
                knowledgeId = RetrievalToolSupport.IdString(document.KnowledgeId),
                fileName = await MaskAsync(document.FileName, ct),
                documentCode = document.DocumentCode,
                chunkCount = document.ChunkCount,
                indexedAt = document.IndexedAtUtc
            });
        }

        return Serialize(new { status = "ok", documents = items, hint = RetrievalToolSupport.HintPrefix });
    }

    private Task<string> MaskAsync(string? value, CancellationToken ct)
        => RetrievalToolSupport.MaskAsync(contentMasker, value, ct);

    private static string BlockedEnvelope(string status, string message)
        => RetrievalToolSupport.BlockedEnvelope(status, message);

    private static string Error(string status, string message) => RetrievalToolSupport.Error(status, message);

    private static string Serialize(object value) => RetrievalToolSupport.Serialize(value);

    private sealed class Carrier(ListDocumentsRetrievalTool owner, AiRetrievalToolContext context)
    {
        public async Task<string> Invoke(CancellationToken ct = default)
        {
            var call = new AiListDocumentsCall(context.Scope, context.AgentId, context.AgentVersionId,
                context.KnowledgeIds, context.Config, context.Budget);
            return await owner.ListDocumentsAsync(call, ct).ConfigureAwait(false);
        }
    }
}
