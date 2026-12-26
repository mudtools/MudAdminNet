using FluentValidation;

using MudAdmin.Modules.AiKnowledge.Application.OcrProofread;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;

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

public sealed class SaveAiKnowledgeProofreadPageCommandValidator
    : AbstractValidator<SaveAiKnowledgeProofreadPageCommand>
{
    public SaveAiKnowledgeProofreadPageCommandValidator()
    {
        RuleFor(x => x.KnowledgeId).GreaterThan(0).WithMessage("知识库标识无效");
        RuleFor(x => x.DocumentId).GreaterThan(0).WithMessage("文档标识无效");
        RuleFor(x => x.Page).GreaterThan(0).WithMessage("页码必须大于 0");
        RuleFor(x => x.Body).NotNull().WithMessage("校对草稿内容不能为空");
        RuleFor(x => x.Body.Version).GreaterThanOrEqualTo(1).WithMessage("数据版本无效，请刷新后重试");
        RuleFor(x => x.Body.Items).NotNull().WithMessage("校对行不能为空");
        RuleFor(x => x.Body.Items.Count)
            .LessThanOrEqualTo(AiKnowledgeOcrProofreadShape.MaxItemsPerPage)
            .WithMessage(
                $"单页校对行数不能超过 {AiKnowledgeOcrProofreadShape.MaxItemsPerPage}");
        RuleForEach(x => x.Body.Items).SetValidator(new ProofreadItemBoValidator());
    }
}

public sealed class ProofreadItemBoValidator : AbstractValidator<ProofreadItemBo>
{
    public ProofreadItemBoValidator()
    {
        RuleFor(x => x.ItemType).NotEmpty().WithMessage("校对项类型不能为空")
            .Must(type => type is AiKnowledgeOcrProofreadShape.LineItemType
                or AiKnowledgeOcrProofreadShape.LockedSectionItemType)
            .WithMessage("校对项类型只能是 line 或 lockedSection");
        RuleFor(x => x.Text ?? string.Empty).MaximumLength(
                AiKnowledgeOcrProofreadShape.MaxLineTextLength)
            .WithMessage(
                $"单行文本不能超过 {AiKnowledgeOcrProofreadShape.MaxLineTextLength} 个字符");
        RuleFor(x => x.OriginLineIds.Count)
            .LessThanOrEqualTo(AiKnowledgeOcrProofreadShape.MaxOriginLineIdsPerItem)
            .WithMessage(
                $"单行归并的基线行数不能超过 {AiKnowledgeOcrProofreadShape.MaxOriginLineIdsPerItem}");
    }
}

public sealed class PublishAiKnowledgeProofreadCommandValidator
    : AbstractValidator<PublishAiKnowledgeProofreadCommand>
{
    public PublishAiKnowledgeProofreadCommandValidator()
    {
        RuleFor(x => x.KnowledgeId).GreaterThan(0).WithMessage("知识库标识无效");
        RuleFor(x => x.DocumentId).GreaterThan(0).WithMessage("文档标识无效");
        RuleFor(x => x.Body).NotNull().WithMessage("请求内容不能为空");
        RuleFor(x => x.Body.Version).GreaterThanOrEqualTo(1).WithMessage("数据版本无效，请刷新后重试");
    }
}

public sealed class DiscardAiKnowledgeProofreadDraftCommandValidator
    : AbstractValidator<DiscardAiKnowledgeProofreadDraftCommand>
{
    public DiscardAiKnowledgeProofreadDraftCommandValidator()
    {
        RuleFor(x => x.KnowledgeId).GreaterThan(0).WithMessage("知识库标识无效");
        RuleFor(x => x.DocumentId).GreaterThan(0).WithMessage("文档标识无效");
        RuleFor(x => x.Body).NotNull().WithMessage("请求内容不能为空");
        RuleFor(x => x.Body.Version).GreaterThanOrEqualTo(1).WithMessage("数据版本无效，请刷新后重试");
    }
}

public sealed class RestoreMachineProofreadCommandValidator
    : AbstractValidator<RestoreMachineProofreadCommand>
{
    public RestoreMachineProofreadCommandValidator()
    {
        RuleFor(x => x.KnowledgeId).GreaterThan(0).WithMessage("知识库标识无效");
        RuleFor(x => x.DocumentId).GreaterThan(0).WithMessage("文档标识无效");
        RuleFor(x => x.Body).NotNull().WithMessage("请求内容不能为空");
        RuleFor(x => x.Body.Version).GreaterThanOrEqualTo(1).WithMessage("数据版本无效，请刷新后重试");
    }
}

