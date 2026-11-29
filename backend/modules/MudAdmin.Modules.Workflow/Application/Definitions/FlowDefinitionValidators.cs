using FluentValidation;

using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>流程定义入参校验（列长度对齐源表：flow_code 40 / flow_name 100 / category 100 等）</summary>
public sealed class FlowDefinitionBoValidator : AbstractValidator<FlowDefinitionBo>
{
    public FlowDefinitionBoValidator()
    {
        RuleFor(x => x.FlowCode)
            .NotEmpty().WithMessage("流程编码不能为空!")
            .MaximumLength(40).WithMessage("流程编码长度不能超过 40 个字符");
        RuleFor(x => x.FlowName)
            .NotEmpty().WithMessage("流程名称不能为空!")
            .MaximumLength(100).WithMessage("流程名称长度不能超过 100 个字符");
        RuleFor(x => x.ModelValue)
            .MaximumLength(40).WithMessage("设计器模型长度不能超过 40 个字符")
            // 经典画布已移除：仅接受空（归一为 MIMIC）或 MIMIC 本身
            .Must(value => string.IsNullOrWhiteSpace(value)
                           || string.Equals(value, WorkflowConstants.DesignerModelMimic,
                               StringComparison.OrdinalIgnoreCase))
            .WithMessage(WorkflowMessages.DesignerModelUnsupported);
        RuleFor(x => x.Category)
            .MaximumLength(100).WithMessage("流程分类长度不能超过 100 个字符");
        RuleFor(x => x.FormCustom)
            .MaximumLength(1).WithMessage("表单类型长度不能超过 1 个字符");
        RuleFor(x => x.FormPath)
            .MaximumLength(100).WithMessage("表单路径长度不能超过 100 个字符");
        RuleFor(x => x.ListenerType)
            .MaximumLength(100).WithMessage("监听器类型长度不能超过 100 个字符");
        RuleFor(x => x.ListenerPath)
            .MaximumLength(400).WithMessage("监听器路径长度不能超过 400 个字符");
        RuleFor(x => x.Ext)
            .MaximumLength(500).WithMessage("扩展字段长度不能超过 500 个字符");
    }
}

/// <summary>新增流程定义命令校验</summary>
public sealed class AddFlowDefinitionCommandValidator : AbstractValidator<AddFlowDefinitionCommand>
{
    public AddFlowDefinitionCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new FlowDefinitionBoValidator());
    }
}

/// <summary>修改流程定义命令校验（主键必填）</summary>
public sealed class UpdateFlowDefinitionCommandValidator : AbstractValidator<UpdateFlowDefinitionCommand>
{
    public UpdateFlowDefinitionCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new FlowDefinitionBoValidator());
        RuleFor(x => x.Body.Id).NotNull().WithMessage("流程定义id不能为空!");
    }
}

/// <summary>删除流程定义命令校验（主键不能为空）</summary>
public sealed class DeleteFlowDefinitionCommandValidator : AbstractValidator<DeleteFlowDefinitionCommand>
{
    public DeleteFlowDefinitionCommandValidator()
    {
        RuleFor(x => x.Ids).NotEmpty().WithMessage("流程定义id不能为空!");
    }
}

/// <summary>导入流程定义命令校验（文件内容不能为空）</summary>
public sealed class ImportFlowDefinitionCommandValidator : AbstractValidator<ImportFlowDefinitionCommand>
{
    public ImportFlowDefinitionCommandValidator()
    {
        RuleFor(x => x.Json).NotEmpty().WithMessage("流程定义文件内容为空");
    }
}
