using FluentValidation;

using MudAdmin.Modules.DocumentLibrary.Application;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.Modules.DocumentLibrary.Dtos;

namespace MudAdmin.Modules.DocumentLibrary.Application.Validators;

public sealed class UploadDocumentCommandValidator : AbstractValidator<UploadDocumentCommand>
{
    public UploadDocumentCommandValidator()
    {
        RuleFor(x => x.FileName).NotEmpty().MaximumLength(255);
        RuleFor(x => x.Name).MaximumLength(255).When(x => x.Name is not null);
        RuleFor(x => x.ContentType).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Length).GreaterThan(0);
        RuleFor(x => x.CategoryId).GreaterThan(0);
        RuleFor(x => x.Content).NotNull();
    }
}

public sealed class UpdateDocumentCommandValidator : AbstractValidator<UpdateDocumentCommand>
{
    public UpdateDocumentCommandValidator()
    {
        RuleFor(x => x.Body.Id).GreaterThan(0);
        RuleFor(x => x.Body.Version).GreaterThan(0);
        RuleFor(x => x.Body.Name).NotEmpty().MaximumLength(255);
        RuleFor(x => x.Body.CategoryId).GreaterThan(0);
    }
}

public sealed class DocumentBatchMoveBoValidator : AbstractValidator<DocumentBatchMoveBo>
{
    public DocumentBatchMoveBoValidator()
    {
        RuleFor(x => x.Ids).NotEmpty().Must(ids => ids.Count <= 50);
        RuleFor(x => x.CategoryId).GreaterThan(0);
    }
}

public sealed class DocumentBatchBoValidator : AbstractValidator<DocumentBatchBo>
{
    public DocumentBatchBoValidator()
    {
        RuleFor(x => x.Ids).NotEmpty().Must(ids => ids.Count <= 50);
        RuleForEach(x => x.Ids).GreaterThan(0);
    }
}

public sealed class DocumentCategoryBoValidator : AbstractValidator<DocumentCategoryBo>
{
    public DocumentCategoryBoValidator()
    {
        RuleFor(x => x.ParentId).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Color).MaximumLength(32);
        RuleFor(x => x.Icon).MaximumLength(100);
        RuleFor(x => x.Description).MaximumLength(500);
    }
}

public sealed class CreateDocumentCategoryCommandValidator : AbstractValidator<CreateDocumentCategoryCommand>
{
    public CreateDocumentCategoryCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new DocumentCategoryBoValidator());
    }
}

public sealed class UpdateDocumentCategoryCommandValidator : AbstractValidator<UpdateDocumentCategoryCommand>
{
    public UpdateDocumentCategoryCommandValidator()
    {
        RuleFor(x => x.Body.Id).GreaterThan(0);
        RuleFor(x => x.Body.Version).GreaterThan(0);
        RuleFor(x => x.Body).SetValidator(new DocumentCategoryBoValidator());
    }
}

public sealed class DocumentTagBoValidator : AbstractValidator<DocumentTagBo>
{
    public DocumentTagBoValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(50);
        RuleFor(x => x.Color).MaximumLength(32);
    }
}

public sealed class CreateDocumentTagCommandValidator : AbstractValidator<CreateDocumentTagCommand>
{
    public CreateDocumentTagCommandValidator() => RuleFor(x => x.Body).SetValidator(new DocumentTagBoValidator());
}

public sealed class UpdateDocumentTagCommandValidator : AbstractValidator<UpdateDocumentTagCommand>
{
    public UpdateDocumentTagCommandValidator()
    {
        RuleFor(x => x.Body.Id).GreaterThan(0);
        RuleFor(x => x.Body).SetValidator(new DocumentTagBoValidator());
    }
}

public sealed class SetDocumentPermissionsBoValidator : AbstractValidator<SetDocumentPermissionsBo>
{
    public SetDocumentPermissionsBoValidator()
    {
        RuleFor(x => x.Version).GreaterThan(0);
        RuleFor(x => x.Permissions).NotNull().Must(items => items.Count <= 200);
        RuleForEach(x => x.Permissions).SetValidator(new DocumentPermissionBoValidator());
    }
}

public sealed class DocumentPermissionBoValidator : AbstractValidator<DocumentPermissionBo>
{
    public DocumentPermissionBoValidator()
    {
        RuleFor(x => x.SubjectType).Must(value => value is DocumentPermissionSubjects.User
            or DocumentPermissionSubjects.Dept or DocumentPermissionSubjects.Role);
        RuleFor(x => x.SubjectId).GreaterThan(0);
    }
}

public sealed class CreateDocumentShareBoValidator : AbstractValidator<CreateDocumentShareBo>
{
    public CreateDocumentShareBoValidator()
    {
        RuleFor(x => x.DocumentId).GreaterThan(0);
        RuleFor(x => x.Password).MaximumLength(64);
        RuleFor(x => x.ExpireDays).GreaterThan(0).When(x => x.ExpireDays.HasValue);
        RuleFor(x => x.MaxVisit).GreaterThan(0).When(x => x.MaxVisit.HasValue);
    }
}

public sealed class ResolveDocumentShareBoValidator : AbstractValidator<ResolveDocumentShareBo>
{
    public ResolveDocumentShareBoValidator()
    {
        RuleFor(x => x.Code).NotEmpty().Length(22).Matches("^[A-Za-z0-9_-]+$");
        RuleFor(x => x.Password).MaximumLength(64);
    }
}

public sealed class DocumentShareContentBoValidator : AbstractValidator<DocumentShareContentBo>
{
    public DocumentShareContentBoValidator()
    {
        RuleFor(x => x.Code).NotEmpty().Length(22).Matches("^[A-Za-z0-9_-]+$");
        RuleFor(x => x.Password).MaximumLength(64);
    }
}

public sealed class ReadDocumentShareContentCommandValidator
    : AbstractValidator<ReadDocumentShareContentCommand>
{
    public ReadDocumentShareContentCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new DocumentShareContentBoValidator());
    }
}

public sealed class ReadDocumentBatchCommandValidator : AbstractValidator<ReadDocumentBatchCommand>
{
    public ReadDocumentBatchCommandValidator()
    {
        RuleFor(x => x.DocumentIds).NotEmpty().Must(ids => ids.Count <= 50);
        RuleForEach(x => x.DocumentIds).GreaterThan(0);
    }
}

public sealed class ImportDocumentToKnowledgeCommandValidator
    : AbstractValidator<ImportDocumentToKnowledgeCommand>
{
    public ImportDocumentToKnowledgeCommandValidator()
    {
        RuleFor(x => x.DocumentId).GreaterThan(0);
        RuleFor(x => x.KnowledgeIds).NotEmpty().Must(ids => ids.Count <= 50);
        RuleForEach(x => x.KnowledgeIds).GreaterThan(0);
    }
}
