using System.Text.Json;
using System.Text.Json.Serialization;

using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 生成 xlsx 时的一个工作表（与文档中心既有生成请求同构）。
/// </summary>
public sealed record DocumentDraftTable(
    [property: JsonPropertyName("sheetName")] string? SheetName,
    [property: JsonPropertyName("headers")] IReadOnlyList<string> Headers,
    [property: JsonPropertyName("rows")] IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>
/// 文档草稿请求（M4 提议 + 确认）：由 AI 工具暂存于 <c>sys_ai_tool_action.payload_json</c>，
/// 用户确认后由 <see cref="IDocumentDraftWriter"/> 交给文档中心既有生成命令执行。
/// </summary>
public sealed record DocumentDraftRequest(
    [property: JsonPropertyName("format")] string Format,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("markdown")] string? Markdown,
    [property: JsonPropertyName("categoryId")] long CategoryId,
    [property: JsonPropertyName("tagIds")] IReadOnlyList<long> TagIds,
    [property: JsonPropertyName("tables")] IReadOnlyList<DocumentDraftTable> Tables);

/// <summary>
/// 草稿请求的序列化口径：写入端（AI 适配器）与读取端（确认端点/命令）必须共用同一组选项，
/// 避免 PascalCase/camelCase 不一致导致确认时反序列化为空。
/// </summary>
public static class DocumentDraftPayload
{
    /// <summary>统一 JSON 选项（Web 默认：camelCase + 忽略大小写）</summary>
    public static readonly JsonSerializerOptions SerializerOptions = JsonDefaults.Web;

    /// <summary>序列化为持久化载荷</summary>
    public static string Serialize(DocumentDraftRequest request)
        => JsonSerializer.Serialize(request, SerializerOptions);

    /// <summary>反序列化载荷；内容损坏返回 null（由调用方给出可读错误）</summary>
    public static DocumentDraftRequest? Deserialize(string? payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<DocumentDraftRequest>(payloadJson, SerializerOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// 文档草稿写入端口（契约）：实现位于 DocumentLibrary 模块，内部复用既有
/// <c>GenerateDocumentCommand</c>（分类兜底、扩展名白名单、OSS 补偿、草稿态）。
/// <para>
/// 只由用户确认端点调用；AI 适配器<b>不得</b>直接调用，模型只能提议。
/// 未注册实现（模块被裁剪）时确认端点应返回可读错误，而不是写半成品。
/// </para>
/// </summary>
public interface IDocumentDraftWriter
{
    /// <summary>按草稿请求生成文档并返回文档 ID（草稿态）</summary>
    Task<long> WriteAsync(DocumentDraftRequest request, CancellationToken ct = default);
}
