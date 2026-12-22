using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Application.Indexing;

/// <summary>单次索引运行上下文：每次 <c>IndexAsync</c> 独立创建，跨阶段只通过它传递任务级状态。</summary>
public sealed class AiKnowledgeIndexRunContext(long documentId, CancellationToken cancellationToken)
{
    public long DocumentId { get; } = documentId;

    public CancellationToken CancellationToken { get; } = cancellationToken;

    public AiKnowledgeDocument Document { get; set; } = null!;

    public AiKnowledgeRow Knowledge { get; set; } = null!;

    public AiKnowledgeIndexLease Lease { get; set; } = null!;

    public AiKnowledgeIndexProgress.Plan Plan { get; set; }

    public DocumentOcrFailureKind OcrFailureKind { get; set; } = DocumentOcrFailureKind.None;

    public string Digest { get; set; } = string.Empty;
}

/// <summary>租约协调结果：抢占成功带文档/知识库/租约，抢占失败带可选的终态失败通知。</summary>
public sealed record IndexClaimOutcome(
    AiKnowledgeDocument? Document,
    AiKnowledgeRow? Knowledge,
    AiKnowledgeIndexLease? Lease,
    IndexFailureNotice? FailureNotice)
{
    public bool Claimed => Lease is not null && Document is not null && Knowledge is not null;
}

/// <summary>重试耗尽后的失败通知载荷（仅已确定 Failed 时产生）。</summary>
public sealed record IndexFailureNotice(AiKnowledgeDocument Document, AiKnowledgeRow Knowledge, string Reason);

/// <summary>文档准备结果：复用命中时 <see cref="Extracted"/> 为空且携带上一代分段；<see cref="MediaMetaJson"/> 为本代媒体元数据（复用时为 null）。</summary>
public sealed record PreparedDocument(
    AiRagOptions Rag,
    string Digest,
    DocumentTextResult? Extracted,
    IReadOnlyList<AiKnowledgeReusableChunk>? ReusableChunks,
    string? MediaMetaJson = null,
    IReadOnlyList<DocumentMediaRef>? MediaRefs = null);

/// <summary>索引期文本注记合并：空串视为缺省，非空以分号连接。</summary>
public static class IndexingText
{
    public static string? CombineNotes(string? first, string? second)
    {
        if (string.IsNullOrWhiteSpace(first))
        {
            return string.IsNullOrWhiteSpace(second) ? null : second;
        }
        return string.IsNullOrWhiteSpace(second) ? first : $"{first}；{second}";
    }
}

/// <summary>按异常链类型名与关键字识别连接/超时/死锁类瞬态故障（模块禁引用驱动）。</summary>
internal static class IndexFailureClassifier
{
    public static bool IsTransientInfrastructureFailure(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is TimeoutException)
            {
                return true;
            }
            var message = current.Message;
            if (message.Contains("Connection must be Open", StringComparison.OrdinalIgnoreCase)
                || message.Contains("current state is Broken", StringComparison.OrdinalIgnoreCase)
                || message.Contains("Lost connection", StringComparison.OrdinalIgnoreCase)
                || message.Contains("Connection reset", StringComparison.OrdinalIgnoreCase)
                || message.Contains("connection is not open", StringComparison.OrdinalIgnoreCase)
                || message.Contains("Deadlock", StringComparison.OrdinalIgnoreCase)
                || message.Contains("lock wait timeout", StringComparison.OrdinalIgnoreCase)
                || message.Contains("Command Timeout", StringComparison.OrdinalIgnoreCase)
                || message.Contains("Timeout expired", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            var typeName = current.GetType().FullName;
            if (typeName is not null
                && (typeName.StartsWith("MySqlConnector.", StringComparison.Ordinal)
                    || typeName.StartsWith("MySql.Data.", StringComparison.Ordinal)
                    || typeName.StartsWith("Npgsql.", StringComparison.Ordinal)
                    || typeName.StartsWith("Microsoft.Data.SqlClient.", StringComparison.Ordinal))
                && (message.Contains("connection", StringComparison.OrdinalIgnoreCase)
                    || message.Contains("timeout", StringComparison.OrdinalIgnoreCase)
                    || message.Contains("broken", StringComparison.OrdinalIgnoreCase)
                    || message.Contains("reset", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }
        return false;
    }
}

/// <summary>
/// 按异常链消息识别「输入超出模型窗口」类故障（端口未定义专用异常类型，只能按上游文案判定）。
/// 命中后索引侧按递减预算截断重发；判据集中在此，避免关键字散落各处。
/// </summary>
internal static class EmbeddingFailureClassifier
{
    private static readonly string[] OversizeKeywords =
    [
        "context length",
        "maximum context",
        "max context",
        "input is too long",
        "input too long",
        "too many tokens",
        "tokens exceed",
        "exceeds the maximum",
        "reduce the length",
        "请求体过大",
        "输入过长",
        "超出模型窗口"
    ];

    public static bool IsInputTooLong(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            var message = current.Message;
            if (OversizeKeywords.Any(keyword => message.Contains(keyword, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }
        return false;
    }
}

/// <summary>用户主动取消的控制流异常：只用于跳出索引流程，绝不写文档失败。</summary>
internal sealed class IndexCanceledException : Exception
{
}
