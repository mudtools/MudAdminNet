using FluentValidation;

using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Commands;

public sealed class AddAiKnowledgeCommandValidator : AbstractValidator<AddAiKnowledgeCommand>
{
    public AddAiKnowledgeCommandValidator()
    {
        RuleFor(x => x.Body.Name).NotEmpty().WithMessage("请输入知识库名称")
            .MaximumLength(100).WithMessage("知识库名称不能超过 100 个字符");
        RuleFor(x => x.Body.Description).MaximumLength(500).WithMessage("知识库描述不能超过 500 个字符");
        RuleFor(x => x.Body.EmbeddingModelKey).NotEmpty().WithMessage("请选择 Embedding 模型")
            .MaximumLength(100).WithMessage("Embedding 模型标识不能超过 100 个字符");
        RuleFor(x => x.Body.RerankModelKey).MaximumLength(100).WithMessage("重排模型标识不能超过 100 个字符");
        RuleFor(x => x.Body.VisualModelKey).MaximumLength(100).WithMessage("视觉模型标识不能超过 100 个字符");
        RuleFor(x => x.Body.TableRowsPerChunk).Must(rows => rows is null or (>= 0 and <= 1000))
            .WithMessage("表格行粒度必须在 1~1000 之间（留空或 0 表示自动整表）");
        RuleFor(x => x.Body.QueryExpansionModelKey).MaximumLength(100)
            .WithMessage("查询扩展模型标识不能超过 100 个字符");
        RuleFor(x => x.Body.DefaultOcrMode)
            .Must(mode => string.IsNullOrWhiteSpace(mode) || AiKnowledgeOcrMode.IsValid(mode))
            .WithMessage("解析档位只能是 Basic、Enhanced 或 Vision");
    }
}

public sealed class UpdateAiKnowledgeCommandValidator : AbstractValidator<UpdateAiKnowledgeCommand>
{
    public UpdateAiKnowledgeCommandValidator()
    {
        RuleFor(x => x.Body.Id).GreaterThan(0).WithMessage("知识库标识无效");
        RuleFor(x => x.Body.Version).GreaterThan(0).WithMessage("数据版本无效，请刷新后重试");
        RuleFor(x => x.Body.Name).NotEmpty().WithMessage("请输入知识库名称")
            .MaximumLength(100).WithMessage("知识库名称不能超过 100 个字符");
        RuleFor(x => x.Body.Description).MaximumLength(500).WithMessage("知识库描述不能超过 500 个字符");
        RuleFor(x => x.Body.EmbeddingModelKey).NotEmpty().WithMessage("请选择 Embedding 模型")
            .MaximumLength(100).WithMessage("Embedding 模型标识不能超过 100 个字符");
        RuleFor(x => x.Body.RerankModelKey).MaximumLength(100).WithMessage("重排模型标识不能超过 100 个字符");
        RuleFor(x => x.Body.VisualModelKey).MaximumLength(100).WithMessage("视觉模型标识不能超过 100 个字符");
        RuleFor(x => x.Body.TableRowsPerChunk).Must(rows => rows is null or (>= 0 and <= 1000))
            .WithMessage("表格行粒度必须在 1~1000 之间（留空或 0 表示自动整表）");
        RuleFor(x => x.Body.QueryExpansionModelKey).MaximumLength(100)
            .WithMessage("查询扩展模型标识不能超过 100 个字符");
        RuleFor(x => x.Body.DefaultOcrMode)
            .Must(mode => string.IsNullOrWhiteSpace(mode) || AiKnowledgeOcrMode.IsValid(mode))
            .WithMessage("解析档位只能是 Basic、Enhanced 或 Vision");
    }
}

public sealed class SetAiKnowledgeStatusCommandValidator : AbstractValidator<SetAiKnowledgeStatusCommand>
{
    public SetAiKnowledgeStatusCommandValidator()
    {
        RuleFor(x => x.Id).GreaterThan(0).WithMessage("知识库标识无效");
        RuleFor(x => x.Version).GreaterThan(0).WithMessage("数据版本无效，请刷新后重试");
    }
}

