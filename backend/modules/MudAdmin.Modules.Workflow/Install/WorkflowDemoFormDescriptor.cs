using System.Text.Json;

using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.Workflow.Install;

/// <summary>
/// 演示请假流程申请人节点的业务表单字段描述符（发布校验要求业务表单节点必须携带，否则发布直接失败）。
/// 安装种子直接落存储态：route 必须保留（读回校验要求），字段集与前端示例常量
/// （business-descriptor-examples.ts）字面量对齐：leaveType/startDate/endDate/leaveDays/remark。
/// </summary>
internal static class WorkflowDemoFormDescriptor
{
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;

    internal static readonly string ApplyFormExt = JsonSerializer.Serialize(new[]
    {
        new
        {
            code = WorkflowBusinessFormDescriptorValidator.ExtCode,
            value = JsonSerializer.Serialize(new
            {
                schemaVersion = "1",
                engine = "business-descriptor",
                route = "/workflow/leave/start",
                fields = new object[]
                {
                    new
                    {
                        field = "leaveType", path = "leaveType", title = "请假类型", controlType = "select",
                        valueType = "string", valueShape = "singleSelect",
                        allowedOperators = new[] { "eq", "ne", "in", "notIn" },
                        conditionable = true, permissionable = true, serverOwned = false
                    },
                    new
                    {
                        field = "startDate", path = "startDate", title = "开始日期", controlType = "datePicker",
                        valueType = "date", valueShape = "scalar",
                        allowedOperators = new[] { "eq", "ne", "ge", "le" },
                        conditionable = true, permissionable = true, serverOwned = false
                    },
                    new
                    {
                        field = "endDate", path = "endDate", title = "结束日期", controlType = "datePicker",
                        valueType = "date", valueShape = "scalar",
                        allowedOperators = new[] { "eq", "ne", "ge", "le" },
                        conditionable = true, permissionable = true, serverOwned = false
                    },
                    new
                    {
                        field = "leaveDays", path = "leaveDays", title = "请假天数", controlType = "inputNumber",
                        valueType = "number", valueShape = "scalar",
                        allowedOperators = new[] { "eq", "ne", "gt", "ge", "lt", "le" },
                        conditionable = true, permissionable = true, serverOwned = false
                    },
                    new
                    {
                        field = "remark", path = "remark", title = "请假事由", controlType = "textarea",
                        valueType = "string", valueShape = "scalar",
                        allowedOperators = new[] { "like", "notLike" },
                        conditionable = true, permissionable = true, serverOwned = false
                    }
                }
            }, JsonOptions)
        }
    }, JsonOptions);
}