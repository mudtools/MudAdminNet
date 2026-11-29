using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>全量替换流程定义的直接发起范围。</summary>
public sealed record SaveFlowStartScopeCommand(long DefinitionId, FlowStartScopeBo Body)
    : ICommand<object?>, ITransactionalCommand;

/// <summary>全量替换流程分类的直接发起范围。</summary>
public sealed record SaveFlowCategoryStartScopeCommand(long CategoryId, FlowStartScopeBo Body)
    : ICommand<object?>, ITransactionalCommand;

/// <summary>查询定义/分类的直接范围与定义场景下的分类继承。</summary>
public sealed record GetFlowStartScopeQuery(long? DefinitionId, long? CategoryId)
    : IQuery<FlowStartScopeConfigVo>;

public sealed class SaveFlowStartScopeCommandHandler(
    IFlowStartScopeRepository scopes,
    IFlowDefinitionRepository definitions,
    ISystemDirectory directory)
    : ICommandHandler<SaveFlowStartScopeCommand, object?>
{
    public async ValueTask<object?> Handle(SaveFlowStartScopeCommand command, CancellationToken cancellationToken)
    {
        await scopes.AcquireTargetLockAsync(FlowStartScopeTarget.Definition, command.DefinitionId,
            cancellationToken);
        if (await definitions.GetAsync(command.DefinitionId, cancellationToken) is null)
        {
            throw new DomainException("流程定义不存在或已删除");
        }
        var rows = await FlowStartScopeInput.BuildAsync(FlowStartScopeTarget.Definition, command.DefinitionId,
            command.Body, directory, cancellationToken);
        await scopes.ReplaceAsync(FlowStartScopeTarget.Definition, command.DefinitionId, rows, cancellationToken);
        return null;
    }
}

public sealed class SaveFlowCategoryStartScopeCommandHandler(
    IFlowStartScopeRepository scopes,
    IFlowCategoryRepository categories,
    ISystemDirectory directory)
    : ICommandHandler<SaveFlowCategoryStartScopeCommand, object?>
{
    public async ValueTask<object?> Handle(SaveFlowCategoryStartScopeCommand command, CancellationToken cancellationToken)
    {
        await scopes.AcquireTargetLockAsync(FlowStartScopeTarget.Category, command.CategoryId,
            cancellationToken);
        if (await categories.GetAsync(command.CategoryId, cancellationToken) is null)
        {
            throw new DomainException("流程分类不存在或已删除");
        }
        var rows = await FlowStartScopeInput.BuildAsync(FlowStartScopeTarget.Category, command.CategoryId,
            command.Body, directory, cancellationToken);
        await scopes.ReplaceAsync(FlowStartScopeTarget.Category, command.CategoryId, rows, cancellationToken);
        return null;
    }
}

public sealed class GetFlowStartScopeQueryHandler(
    IFlowStartScopeRepository scopes,
    IFlowDefinitionRepository definitions,
    IFlowCategoryRepository categories,
    IOptions<WorkflowStartScopeOptions> options)
    : IQueryHandler<GetFlowStartScopeQuery, FlowStartScopeConfigVo>
{
    public async ValueTask<FlowStartScopeConfigVo> Handle(GetFlowStartScopeQuery query,
        CancellationToken cancellationToken)
    {
        if (query.DefinitionId is { } definitionId)
        {
            if (await definitions.GetAsync(definitionId, cancellationToken) is null)
            {
                throw new DomainException("流程定义不存在或已删除");
            }
            var effective = await scopes.GetEffectiveForDefinitionsAsync([definitionId], cancellationToken);
            return FlowStartScopeInput.Map(FlowStartScopeTarget.Definition, definitionId, effective, options.Value);
        }
        if (query.CategoryId is { } categoryId)
        {
            if (await categories.GetAsync(categoryId, cancellationToken) is null)
            {
                throw new DomainException("流程分类不存在或已删除");
            }
            var direct = await scopes.GetDirectAsync(FlowStartScopeTarget.Category, categoryId, cancellationToken);
            var rows = direct.Select(item => new FlowStartScopeRow(0, item.TargetId, null,
                item.SubjectType, item.SubjectId)).ToArray();
            return FlowStartScopeInput.Map(FlowStartScopeTarget.Category, categoryId, rows, options.Value,
                inheritedAsDirect: true);
        }
        throw new DomainException("必须指定流程定义或流程分类");
    }
}

