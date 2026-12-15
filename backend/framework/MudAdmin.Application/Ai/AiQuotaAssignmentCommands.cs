using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.Ai;

/// <summary>新增额度绑定（POST /ai/quota）</summary>
public sealed record CreateAiQuotaAssignmentCommand(AiQuotaAssignmentBo Body)
    : ICommand<object?>, ITransactionalCommand;

/// <summary>修改额度绑定（PUT /ai/quota；只允许换策略）</summary>
public sealed record UpdateAiQuotaAssignmentCommand(AiQuotaAssignmentUpdateBo Body)
    : ICommand<object?>, ITransactionalCommand;

/// <summary>批量绑定（POST /ai/quota/batch；多主体一次下发）</summary>
public sealed record BatchAiQuotaAssignmentCommand(AiQuotaAssignmentBatchBo Body)
    : ICommand<AiQuotaBatchResultVo>, ITransactionalCommand;

/// <summary>批量解绑（DELETE /ai/quota/{ids}）</summary>
public sealed record DeleteAiQuotaAssignmentCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>新增绑定 Handler：策略存在、主体存在且启用、模型为对话模型、同主体同模型唯一。</summary>
public sealed class CreateAiQuotaAssignmentCommandHandler(
    ISysAiQuotaAssignmentRepository repository,
    ISysAiQuotaPolicyRepository policyRepository,
    ISysAiModelRepository modelRepository,
    IAiQuotaResolver resolver,
    ISystemDirectory directory) : ICommandHandler<CreateAiQuotaAssignmentCommand, object?>
{
    public async ValueTask<object?> Handle(CreateAiQuotaAssignmentCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var entity = AiQuotaGuard.CreateAssignment(body);
        await AiQuotaGuard.EnsurePolicyExistsAsync(policyRepository, entity.PolicyId, cancellationToken);
        await AiQuotaGuard.EnsureSubjectEnabledAsync(directory, entity.SubjectType, entity.SubjectId,
            cancellationToken);
        await AiQuotaGuard.EnsureModelKeyUsableAsync(modelRepository, entity.ModelKey, cancellationToken);

        if (await repository.ExistsAsync(entity.SubjectType, entity.SubjectId, entity.ModelKey, null,
                cancellationToken))
        {
            throw new ServiceException(
                $"{AiQuotaGuard.DescribeSubject(entity.SubjectType)}在「{AiQuotaGuard.DescribeModel(entity.ModelKey)}」下已绑定额度策略");
        }

        await repository.AddAsync(entity, cancellationToken);
        resolver.Invalidate();
        return entity.Id;
    }
}

/// <summary>修改绑定 Handler：主体与模型参与唯一索引，只允许换策略（换主体/模型请解绑后重新绑定）。</summary>
public sealed class UpdateAiQuotaAssignmentCommandHandler(
    ISysAiQuotaAssignmentRepository repository,
    ISysAiQuotaPolicyRepository policyRepository,
    IAiQuotaResolver resolver) : ICommandHandler<UpdateAiQuotaAssignmentCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateAiQuotaAssignmentCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var entity = await repository.GetAsync(body.Id, cancellationToken)
            ?? throw new ServiceException("额度绑定不存在，无法修改");
        if (body.PolicyId is not { } policyId || policyId <= 0)
        {
            throw new ServiceException("请选择要绑定的额度策略");
        }

        await AiQuotaGuard.EnsurePolicyExistsAsync(policyRepository, policyId, cancellationToken);
        entity.ChangePolicy(policyId);
        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ServiceException("操作失败");
        }

        resolver.Invalidate();
        return null;
    }
}

