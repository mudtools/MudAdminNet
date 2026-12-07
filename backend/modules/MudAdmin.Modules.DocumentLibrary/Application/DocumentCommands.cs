using Mediator;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.Modules.DocumentLibrary.Dtos;

namespace MudAdmin.Modules.DocumentLibrary.Application;

public sealed record UploadDocumentCommand(string FileName, string? Name, string? ContentType, long Length,
    Stream Content, long CategoryId, IReadOnlyList<long> TagIds)
    : ICommand<long>, ITransactionalCommand, ICompensatingCommand
{
    private Func<Task>? _compensation;

    public void SetCompensation(Func<Task> compensation) => _compensation = compensation;

    public async Task CompensateAsync(CancellationToken ct = default)
    {
        var compensation = Interlocked.Exchange(ref _compensation, null);
        if (compensation is not null)
        {
            await compensation();
        }
    }
}

public sealed record UpdateDocumentCommand(DocumentUpdateBo Body) : ICommand<long>, ITransactionalCommand;
public sealed record PublishDocumentCommand(long Id, int Version) : ICommand<long>, ITransactionalCommand;
public sealed record ArchiveDocumentCommand(long Id, int Version) : ICommand<long>, ITransactionalCommand;
public sealed record MoveDocumentsCommand(DocumentBatchMoveBo Body) : ICommand<int>, ITransactionalCommand;
public sealed record DeleteDocumentsCommand(DocumentBatchBo Body) : ICommand<int>, ITransactionalCommand;
public sealed record RestoreDocumentsCommand(DocumentBatchBo Body) : ICommand<int>, ITransactionalCommand;
public sealed record PurgeDocumentsCommand(DocumentBatchBo Body) : ICommand<int>, ITransactionalCommand;
public sealed record ClearRecycleBinCommand : ICommand<int>, ITransactionalCommand;
public sealed record PurgeExpiredDocumentsCommand(int BatchSize) : ICommand<int>, ITransactionalCommand;

public sealed record CreateDocumentCategoryCommand(DocumentCategoryBo Body)
    : ICommand<long>, ITransactionalCommand;
public sealed record UpdateDocumentCategoryCommand(DocumentCategoryBo Body)
    : ICommand<long>, ITransactionalCommand;
public sealed record DeleteDocumentCategoryCommand(long Id) : ICommand<bool>, ITransactionalCommand;
public sealed record CreateDocumentTagCommand(DocumentTagBo Body) : ICommand<long>, ITransactionalCommand;
public sealed record UpdateDocumentTagCommand(DocumentTagBo Body) : ICommand<long>, ITransactionalCommand;
public sealed record DeleteDocumentTagCommand(long Id) : ICommand<bool>, ITransactionalCommand;
public sealed record SaveDocumentGrantsCommand(long DocumentId, SaveResourceGrantsBo Body)
    : ICommand<int>, ITransactionalCommand;

public sealed record CreateDocumentShareCommand(CreateDocumentShareBo Body)
    : ICommand<DocumentShareCreatedVo>, ITransactionalCommand;
public sealed record RenewDocumentShareCommand(long Id, DocumentShareRenewBo Body)
    : ICommand<DocumentShareCreatedVo>, ITransactionalCommand;
public sealed record CancelDocumentShareCommand(long Id, int Version) : ICommand<bool>, ITransactionalCommand;
public sealed record DeleteDocumentShareCommand(long Id) : ICommand<bool>, ITransactionalCommand;
public sealed record AddDocumentFavoriteCommand(long DocumentId) : ICommand<bool>, ITransactionalCommand;
public sealed record RemoveDocumentFavoriteCommand(long DocumentId) : ICommand<bool>, ITransactionalCommand;
/// <summary>
/// 读取文档内容（预览/下载/AI 读取共用）：
/// <see cref="AuditAction"/> 为空时按 <see cref="Download"/> 推导 Preview/Download；
/// AI 读取传 <c>AiRead</c>，不新增平行的读取 Handler（docs/PRD/PRD-AI文档工具能力完善-v1.0.md F2）。
/// </summary>
public sealed record ReadDocumentContentCommand(long DocumentId, bool Download, string? Ip, string? UserAgent,
    bool IncludeDeleted = false, string? AuditAction = null)
    : ICommand<DocumentContentResult?>, ITransactionalCommand;

/// <summary>读取结果：文件流 + 文档元数据，供控制器与 AI 读取共用，避免 AI 侧二次查库。</summary>
public sealed record DocumentContentResult(DocumentStoredFile File, Document Document);
public sealed record ReadDocumentShareContentCommand(DocumentShareContentBo Body, string? Ip, string? UserAgent)
    : ICommand<DocumentStoredFile?>, ITransactionalCommand;

/// <summary>
/// AI 生成文档（受控流程，不走工具）：内容由模型产出，写入由用户显式触发；
/// 沿用上传链路（扩展名白名单 + OSS 写入补偿 + 草稿态），生成结果默认 Draft。
/// </summary>
public sealed record GenerateDocumentCommand(DocumentGenerateBo Body)
    : ICommand<long>, ITransactionalCommand, ICompensatingCommand
{
    private Func<Task>? _compensation;

    public void SetCompensation(Func<Task> compensation) => _compensation = compensation;

    public async Task CompensateAsync(CancellationToken ct = default)
    {
        var compensation = Interlocked.Exchange(ref _compensation, null);
        if (compensation is not null)
        {
            await compensation();
        }
    }
}
public sealed record ReadDocumentBatchCommand(IReadOnlyList<long> DocumentIds, string? Ip = null,
    string? UserAgent = null) : ICommand<IReadOnlyList<DocumentStoredFile>>, ITransactionalCommand;
public sealed record ImportDocumentsToKnowledgeCommand(DocumentBatchKnowledgeImportBo Body)
    : ICommand<DocumentBatchKnowledgeImportVo>, ITransactionalCommand;

/// <summary>批量导入容量上限：处理器与校验器共用同一组常量，避免两处魔法数漂移。</summary>
public static class DocumentKnowledgeImportLimits
{
    /// <summary>单次可导入的文档上限（与知识库选择器上限一致）。</summary>
    public const int MaxDocuments = 100;

    /// <summary>单次可选的目标知识库上限（沿用既有导入校验口径）。</summary>
    public const int MaxKnowledgeLibraries = 50;
}
public sealed record CleanupDocumentAccessLogsCommand(int BatchSize) : ICommand<int>, ITransactionalCommand;
