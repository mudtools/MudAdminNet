using FluentValidation;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Application.System;

/// <summary>AI 模型参数校验：标量规则在入参层拦截，最终组合不变量由实体在更新后再次校验。</summary>
public sealed class SysAiModelBoValidator : AbstractValidator<SysAiModelBo>
{
    public SysAiModelBoValidator()
    {
        RuleFor(x => x.ModelType)
            .Must(value => value is null || SysAiModel.IsValidModelType(value))
            .WithMessage("模型类型仅支持 Chat、Embedding、Rerank");
        RuleFor(x => x.ModelKey)
            .MaximumLength(SysAiModel.MaxModelKeyLength).WithMessage("模型标识过长")
            .When(x => !string.IsNullOrWhiteSpace(x.ModelKey));
        RuleFor(x => x.DisplayName)
            .MaximumLength(SysAiModel.MaxDisplayNameLength).WithMessage("展示名过长")
            .When(x => !string.IsNullOrWhiteSpace(x.DisplayName));
        RuleFor(x => x.Provider)
            .MaximumLength(SysAiModel.MaxProviderLength).WithMessage("供应商标识过长")
            .When(x => !string.IsNullOrWhiteSpace(x.Provider));
        RuleFor(x => x.BaseUrl)
            .MaximumLength(SysAiModel.MaxBaseUrlLength).WithMessage("模型端点过长")
            .When(x => !string.IsNullOrWhiteSpace(x.BaseUrl));
        RuleFor(x => x.ModelName)
            .MaximumLength(SysAiModel.MaxModelNameLength).WithMessage("上游模型名过长")
            .When(x => !string.IsNullOrWhiteSpace(x.ModelName));
        RuleFor(x => x.SystemPrompt)
            .MaximumLength(SysAiModel.MaxSystemPromptLength).WithMessage("模型指令过长")
            .When(x => !string.IsNullOrWhiteSpace(x.SystemPrompt));
        RuleFor(x => x.Remark)
            .MaximumLength(SysAiModel.MaxRemarkLength).WithMessage("备注过长")
            .When(x => !string.IsNullOrWhiteSpace(x.Remark));
        RuleFor(x => x.ReasoningEffort)
            .Must(IsReasoningEffort).WithMessage("推理档位仅支持 none、low、medium、high、extra_high");
        RuleFor(x => x.ReasoningOutput)
            .Must(IsReasoningOutput).WithMessage("思考输出仅支持 none、summary、full");
        RuleFor(x => x.Temperature)
            .InclusiveBetween(0d, 2d).WithMessage("采样温度必须在 0 到 2 之间");
        RuleFor(x => x.TopP)
            .ExclusiveBetween(0d, 1d).WithMessage("核采样概率 TopP 必须大于 0 且不超过 1");
        RuleFor(x => x.MaxOutputTokens)
            .GreaterThan(0).WithMessage("最大输出 token 数必须大于 0");
        RuleFor(x => x.Dimension)
            .GreaterThan(0).WithMessage("输出维度必须大于 0");
        RuleFor(x => x.TokenizerAssetId)
            .MaximumLength(SysAiModel.MaxTokenizerAssetIdLength).WithMessage("分词资产标识过长")
            .When(x => !string.IsNullOrWhiteSpace(x.TokenizerAssetId));
        RuleFor(x => x.MaxTokens)
            .GreaterThan(0).WithMessage("Embedding 输入窗口必须大于 0")
            .LessThanOrEqualTo(SysAiModel.MaxEmbeddingMaxTokens).WithMessage("Embedding 输入窗口过大");
        RuleFor(x => x.BatchSize)
            .InclusiveBetween(SysAiModel.MinEmbeddingBatchSize, SysAiModel.MaxEmbeddingBatchSize)
            .WithMessage($"Embedding 单批条数必须在 {SysAiModel.MinEmbeddingBatchSize} 到 {SysAiModel.MaxEmbeddingBatchSize} 之间");
        RuleFor(x => x.SupportsTools)
            .Must(IsFlag).WithMessage("工具能力位只能为 Y 或 N");
        RuleFor(x => x.SupportsVision)
            .Must(IsFlag).WithMessage("视觉能力位只能为 Y 或 N");
        RuleFor(x => x.SupportsStructuredOutput)
            .Must(IsFlag).WithMessage("结构化输出能力位只能为 Y 或 N");
        RuleFor(x => x.SupportsReasoning)
            .Must(IsFlag).WithMessage("推理能力位只能为 Y 或 N");
        RuleFor(x => x.IsDefault)
            .Must(IsFlag).WithMessage("默认标记只能为 Y 或 N");
        RuleFor(x => x.Status)
            .Must(static value => string.IsNullOrWhiteSpace(value)
                || value.Trim() is SystemConstants.Normal or SystemConstants.Disable)
            .WithMessage("模型状态只支持 0（启用）或 1（停用）");

        RuleFor(x => x)
            .Must(x => !IsNonChat(x.ModelType)
                || (x.Temperature is null && x.TopP is null && x.MaxOutputTokens is null))
            .WithMessage("仅 Chat 模型可配置采样参数");
        RuleFor(x => x)
            .Must(x => !IsNonChat(x.ModelType)
                || (!IsYes(x.SupportsTools) && !IsYes(x.SupportsVision)
                    && !IsYes(x.SupportsStructuredOutput) && !IsYes(x.SupportsReasoning)))
            .WithMessage("仅 Chat 模型可启用工具、视觉、结构化输出或推理能力");
        RuleFor(x => x)
            .Must(x => !HasModelType(x.ModelType) || IsEmbedding(x.ModelType) || x.Dimension is null)
            .WithMessage("仅 Embedding 模型可配置输出维度");
        RuleFor(x => x)
            .Must(x => !HasModelType(x.ModelType) || IsEmbedding(x.ModelType)
                || (string.IsNullOrWhiteSpace(x.TokenizerAssetId) && x.MaxTokens is null && x.BatchSize is null))
            .WithMessage("仅 Embedding 模型可配置分词资产、输入窗口与单批条数");
        RuleFor(x => x)
            .Must(x => !IsNonChat(x.ModelType)
                || (string.IsNullOrWhiteSpace(x.ReasoningEffort) && string.IsNullOrWhiteSpace(x.ReasoningOutput)))
            .WithMessage("仅 Chat 模型可配置推理档位与思考输出");
    }