/// <summary>
/// 批量绑定 Handler：按冲突策略跳过或覆盖，返回三类计数，不整体失败。
/// 全局默认主体唯一（每个模型一条），不允许批量下发。
/// </summary>
public sealed class BatchAiQuotaAssignmentCommandHandler(
    ISysAiQuotaAssignmentRepository repository,
    ISysAiQuotaPolicyRepository policyRepository,
    ISysAiModelRepository modelRepository,
    IAiQuotaResolver resolver,
    ISystemDirectory directory) : ICommandHandler<BatchAiQuotaAssignmentCommand, AiQuotaBatchResultVo>
{
    public async ValueTask<AiQuotaBatchResultVo> Handle(BatchAiQuotaAssignmentCommand command,
        CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.PolicyId is not { } policyId || policyId <= 0)
        {
            throw new ServiceException("请选择要绑定的额度策略");
        }

        var subjectType = AiQuotaGuard.NormalizeSubjectType(body.SubjectType);
        if (string.Equals(subjectType, SysAiQuotaAssignment.GlobalSubjectType, StringComparison.Ordinal))
        {
            throw new ServiceException("全局默认不支持批量绑定，请单条新增");
        }

        var subjectIds = (body.SubjectIds ?? []).Where(id => id > 0).Distinct().ToArray();
        if (subjectIds.Length == 0)
        {
            throw new ServiceException("请至少选择一个主体");
        }

        var overwrite = AiQuotaGuard.NormalizeConflict(body.OnConflict);
        var modelKey = AiQuotaGuard.NormalizeModelKey(body.ModelKey);
        await AiQuotaGuard.EnsurePolicyExistsAsync(policyRepository, policyId, cancellationToken);
        await AiQuotaGuard.EnsureModelKeyUsableAsync(modelRepository, modelKey, cancellationToken);

        var enabled = await AiQuotaGuard.FilterEnabledSubjectsAsync(directory, subjectType, subjectIds,
            cancellationToken);
        if (enabled.Count == 0)
        {
            throw new ServiceException($"所选{AiQuotaGuard.DescribeSubject(subjectType)}均不存在或已停用，请刷新后重试");
        }

        var existing = await repository.FindExistingAsync(subjectType, enabled, modelKey, cancellationToken);
        var created = new List<SysAiQuotaAssignment>();
        var overwritten = new List<SysAiQuotaAssignment>();
        var skipped = 0;
        foreach (var subjectId in enabled)
        {
            if (!existing.TryGetValue(subjectId, out var assignment))
            {
                created.Add(SysAiQuotaAssignment.Create(policyId, subjectType, subjectId, modelKey));
                continue;
            }

            if (overwrite && assignment.PolicyId != policyId)
            {
                assignment.ChangePolicy(policyId);
                overwritten.Add(assignment);
                continue;
            }

            skipped++;
        }

        if (created.Count > 0)
        {
            await repository.AddRangeAsync(created, cancellationToken);
        }

        foreach (var assignment in overwritten)
        {
            await repository.UpdateAsync(assignment, cancellationToken);
        }

        // 被跳过的失效主体不计入结果，避免前端把「不存在」误读成「已跳过」
        if (created.Count > 0 || overwritten.Count > 0)
        {
            resolver.Invalidate();
        }

        return new AiQuotaBatchResultVo(created.Count, skipped, overwritten.Count);
    }
}

/// <summary>解绑 Handler：物理删除，删完统一失效一次额度快照。</summary>
public sealed class DeleteAiQuotaAssignmentCommandHandler(
    ISysAiQuotaAssignmentRepository repository,
    IAiQuotaResolver resolver) : ICommandHandler<DeleteAiQuotaAssignmentCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteAiQuotaAssignmentCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length == 0)
        {
            return null;
        }

        await repository.DeleteAsync(command.Ids, cancellationToken);
        resolver.Invalidate();
        return null;
    }
}

/// <summary>
/// 额度写前校验（用例层跨聚合不变量）：策略存在性、主体存在且启用、模型合法、冲突策略口径。
/// 实体只保证自身形态，跨聚合事实必须查库，因此集中在此避免各命令各写一份口径。
/// </summary>
internal static class AiQuotaGuard
{
    /// <summary>由 BO 构造策略实体，并把领域异常翻译为应用层业务异常（前端可展示）</summary>
    public static SysAiQuotaPolicy CreatePolicy(AiQuotaPolicyBo body)
    {
        try
        {
            return SysAiQuotaPolicy.Create(body.Name, body.DailyCallLimit, body.DailyTokenLimit, body.Remark);
        }
        catch (DomainException ex)
        {
            throw new ServiceException(ex.Message);
        }
    }

    /// <summary>由 BO 构造绑定实体（主体类型、主体 ID、模型键的形态校验在实体内部）</summary>
    public static SysAiQuotaAssignment CreateAssignment(AiQuotaAssignmentBo body)
    {
        if (body.PolicyId is not { } policyId || policyId <= 0)
        {
            throw new ServiceException("请选择要绑定的额度策略");
        }

        try
        {
            return SysAiQuotaAssignment.Create(policyId, body.SubjectType, body.SubjectId, body.ModelKey);
        }
        catch (DomainException ex)
        {
            throw new ServiceException(ex.Message);
        }
    }

    /// <summary>策略必须存在（删除保护与换策略都依赖它）</summary>
    public static async Task EnsurePolicyExistsAsync(ISysAiQuotaPolicyRepository policyRepository, long policyId,
        CancellationToken cancellationToken)
    {
        var policy = await policyRepository.GetAsync(policyId, cancellationToken);
        if (policy is null)
        {
            throw new ServiceException("所选额度策略不存在，请刷新后重试");
        }
    }

