using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.Ai;

/// <summary>
/// 文档生成提案执行器：把确认端点的载荷交回文档中心既有草稿写入端口（行为与原内联逻辑等价）。
/// 文档模块被裁剪时 <paramref name="writer"/> 为空，执行返回可读错误而不是写半成品。
/// </summary>
public sealed class DocumentToolActionExecutor(IDocumentDraftWriter? writer = null) : IAiToolActionExecutor
{
    /// <inheritdoc />
    public string ToolKey => AiToolKeys.Business("propose_document");

    /// <inheritdoc />
    public async Task<AiToolActionResult> ExecuteAsync(string payloadJson, CancellationToken ct = default)
    {
        var payload = DocumentDraftPayload.Deserialize(payloadJson)
                      ?? throw new ServiceException("提案内容已损坏，请重新生成");
        if (writer is null)
        {
            return new AiToolActionResult(false, "文档模块未启用，无法生成文档");
        }

        var documentId = await writer.WriteAsync(payload, ct);
        return new AiToolActionResult(true, $"文档已生成并保存到文档中心（id={documentId}）",
            documentId.ToString(global::System.Globalization.CultureInfo.InvariantCulture));
    }
}