    private static bool IsReasoningEffort(string? value)
        => string.IsNullOrWhiteSpace(value)
            || AiReasoningEfforts.IsValid(value.Trim().ToLowerInvariant());

    private static bool IsReasoningOutput(string? value)
        => string.IsNullOrWhiteSpace(value)
            || AiReasoningOutputs.IsValid(value.Trim().ToLowerInvariant());

    private static bool HasModelType(string? value)
        => !string.IsNullOrWhiteSpace(value);

    private static bool IsEmbedding(string? value)
        => string.Equals(value?.Trim(), SysAiModel.EmbeddingModelType, StringComparison.OrdinalIgnoreCase);

    private static bool IsNonChat(string? value)
        => HasModelType(value)
            && !string.Equals(value!.Trim(), SysAiModel.ChatModelType, StringComparison.OrdinalIgnoreCase);

    private static bool IsYes(string? value)
        => string.Equals(value?.Trim(), SystemConstants.Yes, StringComparison.OrdinalIgnoreCase);

    private static bool IsFlag(string? value)
        => string.IsNullOrWhiteSpace(value)
            || value.Trim() is "Y" or "y" or "N" or "n";
}

/// <summary>新增命令校验：模型类型必填，Embedding 必须同时提供有效维度。</summary>
public sealed class AddSysAiModelCommandValidator : AbstractValidator<AddSysAiModelCommand>
{
    public AddSysAiModelCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new SysAiModelBoValidator());
        RuleFor(x => x.Body.ModelType)
            .NotEmpty().WithMessage("模型类型不能为空")
            .Must(SysAiModel.IsValidModelType).WithMessage("模型类型仅支持 Chat、Embedding、Rerank");
        RuleFor(x => x.Body.Dimension)
            .NotNull().WithMessage("Embedding 模型必须配置大于 0 的输出维度")
            .When(x => SysAiModel.IsValidModelType(x.Body.ModelType)
                && string.Equals(x.Body.ModelType!.Trim(), SysAiModel.EmbeddingModelType, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>修改命令校验（复用业务对象规则；模型类型可省略以保持原类型）。</summary>
public sealed class UpdateSysAiModelCommandValidator : AbstractValidator<UpdateSysAiModelCommand>
{
    public UpdateSysAiModelCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new SysAiModelBoValidator());
        RuleFor(x => x.Body.Id).NotNull().WithMessage("模型主键不能为空");
    }
}
