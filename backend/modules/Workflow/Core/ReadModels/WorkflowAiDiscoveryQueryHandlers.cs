using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.Workflow.AI;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 可发起流程 AI 摘要：复用 <see cref="WorkflowStartableFormResolver"/> 的发起范围口径，
/// 只做关键字过滤、限量与字段数批量统计，不重复实现授权判断。
/// </summary>
public sealed class GetWorkflowStartableProcessesQueryHandler(
    IFreeSql fsql, IWorkflowStartAuthorizer startAuthorizer)
    : IQueryHandler<GetWorkflowStartableProcessesQuery, IReadOnlyList<WorkflowStartableProcessDto>>
{
    private const int DefaultLimit = 20;
    private const int MaxLimit = 50;

    public async ValueTask<IReadOnlyList<WorkflowStartableProcessDto>> Handle(
        GetWorkflowStartableProcessesQuery query, CancellationToken cancellationToken)
    {
        var candidates = await WorkflowStartableFormResolver.GetAuthorizedAsync(fsql, startAuthorizer, cancellationToken);
        var keyword = query.Keyword?.Trim();
        var filtered = string.IsNullOrWhiteSpace(keyword)
            ? candidates
            : candidates.Where(item =>
                Contains(item.Definition.FlowName, keyword) || Contains(item.Definition.FlowCode, keyword));
        var limited = filtered.Take(Math.Clamp(query.Limit <= 0 ? DefaultLimit : query.Limit, 1, MaxLimit)).ToList();

        var fieldCounts = await LoadFieldCountsAsync(fsql, limited, cancellationToken);
        return limited
            .Select(item => new WorkflowStartableProcessDto(
                item.Definition.FlowCode,
                item.Definition.Id,
                item.Definition.FlowName,
                CategoryName: null,
                item.Definition.Description,
                FormRequired: item.Binding.Kind != WorkflowFormBindingKind.None,
                FormFieldCount: item.Binding.IsOnline
                    ? fieldCounts.GetValueOrDefault((item.Binding.FormId!.Value, item.Binding.FormVersionId!.Value))
                    : 0))
            .ToList();
    }

    /// <summary>按绑定精确版本批量统计字段数，避免逐条查询定义表单</summary>
    private static async Task<Dictionary<(long FormId, long VersionId), int>> LoadFieldCountsAsync(
        IFreeSql fsql, IReadOnlyList<StartableFormCandidate> candidates, CancellationToken ct)
    {
        var keys = candidates.Where(item => item.Binding.IsOnline)
            .Select(item => (FormId: item.Binding.FormId!.Value, FormVersionId: item.Binding.FormVersionId!.Value))
            .Distinct()
            .ToList();
        if (keys.Count == 0)
        {
            return [];
        }

        var formIds = keys.Select(key => key.FormId).Distinct().ToArray();
        var records = await fsql.Select<FlowFormVersionRecord>()
            .Where(record => formIds.Contains(record.FormId)
                             && record.IsPublish == FlowFormVersionRecord.Published)
            .ToListAsync(record => new { record.Id, record.FormId, FieldNames = WorkflowFormRuleValidator.ExtractFields(record.FormContent) },
                ct);
        return records.ToDictionary(
            record => (record.FormId, record.Id),
            record => record.FieldNames.Count);
    }

    private static bool Contains(string? value, string keyword)
        => !string.IsNullOrEmpty(value) && value.Contains(keyword, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// 发起表单字段结构：直接消费既有 <see cref="WorkflowFormRuleValidator"/> 描述符，
/// 叠加发起节点字段权限；不新增 form-create 解析器。
/// </summary>
public sealed class GetWorkflowFormSchemaQueryHandler(
    IFreeSql fsql, IWorkflowStartAuthorizer startAuthorizer)
    : IQueryHandler<GetWorkflowFormSchemaQuery, WorkflowFormSchemaDto?>
{
    public async ValueTask<WorkflowFormSchemaDto?> Handle(GetWorkflowFormSchemaQuery query,
        CancellationToken cancellationToken)
    {
        var definition = await WorkflowAiDefinitionLookup.ResolveAsync(fsql, query.FlowCode, query.DefinitionId,
            cancellationToken);
        if (definition is null)
        {
            return null;
        }
        await startAuthorizer.EnsureCanStartAsync(definition.Id, cancellationToken);

        var (binding, permissions) = await WorkflowAiDefinitionLookup.ResolveStartBindingAsync(fsql, definition.Id,
            cancellationToken);
        if (!binding.IsOnline)
        {
            return new WorkflowFormSchemaDto(definition.FlowCode, definition.FlowName, [],
                "该流程未绑定在线表单，无法通过对话填写，请前往流程发起页办理");
        }

        var version = await fsql.Select<FlowFormVersionRecord>()
            .Where(record => record.Id == binding.FormVersionId)
            .FirstAsync(cancellationToken);
        var (fields, hint) = WorkflowAiSchema.ProjectFields(
            WorkflowFormRuleValidator.ExtractFields(version?.FormContent), permissions);
        return new WorkflowFormSchemaDto(definition.FlowCode, definition.FlowName, fields, hint);
    }
}
