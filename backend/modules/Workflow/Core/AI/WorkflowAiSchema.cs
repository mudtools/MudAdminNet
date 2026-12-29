using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Application.Forms;

namespace MudAdmin.Modules.Workflow.AI;

/// <summary>
/// AI 工具字段结构投影：把统一描述符 <see cref="WorkflowFieldDescriptor"/> 叠加节点字段权限后
/// 转成 AI 可读的 <see cref="WorkflowFormFieldSchemaDto"/>。
/// 只此处做转换，避免 AI 适配器与表单用例各自解释 form-create 方言。
/// </summary>
internal static class WorkflowAiSchema
{
    /// <summary>单字段选项直出上限；超出截断并由调用方在 hint 中说明</summary>
    public const int MaxOptions = 50;

    /// <summary>
    /// 批量投影：隐藏字段不返回给模型（不产生任何上下文），只读字段保留但标注不可填写；
    /// 选项超限时截断并给出提示。
    /// </summary>
    public static (IReadOnlyList<WorkflowFormFieldSchemaDto> Fields, string? Hint) ProjectFields(
        IEnumerable<WorkflowFieldDescriptor> fields, IReadOnlyDictionary<string, string> permissions)
    {
        var result = new List<WorkflowFormFieldSchemaDto>();
        var truncated = false;
        foreach (var field in fields)
        {
            var mode = permissions.GetValueOrDefault(field.Path);
            if (IsMode(mode, WorkflowFormFieldPermissionConfig.Hidden))
            {
                continue;
            }

            var options = field.Options;
            if (options is { Count: > MaxOptions })
            {
                options = options.Take(MaxOptions).ToList();
                truncated = true;
            }
            result.Add(new WorkflowFormFieldSchemaDto(
                field.Path,
                field.Title,
                DescribeType(field),
                field.Required == true || IsMode(mode, WorkflowFormFieldPermissionConfig.Required),
                options,
                Readonly: IsMode(mode, WorkflowFormFieldPermissionConfig.Readonly) || field.ServerOwned,
                Hidden: false));
        }

        return (result, truncated ? "部分字段选项超过 50 项已截断为前 50 项，可用关键字缩小取值范围" : null);
    }

    /// <summary>字段值类型描述：标量给值类型，选择给形状，区间给区间类型。</summary>
    public static string DescribeType(WorkflowFieldDescriptor field)
    {
        if (field.ValueShape == WorkflowFieldValueShapes.Composite)
        {
            return "object";
        }
        if (field.ValueShape == WorkflowFieldValueShapes.SingleSelect)
        {
            return "singleSelect";
        }
        if (field.ValueShape == WorkflowFieldValueShapes.MultiSelect)
        {
            return "multiSelect";
        }
        if (field.ValueShape == WorkflowFieldValueShapes.Range)
        {
            return field.ValueType == WorkflowFieldValueTypes.Number ? "numberRange" : "dateRange";
        }
        return field.ValueType;
    }

    private static bool IsMode(string? mode, string expected)
        => string.Equals(mode, expected, StringComparison.OrdinalIgnoreCase);
}
