using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Definitions;

/// <summary>设计器只读预检。</summary>
public sealed record ValidateDesignerDefinitionQuery(DesignerSaveBo Body) : IQuery<DesignerValidationVo>;