public sealed class MarkAiKnowledgeProofreadPageReviewedCommandValidator
    : AbstractValidator<MarkAiKnowledgeProofreadPageReviewedCommand>
{
    public MarkAiKnowledgeProofreadPageReviewedCommandValidator()
    {
        RuleFor(x => x.KnowledgeId).GreaterThan(0).WithMessage("知识库标识无效");
        RuleFor(x => x.DocumentId).GreaterThan(0).WithMessage("文档标识无效");
        RuleFor(x => x.Body).NotNull().WithMessage("请求内容不能为空");
        RuleFor(x => x.Body.Version).GreaterThanOrEqualTo(1).WithMessage("数据版本无效，请刷新后重试");
        RuleFor(x => x.Body.Page).GreaterThan(0).WithMessage("页码必须大于 0");
    }
}

public sealed class CreateAiKnowledgeChunkPipelineCommandValidator
    : AbstractValidator<CreateAiKnowledgeChunkPipelineCommand>
{
    public CreateAiKnowledgeChunkPipelineCommandValidator()
    {
        RuleFor(x => x.KnowledgeId).GreaterThan(0).WithMessage("知识库标识无效");
        RuleFor(x => x.Body).NotNull().WithMessage("请求内容不能为空");
        RuleFor(x => x.Body.Name).NotEmpty().WithMessage("请输入切块管线名称")
            .MaximumLength(AiKnowledgeChunkPipeline.MaxNameLength)
            .WithMessage($"切块管线名称不能超过 {AiKnowledgeChunkPipeline.MaxNameLength} 个字符");
        RuleFor(x => x.Body.Kind).NotEmpty().WithMessage("请选择切块管线种类")
            .Must(kind => kind is AiKnowledgeChunkPipeline.KindTemplate or AiKnowledgeChunkPipeline.KindDsl)
            .WithMessage("切块管线种类只能是 template 或 dsl");
        RuleFor(x => x.Body.ChunkingPreset).MaximumLength(50).WithMessage("分块预设无效");
        RuleFor(x => x.Body.ChunkOverlapPercent).InclusiveBetween(0, 50).WithMessage("重叠百分比必须在 0~50 之间");
        RuleFor(x => x.Body.TableRowsPerChunk)
            .Must(rows => rows is null or (>= 1 and <= 1000))
            .WithMessage("表格行粒度必须在 1~1000 之间");
        RuleFor(x => x.Body.DslJson).MaximumLength(AiKnowledgeChunkPipeline.MaxDslLength)
            .WithMessage($"DSL 定义不能超过 {AiKnowledgeChunkPipeline.MaxDslLength} 个字符");
    }
}

public sealed class BindAiKnowledgeChunkPipelineCommandValidator
    : AbstractValidator<BindAiKnowledgeChunkPipelineCommand>
{
    public BindAiKnowledgeChunkPipelineCommandValidator()
    {
        RuleFor(x => x.KnowledgeId).GreaterThan(0).WithMessage("知识库标识无效");
        RuleFor(x => x.Body).NotNull().WithMessage("请求内容不能为空");
        RuleFor(x => x.Body.Version).GreaterThanOrEqualTo(1).WithMessage("数据版本无效，请刷新后重试");
    }
}

public sealed class ReplaceAiKnowledgeDocumentManualBoundariesCommandValidator
    : AbstractValidator<ReplaceAiKnowledgeDocumentManualBoundariesCommand>
{
    public ReplaceAiKnowledgeDocumentManualBoundariesCommandValidator()
    {
        RuleFor(x => x.KnowledgeId).GreaterThan(0).WithMessage("知识库标识无效");
        RuleFor(x => x.DocumentId).GreaterThan(0).WithMessage("文档标识无效");
        RuleFor(x => x.Body).NotNull().WithMessage("请求内容不能为空");
        RuleFor(x => x.Body.BoundariesJson).MaximumLength(AiKnowledgeDocument.MaxManualBoundariesLength)
            .WithMessage($"人工切块边界不能超过 {AiKnowledgeDocument.MaxManualBoundariesLength} 个字符");
    }
}
