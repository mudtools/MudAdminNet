using System.Globalization;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 可发起流程 Handler：已发布且激活、能解析出在线或业务表单绑定，并按当前用户发起范围过滤。
/// 解析顺序与发起一致：申请节点绑定为真源，业务表单不反查表单库元数据。
/// </summary>
public sealed class GetStartableFormDefinitionsQueryHandler(
    IFreeSql fsql,
    IWorkflowStartAuthorizer startAuthorizer,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
    : IQueryHandler<GetStartableFormDefinitionsQuery, IReadOnlyList<StartableDefinitionVo>>
{
    /// <summary>「常用流程」统计窗口（天）</summary>
    private const int UsageWindowDays = 90;

    public async ValueTask<IReadOnlyList<StartableDefinitionVo>> Handle(GetStartableFormDefinitionsQuery query,
        CancellationToken cancellationToken)
    {
        var authorized = await WorkflowStartableFormResolver.GetAuthorizedAsync(fsql, startAuthorizer,
            cancellationToken);
        if (authorized.Count == 0)
        {
            return [];
        }

        var formIds = authorized.Where(item => item.Binding.IsOnline)
            .Select(item => item.Binding.FormId!.Value).Distinct().ToArray();
        var versionIds = authorized.Where(item => item.Binding.IsOnline)
            .Select(item => item.Binding.FormVersionId!.Value).Distinct().ToArray();
        var forms = formIds.Length == 0
            ? []
            : await fsql.Select<FlowForm>()
                .Where(a => formIds.Contains(a.Id) && (a.DelFlag == null || a.DelFlag != "1"))
                .ToListAsync(cancellationToken);
        var formMap = forms
            .Where(form => form.FormType == FlowForm.TypeInternal)
            .ToDictionary(form => form.Id);
        var versions = versionIds.Length == 0
            ? []
            : await fsql.Select<FlowFormVersionRecord>()
                .Where(version => versionIds.Contains(version.Id)
                                  && version.IsPublish != FlowFormVersionRecord.Draft)
                .ToListAsync(cancellationToken);
        var versionMap = versions.ToDictionary(version => version.Id);

        // 分类树顺序（四级排序）作为分组稳定次序；未分类/失效分类置底。
        var categoryOrder = (await FlowCategoryProjection.Build(fsql, null, null, null)
                .Where(a => a.DelFlag == null || a.DelFlag != "1")
                .ToListAsync(cancellationToken))
            .Select((category, index) => new { category.CategoryId, Index = index })
            .ToDictionary(item => item.CategoryId, item => item.Index);

        var usageMap = await LoadUsageAsync(fsql, currentUser.UserId,
            timeProvider.GetUtcNow().UtcDateTime.AddDays(-UsageWindowDays), cancellationToken);

        var list = authorized
            .Where(item => item.Binding.IsBusiness
                           || (formMap.ContainsKey(item.Binding.FormId!.Value)
                               && item.Binding.FormVersionId is { } versionId
                               && versionMap.TryGetValue(versionId, out var version)
                               && version.FormId == item.Binding.FormId))
            .Select(item =>
            {
                var form = item.Binding.IsOnline ? formMap[item.Binding.FormId!.Value] : null;
                var usage = usageMap.GetValueOrDefault(item.Definition.Id);
                return new StartableDefinitionVo
                {
                    DefinitionId = item.Definition.Id,
                    FlowCode = item.Definition.FlowCode,
                    FlowName = item.Definition.FlowName,
                    Category = item.Definition.Category,
                    Version = item.Definition.Version,
                    Icon = item.Definition.Icon,
                    Color = item.Definition.Color,
                    Description = item.Definition.Description,
                    FormId = item.Binding.IsOnline ? item.Binding.FormId : null,
                    FormVersionId = item.Binding.IsOnline ? item.Binding.FormVersionId!.Value : 0,
                    FormBinding = item.Binding.IsOnline ? WorkflowFormBindingMapper.ToDto(item.Binding) : null,
                    DesignRevision = item.Definition.DesignRevision.ToString(CultureInfo.InvariantCulture),
                    FormType = item.Binding.IsOnline ? FlowForm.TypeInternal : FlowForm.TypeBusiness,
                    FormPath = item.Binding.IsBusiness ? item.Binding.Route : null,
                    FormName = form?.FormName,
                    FieldPermissions = item.Permissions.Count > 0 ? item.Permissions : null,
                    UsageCount = usage.Count,
                    LastStartAt = usage.LastStartAt
                };
            })
            .ToList();

        return list
            .OrderBy(item => ResolveCategoryRank(item.Category, categoryOrder))
            .ThenBy(item => item.FlowName, StringComparer.Ordinal)
            .ThenBy(item => item.DefinitionId)
            .ToList();
    }

    private static int ResolveCategoryRank(string? category, Dictionary<long, int> order)
        => !string.IsNullOrWhiteSpace(category)
           && long.TryParse(category, NumberStyles.Integer, CultureInfo.InvariantCulture, out var categoryId)
           && order.TryGetValue(categoryId, out var rank)
            ? rank
            : int.MaxValue;

    /// <summary>当前用户在统计窗口内的发起次数与最近发起时间（一次 GROUP BY，不在内存展开明细）</summary>
    private static async Task<IReadOnlyDictionary<long, (int Count, DateTime? LastStartAt)>> LoadUsageAsync(
        IFreeSql fsql, long? userId, DateTime sinceUtc, CancellationToken ct)
    {
        if (userId is not { } id)
        {
            return new Dictionary<long, (int Count, DateTime? LastStartAt)>();
        }

        var rows = await fsql.Select<FlowInstance>()
            .Where(item => item.CreateBy == id && item.CreateTime != null && item.CreateTime >= sinceUtc)
            .GroupBy(item => item.DefinitionId)
            .ToListAsync(g => new
            {
                DefinitionId = g.Key,
                Count = g.Count(),
                LastStartAt = g.Max(g.Value.CreateTime)
            }, ct);
        return rows.ToDictionary(row => row.DefinitionId, row => (row.Count, row.LastStartAt));
    }
}
