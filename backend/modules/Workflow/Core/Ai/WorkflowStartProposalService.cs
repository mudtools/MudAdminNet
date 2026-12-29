using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.ReadModels;
using MudAdmin.SharedKernel.Exceptions;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.Ai;

/// <summary>
/// 发起提案预检（docs/需求说明-03-工作流.md）：
/// 只做「发起授权 + 表单字段可代填性 / 取值合法性」校验并产出待确认载荷，绝不创建流程实例。
/// 通过后才由 AI 适配器暂存提案；确认执行仍由既有命令链再校验一次（双保险）。
/// </summary>
public sealed class WorkflowStartProposalService(
    IFreeSql fsql,
    IFlowFormRepository forms,
    IWorkflowStartAuthorizer startAuthorizer,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
{
    private static int _sequence;

    /// <summary>组装预检请求</summary>
    public async Task<WorkflowStartProposalResult> PrepareAsync(WorkflowStartProposalRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.FlowCode) && request.DefinitionId is null)
        {
            throw new ServiceException("flowCode 与 definitionId 至少提供一个");
        }

        var definition = await WorkflowAiDefinitionLookup.ResolveAsync(fsql, request.FlowCode,
                           request.DefinitionId, ct)
                       ?? throw new ServiceException($"流程【{request.FlowCode}】不存在、未发布或已挂起，无法发起");
        await startAuthorizer.EnsureCanStartAsync(definition.Id, ct);

        var now = timeProvider.GetUtcNow().LocalDateTime;
        var (binding, permissions) = await WorkflowAiDefinitionLookup.ResolveStartBindingAsync(
            fsql, definition.Id, ct);
        var businessId = GenerateBusinessId(request.SessionId, now);
        IReadOnlyDictionary<string, WorkflowVariableSource> sources = NormalizeSources(request.VariableSources);
        var provided = request.Variables ?? new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        var title = string.IsNullOrWhiteSpace(request.BusinessTitle) ? definition.FlowName : request.BusinessTitle.Trim();

        IReadOnlyDictionary<string, object?> variables;
        IReadOnlyDictionary<string, object?>? formData = null;
        var issues = new List<WorkflowProposalIssue>();

        if (binding.IsOnline && binding.FormVersionId is { } versionId)
        {
            var version = await forms.GetVersionAsync(versionId, ct)
                          ?? throw new ServiceException("流程绑定的表单版本不存在，无法发起");
            var fields = WorkflowFormRuleValidator.ExtractFields(version.FormContent)
                .Where(field => !field.Path.Contains('.', StringComparison.Ordinal))
                .ToList();
            formData = BuildFormData(fields, permissions, provided, sources, now, issues);
            variables = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        }
        else
        {
            // 无在线表单：不代填控件语义，只要求每个变量带出处引用
            RequireSources(provided, sources, issues);
            variables = new Dictionary<string, object?>(provided, StringComparer.OrdinalIgnoreCase);
        }

        if (issues.Count > 0)
        {
            return new WorkflowStartProposalResult(false, issues.OrderBy(item => item.Code).ToList(),
                definition.FlowCode, definition.Id, definition.FlowName, businessId,
                definition.DesignRevision.ToString(CultureInfo.InvariantCulture), request.BusinessCode, title,
                SponsorName(), null);
        }

        var payload = new WorkflowStartActionPayload(
            definition.FlowCode,
            definition.Id,
            definition.DesignRevision.ToString(CultureInfo.InvariantCulture),
            businessId,
            string.IsNullOrWhiteSpace(request.BusinessCode) ? null : request.BusinessCode.Trim(),
            title,
            variables,
            formData,
            sources.Values.OrderBy(item => item.Field, StringComparer.Ordinal).ToList(),
            StartOnline: binding.IsOnline);
        return new WorkflowStartProposalResult(true, [],
            definition.FlowCode, definition.Id, definition.FlowName, businessId,
            payload.ExpectedRevision!, payload.BusinessCode, title, SponsorName(), payload);
    }

    private static Dictionary<string, WorkflowVariableSource> NormalizeSources(
        IReadOnlyList<WorkflowVariableSource>? sources)
    {
        var result = new Dictionary<string, WorkflowVariableSource>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in sources ?? [])
        {
            if (string.IsNullOrWhiteSpace(source.Field) || string.IsNullOrWhiteSpace(source.Quote))
            {
                continue;
            }
            result[source.Field.Trim()] = source with { Field = source.Field.Trim(), Quote = source.Quote.Trim() };
        }
        return result;
    }

    private static void RequireSources(IReadOnlyDictionary<string, object?> provided,
        IReadOnlyDictionary<string, WorkflowVariableSource> sources, List<WorkflowProposalIssue> issues)
    {
        foreach (var key in provided.Keys.OrderBy(key => key, StringComparer.Ordinal))
        {
            if (!sources.ContainsKey(key))
            {
                issues.Add(new WorkflowProposalIssue(WorkflowStartProposalFieldRule.InvalidArgumentsCode,
                    $"变量 {key} 缺少出处引用（sourceQuote），请从用户本轮原话中摘录对应片段"));
            }
        }
    }

    /// <summary>
    /// 按字段白名单归一表单数据：隐藏/服务端托管剥离；必填缺失、枚举越界与格式错误各自给出错误码；
    /// 不可代填控件只要被填写或必填即返回 <c>process_requires_manual_form</c>。
    /// </summary>
    private static Dictionary<string, object?> BuildFormData(
        IReadOnlyList<WorkflowFieldDescriptor> fields,
        IReadOnlyDictionary<string, string> permissions,
        IReadOnlyDictionary<string, object?> provided,
        IReadOnlyDictionary<string, WorkflowVariableSource> sources,
        DateTime now,
        List<WorkflowProposalIssue> issues)
    {
        var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        var missing = new List<string>();
        var manual = new List<string>();

        foreach (var field in fields)
        {
            var mode = permissions.GetValueOrDefault(field.Path);
            var hidden = string.Equals(mode, WorkflowFormFieldPermissionConfig.Hidden, StringComparison.OrdinalIgnoreCase);
            if (hidden || field.ServerOwned)
            {
                continue;
            }

            var readonlyField = string.Equals(mode, WorkflowFormFieldPermissionConfig.Readonly,
                StringComparison.OrdinalIgnoreCase);
            var required = field.Required == true
                          || string.Equals(mode, WorkflowFormFieldPermissionConfig.Required,
                              StringComparison.OrdinalIgnoreCase);
            var hasValue = provided.TryGetValue(field.Path, out var raw) && !IsEmpty(raw);
            var delegatable = WorkflowStartProposalFieldRule.IsDelegatable(field);

            if (!hasValue)
            {
                if (!required)
                {
                    continue;
                }
                if (delegatable && !readonlyField)
                {
                    missing.Add(WorkflowStartProposalFieldRule.Describe(field));
                }
                else
                {
                    manual.Add(WorkflowStartProposalFieldRule.Describe(field));
                }
                continue;
            }

            if (!delegatable || readonlyField)
            {
                manual.Add(WorkflowStartProposalFieldRule.Describe(field));
                continue;
            }

            if (!sources.ContainsKey(field.Path))
            {
                issues.Add(new WorkflowProposalIssue(WorkflowStartProposalFieldRule.InvalidArgumentsCode,
                    $"变量 {field.Path} 缺少出处引用（sourceQuote），请从用户本轮原话中摘录对应片段"));
                continue;
            }

            if (WorkflowStartProposalFieldRule.TryNormalize(field, raw, now, out var normalized, out var error))
            {
                if (normalized is not null)
                {
                    result[field.Path] = normalized;
                }
            }
            else
            {
                issues.Add(new WorkflowProposalIssue(WorkflowStartProposalFieldRule.InvalidArgumentsCode, error!));
            }
        }

        if (manual.Count > 0)
        {
            issues.Add(new WorkflowProposalIssue(WorkflowStartProposalFieldRule.ManualFormCode,
                "以下字段需要在页面填写表格/子表单/级联/附件等复杂控件，请前往流程发起页办理："
                + string.Join("、", manual)));
        }
        if (missing.Count > 0)
        {
            issues.Add(new WorkflowProposalIssue(WorkflowStartProposalFieldRule.MissingRequiredCode,
                "缺少必填字段：" + string.Join("、", missing)));
        }

        return result;
    }

    private static bool IsEmpty(object? value) => value switch
    {
        null => true,
        string text => string.IsNullOrWhiteSpace(text),
        System.Collections.ICollection collection => collection.Count == 0,
        _ => false
    };

    /// <summary>会话级关联业务 ID：模型不得传入，由服务端生成（长度受 business_id 列 64 约束）。</summary>
    private static string GenerateBusinessId(string? sessionId, DateTime now)
    {
        var digits = sessionId?.Replace("-", string.Empty, StringComparison.Ordinal) ?? string.Empty;
        var prefix = digits.Length == 0 ? string.Empty : digits[..Math.Min(8, digits.Length)];
        var sequence = Interlocked.Increment(ref _sequence) % 10_000;
        var stamp = now.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture);
        var candidate = $"AI{stamp}-{prefix}-{sequence:D4}";
        return candidate.Length <= 64 ? candidate : candidate[..64];
    }

    private string SponsorName()
    {
        var user = currentUser.LoginUser;
        if (user is null)
        {
            throw new NotPermissionException("登录状态已失效，请重新登录");
        }
        return string.IsNullOrWhiteSpace(user.Nickname) ? user.Username ?? "当前用户" : user.Nickname!;
    }
}
