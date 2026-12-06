using Mediator;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.DocumentLibrary.Dtos;

namespace MudAdmin.Modules.DocumentLibrary.Application;

/// <summary>
/// 文档草稿写入端口实现（docs/PRD/PRD-AI文档工具能力完善-v1.0.md §4.5）：
/// 只做“契约 DTO → 既有生成命令”的转换，分类兜底、扩展名白名单、OSS 补偿与草稿态
/// 全部由 <see cref="GenerateDocumentCommandHandler"/> 负责，不写第二套生成实现。
/// </summary>
public sealed class DocumentDraftWriter(IMediator mediator) : IDocumentDraftWriter
{
    /// <inheritdoc />
    public async Task<long> WriteAsync(DocumentDraftRequest request, CancellationToken ct = default)
    {
        var body = new DocumentGenerateBo
        {
            Title = request.Title,
            Format = request.Format,
            Markdown = request.Markdown,
            CategoryId = request.CategoryId,
            TagIds = request.TagIds,
            Tables = request.Tables
                .Select(table => new DocumentGenerateSheetBo
                {
                    SheetName = table.SheetName ?? string.Empty,
                    Headers = table.Headers,
                    Rows = table.Rows
                })
                .ToList()
        };
        return await mediator.Send(new GenerateDocumentCommand(body), ct);
    }
}
