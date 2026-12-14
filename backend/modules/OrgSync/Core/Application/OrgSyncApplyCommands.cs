using Microsoft.Extensions.Logging;

using Mediator;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.OrgSync;
using MudAdmin.Modules.OrgSync.Application.Ports;
using MudAdmin.Modules.OrgSync.Domain;
using MudAdmin.Modules.OrgSync.Dtos;

namespace MudAdmin.Modules.OrgSync.Application;

/// <summary>
/// 单个部门写入：本地部门落库 + 绑定回写同一事务（父部门先行由执行顺序保证）。
/// </summary>
public sealed record OrgSyncDeptApplyCommand(string Source, OrgDeptUpsert Upsert, OrgSyncBindingWrite Binding)
    : ICommand<long>, ITransactionalCommand;

public sealed class OrgSyncDeptApplyCommandHandler(
    ISystemOrgProvisioner provisioner,
    IOrgSyncBindingRepository bindings) : ICommandHandler<OrgSyncDeptApplyCommand, long>
{
    public async ValueTask<long> Handle(OrgSyncDeptApplyCommand command, CancellationToken cancellationToken)
    {
        var localId = await provisioner.UpsertDeptAsync(command.Upsert, cancellationToken);
        await WriteBindingAsync(command.Source, command.Binding with { LocalId = localId }, bindings,
            cancellationToken);
        return localId;
    }

    internal static async Task WriteBindingAsync(string source, OrgSyncBindingWrite write,
        IOrgSyncBindingRepository repository, CancellationToken cancellationToken)
    {
        var existing = await repository.GetAsync(source, write.ExternalType, write.ExternalId, cancellationToken);
        if (existing is not null)
        {
            existing.Relink(write.LocalId, DateTime.UtcNow);
            existing.MarkSeen(write.Fingerprint, DateTime.UtcNow);
            if (!string.IsNullOrWhiteSpace(write.UnionId))
            {
                existing.UnionId = write.UnionId;
            }
            await repository.UpdateAsync(existing, cancellationToken);
            return;
        }

        var entity = OrgSyncBinding.Create(source, write.ExternalType, write.ExternalId, write.UnionId,
            write.LocalId);
        entity.MarkSeen(write.Fingerprint, DateTime.UtcNow);
        await repository.AddAsync(entity, cancellationToken);
    }
}

/// <summary>
/// 一个用户批次写入：批内原子（任一不变量破坏整批回滚），并回写绑定与社交身份。
/// </summary>
public sealed record OrgSyncUserBatchApplyCommand(
    string Source,
    int ChunkIndex,
    IReadOnlyList<OrgUserUpsert> Upserts,
    IReadOnlyList<OrgSyncBindingWrite> Bindings,
    IReadOnlyList<OrgSyncUserExternalRef> ExternalRefs) : ICommand<IReadOnlyList<OrgUserUpsertResult>>,
    ITransactionalCommand;

public sealed partial class OrgSyncUserBatchApplyCommandHandler(
    ISystemOrgProvisioner provisioner,
    IOrgSyncBindingRepository bindings,
    ILogger<OrgSyncUserBatchApplyCommandHandler> logger)
    : ICommandHandler<OrgSyncUserBatchApplyCommand, IReadOnlyList<OrgUserUpsertResult>>
{
    public async ValueTask<IReadOnlyList<OrgUserUpsertResult>> Handle(OrgSyncUserBatchApplyCommand command,
        CancellationToken cancellationToken)
    {
        var results = await provisioner.UpsertUsersAsync(command.Upserts, cancellationToken);
        for (var i = 0; i < results.Count; i++)
        {
            var result = results[i];
            if (result.Warnings.Count > 0)
            {
                Log.BatchWarn(logger, command.ChunkIndex, result.UserId, result.Warnings[0]);
            }

            // 单条建号失败（UserId=0）不回写绑定，避免把外部身份挂到不存在的本地用户
            if (i < command.Bindings.Count && result.UserId > 0)
            {
                await OrgSyncDeptApplyCommandHandler.WriteBindingAsync(command.Source,
                    command.Bindings[i] with { LocalId = result.UserId }, bindings, cancellationToken);
            }

            // 方案硬约束：只有同步首次创建用户才写 sys_social；更新已有用户不得改绑定（避免覆盖手工绑定）
            if (i < command.ExternalRefs.Count && result.Created && result.UserId > 0)
            {
                var reference = command.ExternalRefs[i];
                await provisioner.LinkSocialIdentityAsync(result.UserId, command.Source, reference.ExternalUserId,
                    reference.UnionId, reference.NickName, reference.Email, reference.AvatarUrl, cancellationToken);
            }
        }

        return results;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "组织同步用户批 {ChunkIndex} 用户 {UserId} 存在告警：{Message}")]
        public static partial void BatchWarn(ILogger logger, int chunkIndex, long userId, string message);
    }
}

/// <summary>
/// 停用批次：部门/用户停用同一事务；用户停用同时撤销在线会话（端口实现负责）。
/// </summary>
public sealed record OrgSyncDisableApplyCommand(
    IReadOnlyList<(long DeptId, string Name)> Depts,
    IReadOnlyList<(long UserId, string UserName)> Users) : ICommand<int>, ITransactionalCommand;

public sealed class OrgSyncDisableApplyCommandHandler(ISystemOrgProvisioner provisioner)
    : ICommandHandler<OrgSyncDisableApplyCommand, int>
{
    public async ValueTask<int> Handle(OrgSyncDisableApplyCommand command, CancellationToken cancellationToken)
    {
        var depts = command.Depts.Where(d => d.DeptId != 0).ToArray();
        var users = command.Users.Where(u => u.UserId != 0).ToArray();

        if (depts.Length > 0)
        {
            await provisioner.SetDeptsEnabledAsync(depts.Select(d => (d.DeptId, false)).ToArray(), cancellationToken);
        }

        if (users.Length > 0)
        {
            await provisioner.SetUsersEnabledAsync(users.Select(u => (u.UserId, false)).ToArray(), cancellationToken);
        }

        return depts.Length + users.Length;
    }
}