internal static class FlowStartScopeInput
{
    internal static async Task<List<FlowStartScope>> BuildAsync(int targetType, long targetId,
        FlowStartScopeBo body, ISystemDirectory directory, CancellationToken ct)
    {
        var roleIds = body.RoleIds.Distinct().ToArray();
        var deptIds = body.DeptIds.Distinct().ToArray();
        var userIds = body.UserIds.Distinct().ToArray();
        if (body.AllUsers && (roleIds.Length > 0 || deptIds.Length > 0 || userIds.Length > 0))
        {
            throw new DomainException("全员授权不能同时指定角色、部门或用户");
        }
        await EnsureEnabledAsync(roleIds, directory.GetEnabledRoleIdsAsync, "角色", ct);
        await EnsureEnabledAsync(deptIds, directory.GetEnabledDeptIdsAsync, "部门", ct);
        await EnsureEnabledAsync(userIds, directory.GetEnabledUserIdsAsync, "用户", ct);

        var rows = new List<FlowStartScope>();
        if (body.AllUsers)
        {
            rows.Add(new FlowStartScope { SubjectType = FlowStartScopeSubject.Everyone, SubjectId = 0 });
        }
        rows.AddRange(roleIds.Select(id => new FlowStartScope
        {
            SubjectType = FlowStartScopeSubject.Role, SubjectId = id
        }));
        rows.AddRange(deptIds.Select(id => new FlowStartScope
        {
            SubjectType = FlowStartScopeSubject.Dept, SubjectId = id
        }));
        rows.AddRange(userIds.Select(id => new FlowStartScope
        {
            SubjectType = FlowStartScopeSubject.User, SubjectId = id
        }));
        foreach (var row in rows)
        {
            row.TargetType = targetType;
            row.TargetId = targetId;
            FlowStartScopeRules.EnsureValid(row);
        }
        return rows;
    }

    internal static FlowStartScopeConfigVo Map(int targetType, long targetId,
        IReadOnlyList<FlowStartScopeRow> rows, WorkflowStartScopeOptions options, bool inheritedAsDirect = false)
    {
        var direct = inheritedAsDirect ? rows : rows.Where(row => row.SourceCategoryId is null).ToArray();
        var inherited = inheritedAsDirect
            ? []
            : rows.Where(row => row.SourceCategoryId is { }).GroupBy(row => row.SourceCategoryId!.Value)
                .OrderBy(group => group.Key).Select(group => new FlowStartScopeInheritedVo
                {
                    CategoryId = group.Key,
                    CategoryName = group.First().SourceCategoryName,
                    AllUsers = group.Any(row => row.SubjectType == FlowStartScopeSubject.Everyone),
                    RoleIds = group.Where(row => row.SubjectType == FlowStartScopeSubject.Role)
                        .Select(row => row.SubjectId).Distinct().OrderBy(id => id).ToArray(),
                    DeptIds = group.Where(row => row.SubjectType == FlowStartScopeSubject.Dept)
                        .Select(row => row.SubjectId).Distinct().OrderBy(id => id).ToArray(),
                    UserIds = group.Where(row => row.SubjectType == FlowStartScopeSubject.User)
                        .Select(row => row.SubjectId).Distinct().OrderBy(id => id).ToArray()
                }).ToArray();
        return new FlowStartScopeConfigVo
        {
            TargetType = targetType,
            TargetId = targetId,
            AllUsers = direct.Any(row => row.SubjectType == FlowStartScopeSubject.Everyone),
            RoleIds = direct.Where(row => row.SubjectType == FlowStartScopeSubject.Role)
                .Select(row => row.SubjectId).Distinct().OrderBy(id => id).ToArray(),
            DeptIds = direct.Where(row => row.SubjectType == FlowStartScopeSubject.Dept)
                .Select(row => row.SubjectId).Distinct().OrderBy(id => id).ToArray(),
            UserIds = direct.Where(row => row.SubjectType == FlowStartScopeSubject.User)
                .Select(row => row.SubjectId).Distinct().OrderBy(id => id).ToArray(),
            Inherited = inherited,
            UnconfiguredPolicy = options.UnconfiguredPolicy
        };
    }

    private static async Task EnsureEnabledAsync(long[] ids,
        Func<IReadOnlyCollection<long>, CancellationToken, Task<IReadOnlyList<long>>> query,
        string label, CancellationToken ct)
    {
        if (ids.Length == 0)
        {
            return;
        }
        var enabled = (await query(ids, ct)).ToHashSet();
        if (ids.Any(id => id <= 0 || !enabled.Contains(id)))
        {
            throw new DomainException($"{label}不存在或已停用");
        }
    }
}
