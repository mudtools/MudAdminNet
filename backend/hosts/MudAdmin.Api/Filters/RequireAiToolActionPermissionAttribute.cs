using System.Globalization;

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Monitoring;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Api.OperLog;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Security;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Filters;

/// <summary>
/// 提案确认/取消的权限分流：按提案执行器的业务种类选择权限码
/// （文档上传 / 流程发起 / 待办办理 / 调度触发 / 暂停 / 恢复 / 新增 / 编辑），
/// 避免调度提案被文档权限误放行、或工作流提案被调度权限误放行。
/// 授权过滤器内禁止抛异常，一律写 <see cref="AuthorizationFilterContext.Result"/>。
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class RequireAiToolActionPermissionAttribute : Attribute, IAsyncAuthorizationFilter
{
    /// <summary>工具键 → 所需权限码（与执行器 ToolKey 同口径）</summary>
    private static readonly IReadOnlyDictionary<string, string> RequiredPermissions =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [AiToolKeys.Business(AiWorkflowToolNames.StartProcessProposal)] = WorkflowPermissionCodes.TaskStart,
            [AiToolKeys.Business(AiWorkflowToolNames.CompleteTaskProposal)] = WorkflowPermissionCodes.TaskList,
            [AiToolKeys.Business(AiSchedulingToolNames.ProposeTriggerJob)] = MonitorJobPermissionCodes.Trigger,
            [AiToolKeys.Business(AiSchedulingToolNames.ProposePauseJob)] = MonitorJobPermissionCodes.Pause,
            [AiToolKeys.Business(AiSchedulingToolNames.ProposeResumeJob)] = MonitorJobPermissionCodes.Resume,
            [AiToolKeys.Business(AiSchedulingToolNames.ProposeAddCustomJob)] = MonitorJobPermissionCodes.Add,
            [AiToolKeys.Business(AiSchedulingToolNames.ProposeUpdateCustomJob)] = MonitorJobPermissionCodes.Edit,
        };

    private const string DocumentPermission = "document:document:upload";

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var currentUser = context.HttpContext.RequestServices.GetRequiredService<ICurrentUser>();
        var loginUser = currentUser.LoginUser;
        if (loginUser is null || loginUser.IsSuperAdmin)
        {
            return; // 未登录由认证层处理；超管全通
        }

        var store = context.HttpContext.RequestServices.GetRequiredService<IAiToolActionStore>();
        var userId = loginUser.UserId ?? 0;
        var rawId = Convert.ToString(context.RouteData.Values["id"], CultureInfo.InvariantCulture);
        var action = long.TryParse(rawId, out var id)
            ? await store.FindAsync(id, userId, CancellationToken.None)
            : null;
        if (action is null)
        {
            Forbidden(context, "提案不存在或已失效");
            return;
        }

        var required = RequiredPermissions.GetValueOrDefault(action.ToolKey, DocumentPermission);
        if (!PermissionChecker.HasAnyPermission(loginUser.MenuPermission, [required]))
        {
            Forbidden(context, "没有访问权限");
        }
    }

    private static void Forbidden(AuthorizationFilterContext context, string message)
    {
        OperLogOutcome.MarkFailure(context.HttpContext, message);
        context.Result = new ObjectResult(R.Fail(HttpStatus.Forbidden, message))
        {
            StatusCode = 200, // 与源端一致：HTTP 200 + 业务码
            DeclaredType = typeof(R<object?>)
        };
    }
}
