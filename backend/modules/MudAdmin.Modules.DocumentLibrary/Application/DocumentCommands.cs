using Mediator;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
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
public sealed record ReadDocumentContentCommand(long DocumentId, bool Download, string? Ip, string? UserAgent,
    bool IncludeDeleted = false)
    : ICommand<DocumentStoredFile?>, ITransactionalCommand;
public sealed record ReadDocumentShareContentCommand(DocumentShareContentBo Body, string? Ip, string? UserAgent)
    : ICommand<DocumentStoredFile?>, ITransactionalCommand;
public sealed record ReadDocumentBatchCommand(IReadOnlyList<long> DocumentIds, string? Ip = null,
    string? UserAgent = null) : ICommand<IReadOnlyList<DocumentStoredFile>>, ITransactionalCommand;
public sealed record ImportDocumentToKnowledgeCommand(long DocumentId, IReadOnlyList<long> KnowledgeIds)
    : ICommand<long>, ITransactionalCommand;
public sealed record CleanupDocumentAccessLogsCommand(int BatchSize) : ICommand<int>, ITransactionalCommand;