    /// <summary>主体类型归一（把领域异常翻译为可展示的业务异常）</summary>
    public static string NormalizeSubjectType(string? subjectType)
    {
        try
        {
            return SysAiQuotaAssignment.NormalizeSubjectType(subjectType);
        }
        catch (DomainException ex)
        {
            throw new ServiceException(ex.Message);
        }
    }

    /// <summary>模型键归一（把领域异常翻译为可展示的业务异常）</summary>
    public static string NormalizeModelKey(string? modelKey)
    {
        try
        {
            return SysAiQuotaAssignment.NormalizeModelKey(modelKey);
        }
        catch (DomainException ex)
        {
            throw new ServiceException(ex.Message);
        }
    }

    /// <summary>主体必须存在且启用（停用主体配了也不生效，直接拒绝避免脏配置）；全局默认跳过校验。</summary>
    public static async Task EnsureSubjectEnabledAsync(ISystemDirectory directory, string subjectType, long subjectId,
        CancellationToken cancellationToken)
    {
        if (string.Equals(subjectType, SysAiQuotaAssignment.GlobalSubjectType, StringComparison.Ordinal))
        {
            return;
        }

        var enabled = await GetEnabledAsync(directory, subjectType, [subjectId], cancellationToken);
        if (enabled.Count == 0)
        {
            throw new ServiceException(
                $"所选{DescribeSubject(subjectType)}不存在或已停用，请刷新后重试");
        }
    }

    /// <summary>批量绑定只下发仍然有效的主体（失效主体静默跳过，避免整批失败）</summary>
    public static async Task<IReadOnlyList<long>> FilterEnabledSubjectsAsync(ISystemDirectory directory,
        string subjectType, IReadOnlyCollection<long> subjectIds, CancellationToken cancellationToken)
        => await GetEnabledAsync(directory, subjectType, subjectIds, cancellationToken);

    /// <summary>通配模型直接放行；具体模型必须存在且用途为对话（额度只约束对话链路）</summary>
    public static async Task EnsureModelKeyUsableAsync(ISysAiModelRepository modelRepository, string modelKey,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(modelKey))
        {
            return;
        }

        var model = await modelRepository.GetByKeyAsync(modelKey, cancellationToken)
            ?? throw new ServiceException($"模型'{modelKey}'不存在");
        if (!string.Equals(model.ModelType, AiModelTypes.Chat, StringComparison.Ordinal))
        {
            throw new ServiceException($"模型'{modelKey}'不是对话模型，额度只能配置给对话模型");
        }
    }

    /// <summary>冲突策略归一：skip（默认）/ overwrite</summary>
    public static bool NormalizeConflict(string? onConflict)
    {
        if (string.IsNullOrWhiteSpace(onConflict)
            || string.Equals(onConflict.Trim(), BatchConflictSkip, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.Equals(onConflict.Trim(), BatchConflictOverwrite, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        throw new ServiceException("冲突策略仅支持 skip 或 overwrite");
    }

    /// <summary>主体类型的中文描述（统一一处，避免扩主体后各命令 if/else 复制）</summary>
    public static string DescribeSubject(string subjectType) => subjectType switch
    {
        SysAiQuotaAssignment.UserSubjectType => "用户",
        SysAiQuotaAssignment.DeptSubjectType => "部门",
        SysAiQuotaAssignment.RoleSubjectType => "角色",
        _ => "全局默认额度"
    };

    /// <summary>模型维度的展示文本（通配显示「全部模型」）</summary>
    public static string DescribeModel(string modelKey) => string.IsNullOrEmpty(modelKey) ? "全部模型" : modelKey;

    private const string BatchConflictSkip = "skip";
    private const string BatchConflictOverwrite = "overwrite";

    private static async Task<IReadOnlyList<long>> GetEnabledAsync(ISystemDirectory directory, string subjectType,
        IReadOnlyCollection<long> subjectIds, CancellationToken cancellationToken)
        => subjectType switch
        {
            SysAiQuotaAssignment.UserSubjectType =>
                await directory.GetEnabledUserIdsAsync(subjectIds, cancellationToken),
            SysAiQuotaAssignment.DeptSubjectType =>
                await directory.GetEnabledDeptIdsAsync(subjectIds, cancellationToken),
            SysAiQuotaAssignment.RoleSubjectType =>
                await directory.GetEnabledRoleIdsAsync(subjectIds, cancellationToken),
            _ => throw new ServiceException("额度主体类型仅支持 User / Dept / Role / Global")
        };
}