public sealed class DeleteAiKnowledgeCommandValidator : AbstractValidator<DeleteAiKnowledgeCommand>
{
    public DeleteAiKnowledgeCommandValidator()
    {
        RuleFor(x => x.Id).GreaterThan(0).WithMessage("知识库标识无效");
        RuleFor(x => x.Version).GreaterThan(0).WithMessage("数据版本无效，请刷新后重试");
    }
}

public sealed class UploadAiKnowledgeDocumentCommandValidator : AbstractValidator<UploadAiKnowledgeDocumentCommand>
{
    public UploadAiKnowledgeDocumentCommandValidator()
    {
        RuleFor(x => x.KnowledgeId).GreaterThan(0).WithMessage("知识库标识无效");
        RuleFor(x => x.FileName).NotEmpty().WithMessage("文件名不能为空")
            .MaximumLength(255).WithMessage("文件名不能超过 255 个字符");
        RuleFor(x => x.FileSize).GreaterThan(0).WithMessage("文件不能为空");
        RuleFor(x => x.Content).NotNull().WithMessage("文件内容不能为空");
        RuleFor(x => x.OcrMode)
            .Must(mode => string.IsNullOrWhiteSpace(mode) || AiKnowledgeOcrMode.IsValid(mode))
            .WithMessage("解析档位只能是 Basic、Enhanced 或 Vision");
    }
}

public sealed class ReprocessAiKnowledgeDocumentCommandValidator
    : AbstractValidator<ReprocessAiKnowledgeDocumentCommand>
{
    public ReprocessAiKnowledgeDocumentCommandValidator()
    {
        RuleFor(x => x.KnowledgeId).GreaterThan(0).WithMessage("知识库标识无效");
        RuleFor(x => x.DocumentId).GreaterThan(0).WithMessage("文档标识无效");
        RuleFor(x => x.OcrMode)
            .Must(mode => string.IsNullOrWhiteSpace(mode) || AiKnowledgeOcrMode.IsValid(mode))
            .WithMessage("解析档位只能是 Basic、Enhanced 或 Vision");
    }
}

public sealed class BatchReprocessAiKnowledgeDocumentsCommandValidator
    : AbstractValidator<BatchReprocessAiKnowledgeDocumentsCommand>
{
    public BatchReprocessAiKnowledgeDocumentsCommandValidator()
    {
        RuleFor(x => x.KnowledgeId).GreaterThan(0).WithMessage("知识库标识无效");
        RuleFor(x => x.DocumentIds).NotEmpty().WithMessage("请选择要重跑的文档");
        RuleFor(x => x.OcrMode)
            .Must(mode => string.IsNullOrWhiteSpace(mode) || AiKnowledgeOcrMode.IsValid(mode))
            .WithMessage("解析档位只能是 Basic、Enhanced 或 Vision");
    }
}

public sealed class RebuildAllAiKnowledgeIndexesCommandValidator
    : AbstractValidator<RebuildAllAiKnowledgeIndexesCommand>
{
    public RebuildAllAiKnowledgeIndexesCommandValidator()
    {
        RuleFor(x => x.OcrMode)
            .Must(mode => string.IsNullOrWhiteSpace(mode) || AiKnowledgeOcrMode.IsValid(mode))
            .WithMessage("解析档位只能是 Basic、Enhanced 或 Vision");
    }
}

public sealed class DeleteAiKnowledgeDocumentCommandValidator : AbstractValidator<DeleteAiKnowledgeDocumentCommand>
{
    public DeleteAiKnowledgeDocumentCommandValidator()
    {
        RuleFor(x => x.KnowledgeId).GreaterThan(0).WithMessage("知识库标识无效");
        RuleFor(x => x.DocumentId).GreaterThan(0).WithMessage("文档标识无效");
    }
}

public sealed class RequestAiKnowledgeDocumentCancelCommandValidator
    : AbstractValidator<RequestAiKnowledgeDocumentCancelCommand>
{
    public RequestAiKnowledgeDocumentCancelCommandValidator()
    {
        RuleFor(x => x.KnowledgeId).GreaterThan(0).WithMessage("知识库标识无效");
        RuleFor(x => x.DocumentId).GreaterThan(0).WithMessage("文档标识无效");
    }
}
