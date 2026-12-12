using System.Globalization;

using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Forms;

/// <summary>精确表单版本的设计读模型映射。</summary>
public static class WorkflowFormDesignMapper
{
    public static WorkflowFormDesignVo Map(FlowForm form, FlowFormVersionRecord version) => new()
    {
        FormId = form.Id,
        FormVersionId = version.Id,
        Version = version.Version,
        Status = version.IsPublish,
        Schema = version.FormContent,
        FormContentHash = WorkflowFormContentHash.Compute(version.FormContent),
        FormCode = form.FormCode,
        FormName = form.FormName,
        CategoryId = form.CategoryId?.ToString(CultureInfo.InvariantCulture)
    };
}
