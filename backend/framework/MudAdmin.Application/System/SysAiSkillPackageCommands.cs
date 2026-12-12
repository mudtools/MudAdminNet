using System.Globalization;
using System.Security.Cryptography;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Application.System;

/// <summary>技能包启用/停用入参（<see cref="Scope"/> 缺省按整包处理）。</summary>
public sealed record AiSkillPackageStatusBo(long[] Ids, string Status, string? Scope = null);

/// <summary>
/// 上传技能包 ZIP（PRD-23 §3.5 + PRD-26 版本行模型）：同名同内容幂等返回既有版本；
/// 不同内容在同一名称下升版新建版本行。ZIP 字节经 OSS 落库，事务回滚时由补偿清理对象。
/// </summary>
public sealed record UploadAiSkillPackageCommand(string OriginalName, string? ContentType, byte[] Content,
    string? ChangeNote) : ICommand<AiSkillUploadResult>, ITransactionalCommand, ICompensatingCommand
{
    private Func<Task>? _compensation;

    /// <summary>登记补偿动作（已写入外部存储后调用；与文档中心同一模式）。</summary>
    public void SetCompensation(Func<Task> compensation) => _compensation = compensation;

    public async Task CompensateAsync(CancellationToken ct = default)
    {
        var compensation = Interlocked.Exchange(ref _compensation, null);
        if (compensation is not null)
        {
            await compensation();
        }
    }
}

/// <summary>
/// 启用 / 停用技能包。<see cref="Scope"/> 控制作用域：
/// <c>package</c>（默认）= 该技能名下全部未删除版本行；<c>version</c> = 仅传入版本行。
/// <b>停用</b>受引用保护（任一目标版本被引用即整体拒绝）；<b>启用</b>直接放行（恢复可见，幂等无害）。
/// </summary>
public sealed record SetAiSkillPackageStatusCommand(long[] Ids, string Status, string Scope = AiSkillScopes.Package)
    : ICommand<object?>, ITransactionalCommand;

/// <summary>
/// 删除技能包：逻辑删除并记录 <c>delete_time</c>（OSS 字节由回收任务宽限后清理）。
/// <see cref="Scope"/> 语义同 <see cref="SetAiSkillPackageStatusCommand"/>；引用保护对整包/单版本均生效。
/// </summary>
public sealed record DeleteAiSkillPackageCommand(long[] Ids, string Scope = AiSkillScopes.Package)
    : ICommand<object?>, ITransactionalCommand;

/// <summary>
/// 技能包列表（管理端，真分页）：按 Name 聚合，每行展示该技能的最新版本；
/// <paramref name="Status"/> 作用于聚合后的最新版本状态，避免"历史版本状态"污染列表口径。
/// </summary>
public sealed record GetAiSkillPackageListQuery(PageQuery Page, string? Name, string? Status,
    DateTime? BeginTime, DateTime? EndTime) : IQuery<PageResult<AiSkillPackageVo>>;

/// <summary>技能包详情（指定版本行，含冻结正文）。</summary>
public sealed record GetAiSkillPackageQuery(long Id) : IQuery<AiSkillPackageVo?>;

/// <summary>版本历史（同一技能名下的全部未删除版本行，版本降序）。</summary>
public sealed record GetAiSkillPackageVersionsQuery(long Id) : IQuery<IReadOnlyList<AiSkillVersionVo>>;

/// <summary>引用影响面（哪些智能体的哪些版本绑定了该技能包）。</summary>
public sealed record GetAiSkillPackageReferencesQuery(long Id) : IQuery<IReadOnlyList<AiSkillReferenceVo>>;

/// <summary>
/// 原 ZIP 下载地址（presigned URL；本地提供商无签名语义，回直链）。
/// 供前端 <c>window.open</c> 直接取字节，避免携带令牌跳转。
/// </summary>
public sealed record GetAiSkillPackageDownloadUrlQuery(long Id, int? ExpireSeconds) : IQuery<string>;

/// <summary>
/// 回收已逻辑删除技能包的存储（JobWorker 每日触发）：宽限期后的墓碑行删除 OSS 对象与 <c>sys_oss</c> 记录，
/// 成功后在行上写 <c>recycle_time</c> 出队；对象删除失败保留记录与未回收标记，下一轮重试。
/// </summary>
public sealed record RecycleAiSkillPackageStorageCommand(int BatchSize = 100)
    : ICommand<AiSkillPackageRecycleResult>;

/// <summary>回收结果：已回收 / 因仍被引用跳过 / 对象删除失败（失败项保留到下一轮重试）。</summary>
public sealed record AiSkillPackageRecycleResult(int Recycled, int SkippedReferenced, int ObjectDeleteFailed);

/// <summary>
/// 技能包管理用例（PRD-26）：
/// <list type="bullet">
/// <item>上传：事务 + 补偿（OSS 对象先落、失败清理），同名同内容幂等、不同内容升版；</item>
/// <item>启停 / 删除：整包（Name 下全部版本）或单版本两种作用域；停用/删除引用对称保护，
/// 被引用即拒绝并给出影响面；启用放行；删除走逻辑删除 + 回收宽限期；</item>
/// <item>回收：宽限期后清理 OSS 字节，<c>recycle_time</c> 出队保证批次推进。</item>
/// </list>
/// </summary>
public static partial class SysAiSkillPackageHandlers
{
    /// <summary>功能开关统一口径（<see cref="Ai:Skill:Enabled"/>）：全部写操作都要求启用。</summary>
    internal static void EnsureFeatureEnabled(AiSkillOptions options)
    {
        if (!options.Enabled)
        {
            throw new ServiceException("技能包功能未启用");
        }
    }

    public sealed class UploadHandler(
        ISysAiSkillPackageRepository repository,
        IOssProviderResolver ossResolver,
        ISysOssRepository ossRepository,
        ICurrentUser currentUser,
        IOptions<OssOptions> ossOptions,
        IOptionsMonitor<AiOptions> aiOptions,
        TimeProvider timeProvider,
        ILogger<UploadHandler> logger,
        IAiSkillPackageCatalog catalog) : ICommandHandler<UploadAiSkillPackageCommand, AiSkillUploadResult>
    {
        public async ValueTask<AiSkillUploadResult> Handle(UploadAiSkillPackageCommand command,
            CancellationToken cancellationToken)
        {
            var settings = aiOptions.CurrentValue.Skill;
            EnsureFeatureEnabled(settings);
            var (model, zipBytes) = await AiSkillZipValidator.ValidateAsync(
                new MemoryStream(command.Content, writable: false), command.Content.LongLength, settings,
                cancellationToken);

            var sha256 = Convert.ToHexString(SHA256.HashData(zipBytes)).ToLowerInvariant();

            // 幂等：同名同内容的重复上传直接返回既有版本行，不产生垃圾版本
            var existing = await repository.FindByNameAndSha256Async(model.Name, sha256, cancellationToken);
            if (existing is not null)
            {
                return new AiSkillUploadResult(existing.Id, existing.Name, existing.Version, Created: false,
                    $"内容与现有版本 v{existing.Version} 一致，未创建新版本");
            }

            // 升版号取同名最大版本（含逻辑删除墓碑，保证"删过的名字重新上传"仍连续）
            var latest = await repository.GetLatestByNameAsync(model.Name, cancellationToken);
            var version = latest?.Version + 1 ?? 1;

            using var stream = new MemoryStream(zipBytes, writable: false);
            var uploaded = await SysOssUploader.UploadAsync(ossResolver, ossRepository, currentUser, timeProvider,
                ossOptions.Value, stream, zipBytes.LongLength, command.OriginalName, command.ContentType,
                cancellationToken, objectKeyPrefix: "ai-skill");
            // 补偿登记：OSS 对象已写，若后续落库或提交失败则删除对象（与文档中心同一模式）
            command.SetCompensation(async () =>
            {
                try
                {
                    var provider = await ossResolver.ResolveAsync(uploaded.Service, CancellationToken.None);
                    await provider.DeleteAsync(uploaded.ObjectKey!, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    // 补偿失败不再抛出（原始异常优先）：残留对象可由存储侧生命周期策略兜底
                    Log.CompensationFailed(logger, ex);
                }
            });

            var ossIdText = uploaded.OssId ?? throw new ServiceException("OSS 对象 ID 缺失");
            var ossId = long.Parse(ossIdText, CultureInfo.InvariantCulture);

            var remark = string.IsNullOrWhiteSpace(command.ChangeNote) ? null : command.ChangeNote.Trim();
            var entity = SysAiSkillPackage.Create(model.Name, version, model.Description, model.SkillMd,
                model.ResourceManifestJson, ossId, sha256, zipBytes.LongLength, remark);
            try
            {
                await repository.AddAsync(entity, cancellationToken);
            }
            catch (Exception ex) when (DbErrorUtils.IsUniqueViolation(ex))
            {
                // 同名并发上传撞 (name, version) 唯一键：事务已不可用，交由管道回滚并由补偿清理 OSS 对象
                throw new ServiceException("同名技能包正在被并发上传，请刷新后重试");
            }
            // 新版本进入目录：失效运行时缓存，保证多实例下后续对话立即命中新版本
            await catalog.InvalidateAsync(cancellationToken);
            return new AiSkillUploadResult(entity.Id, entity.Name, entity.Version, Created: true,
                $"技能包上传成功（v{entity.Version}）");
        }
    }

    public sealed class SetStatusHandler(ISysAiSkillPackageRepository repository, IAiAgentSkillStore skillStore,
        IOptionsMonitor<AiOptions> aiOptions, IAiSkillPackageCatalog catalog)
        : ICommandHandler<SetAiSkillPackageStatusCommand, object?>
    {
        public async ValueTask<object?> Handle(SetAiSkillPackageStatusCommand command,
            CancellationToken cancellationToken)
        {
            EnsureFeatureEnabled(aiOptions.CurrentValue.Skill);
            var status = command.Status.Trim();
            if (status is not (SystemConstants.Normal or SystemConstants.Disable))
            {
                throw new ServiceException("技能包状态只能是启用或停用");
            }

            var scope = ResolveScope(command.Scope);
            var enable = status == SystemConstants.Normal;

            foreach (var id in command.Ids.Distinct())
            {
                if (scope == AiSkillScopes.Version)
                {
                    var entity = await repository.GetForUpdateAsync(id, cancellationToken)
                                  ?? throw new ServiceException($"技能包不存在：#{id}");
                    // 启用放行：停用才做引用保护（被引用的技能不应禁止恢复可见）
                    if (!enable)
                    {
                        await GuardReferencesAsync(skillStore, [id], "停用", cancellationToken);
                    }
                    ApplyStatus(entity, status);
                    if (!await repository.UpdateAsync(entity, cancellationToken))
                    {
                        throw new ConcurrencyConflictException();
                    }
                }
                else
                {
                    var anchor = await repository.GetAsync(id, cancellationToken)
                                 ?? throw new ServiceException($"技能包不存在：#{id}");
                    var rows = await repository.ListVersionsByNameAsync(anchor.Name, includeDeleted: false,
                        cancellationToken);
                    if (rows.Count == 0)
                    {
                        throw new ServiceException($"技能包不存在：#{id}");
                    }
                    if (!enable)
                    {
                        await GuardReferencesAsync(skillStore, rows.Select(row => row.Id).ToArray(), "停用",
                            cancellationToken);
                    }
                    foreach (var row in rows)
                    {
                        var entity = await repository.GetForUpdateAsync(row.Id, cancellationToken) ?? row;
                        ApplyStatus(entity, status);
                        if (!await repository.UpdateAsync(entity, cancellationToken))
                        {
                            throw new ConcurrencyConflictException();
                        }
                    }
                }
                await catalog.InvalidateAsync(cancellationToken);
            }
            return null;
        }

        private static void ApplyStatus(SysAiSkillPackage entity, string status)
        {
            if (status == SystemConstants.Disable)
            {
                entity.Disable();
            }
            else
            {
                entity.Enable();
            }
        }
    }

    public sealed class DeleteHandler(ISysAiSkillPackageRepository repository, IAiAgentSkillStore skillStore,
        IOptionsMonitor<AiOptions> aiOptions, TimeProvider timeProvider, IAiSkillPackageCatalog catalog)
        : ICommandHandler<DeleteAiSkillPackageCommand, object?>
    {
        public async ValueTask<object?> Handle(DeleteAiSkillPackageCommand command,
            CancellationToken cancellationToken)
        {
            EnsureFeatureEnabled(aiOptions.CurrentValue.Skill);
            var scope = ResolveScope(command.Scope);

            foreach (var id in command.Ids.Distinct())
            {
                if (scope == AiSkillScopes.Version)
                {
                    // 引用保护先行（只需 id，不依赖实体加载）；被引用直接拒绝，给出影响面
                    await GuardReferencesAsync(skillStore, [id], "删除", cancellationToken);
                    var entity = await repository.GetForUpdateAsync(id, cancellationToken)
                                  ?? throw new ServiceException($"技能包不存在：#{id}");
                    if (entity.DelFlag == "1")
                    {
                        throw new ServiceException($"技能包已删除：#{id}");
                    }
                    await SoftDeleteRowAsync(entity, cancellationToken);
                }
                else
                {
                    var anchor = await repository.GetAsync(id, cancellationToken)
                                 ?? throw new ServiceException($"技能包不存在：#{id}");
                    var rows = await repository.ListVersionsByNameAsync(anchor.Name, includeDeleted: false,
                        cancellationToken);
                    if (rows.Count == 0)
                    {
                        throw new ServiceException($"技能包不存在：#{id}");
                    }
                    // 整包删除：任一版本被引用即整体拒绝，并列出完整影响面
                    await GuardReferencesAsync(skillStore, rows.Select(row => row.Id).ToArray(), "删除",
                        cancellationToken);
                    foreach (var row in rows)
                    {
                        var entity = await repository.GetForUpdateAsync(row.Id, cancellationToken) ?? row;
                        if (entity.DelFlag == "1")
                        {
                            continue;
                        }
                        await SoftDeleteRowAsync(entity, cancellationToken);
                    }
                }
                await catalog.InvalidateAsync(cancellationToken);
            }
            return null;
        }

        private async Task SoftDeleteRowAsync(SysAiSkillPackage entity, CancellationToken cancellationToken)
        {
            entity.SoftDelete(timeProvider.GetUtcNow().UtcDateTime);
            if (await repository.SoftDeleteAsync(entity, cancellationToken) == 0)
            {
                throw new ConcurrencyConflictException();
            }
        }
    }

    /// <summary>
    /// 存储回收用例：单批处理、逐行幂等。引用二次校验（宽限期内被人为重新绑定则不清理）；
    /// 对象删除失败时<b>不删</b> <c>sys_oss</c> 记录、<b>不写</b> <c>recycle_time</c>，留给下一轮重试。
    /// </summary>
    public sealed class RecycleStorageHandler(
        ISysAiSkillPackageRepository repository,
        ISysOssRepository ossRepository,
        IOssProviderResolver ossResolver,
        IAiAgentSkillStore skillStore,
        IOptionsMonitor<RetentionOptions> retention,
        TimeProvider timeProvider,
        ILogger<RecycleStorageHandler> logger)
        : ICommandHandler<RecycleAiSkillPackageStorageCommand, AiSkillPackageRecycleResult>
    {
        public async ValueTask<AiSkillPackageRecycleResult> Handle(RecycleAiSkillPackageStorageCommand command,
            CancellationToken cancellationToken)
        {
            var graceDays = retention.CurrentValue.SkillPackageGraceDays;
            if (graceDays <= 0)
            {
                return new AiSkillPackageRecycleResult(0, 0, 0);
            }

            var batchSize = Math.Max(1, command.BatchSize);
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var cutoff = now.AddDays(-graceDays);
            var rows = await repository.ListDeletedBeforeAsync(cutoff, batchSize, cancellationToken);
            if (rows.Count == 0)
            {
                return new AiSkillPackageRecycleResult(0, 0, 0);
            }

            var recycled = 0;
            var skippedReferenced = 0;
            var objectDeleteFailed = 0;
            foreach (var row in rows)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // 二次校验：宽限期内仍被引用说明有人工保留意图，跳过（不出队，引用解除后下一轮再处理）
                if (await skillStore.CountReferencesAsync(row.Id, cancellationToken) > 0)
                {
                    skippedReferenced++;
                    Log.RecycleSkippedReferenced(logger, row.Id, row.Name, row.Version);
                    continue;
                }

                var oss = await ossRepository.GetAsync(row.ZipOssId, cancellationToken);
                if (oss is not null)
                {
                    try
                    {
                        var provider = await ossResolver.ResolveAsync(oss.Service, cancellationToken);
                        await provider.DeleteAsync(oss.FileName, cancellationToken);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // 存储不可用：保留记录与未回收标记，下一轮重试，避免"字节还在、账已销"
                        objectDeleteFailed++;
                        Log.RecycleObjectDeleteFailed(logger, ex, row.Id, oss.FileName);
                        continue;
                    }

                    await ossRepository.DeleteAsync(new[] { oss.OssId }, cancellationToken);
                }

                row.MarkRecycled(now);
                await repository.MarkRecycledAsync(row, cancellationToken);
                recycled++;
            }

            Log.RecycleCompleted(logger, recycled, skippedReferenced, objectDeleteFailed, cutoff);
            return new AiSkillPackageRecycleResult(recycled, skippedReferenced, objectDeleteFailed);
        }
    }

    /// <summary>解析作用域：空/缺省回退整包；非法值直接拒绝，避免"拼写错误"误伤整包。</summary>
    private static string ResolveScope(string? scope)
    {
        var value = scope?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(value) || value == AiSkillScopes.Package)
        {
            return AiSkillScopes.Package;
        }
        if (value == AiSkillScopes.Version)
        {
            return AiSkillScopes.Version;
        }
        throw new ServiceException("技能包作用域只能是 package 或 version");
    }

    /// <summary>
    /// 引用对称保护：目标技能包（可多个版本行）只要被任一智能体版本引用，停 / 删一律拒绝并列出影响面。
    /// </summary>
    private static async Task GuardReferencesAsync(IAiAgentSkillStore skillStore,
        IReadOnlyCollection<long> skillIds, string action, CancellationToken cancellationToken)
    {
        var references = await skillStore.ListReferencesBySkillIdsAsync(skillIds, cancellationToken);
        if (references.Count == 0)
        {
            return;
        }

        var preview = string.Join("、", references
            .Select(reference => $"{reference.AgentName} v{reference.VersionNo}")
            .Distinct(StringComparer.Ordinal)
            .Take(3));
        if (references.Count > 3)
        {
            preview += " 等";
        }
        throw new ServiceException(
            $"技能包已被 {references.Count} 个智能体版本引用（{preview}），不能{action}；请先在对应智能体的编排配置中移除");
    }

    internal static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "技能包上传的 OSS 对象补偿删除失败，可能残留无主文件")]
        internal static partial void CompensationFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "已回收技能包存储 {Recycled} 个（跳过仍被引用 {SkippedReferenced} 个，对象删除失败 {ObjectDeleteFailed} 个，截止 {Cutoff}）")]
        internal static partial void RecycleCompleted(ILogger logger, int recycled, int skippedReferenced,
            int objectDeleteFailed, DateTime cutoff);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "技能包 #{Id} {Name} v{Version} 已被智能体引用，跳过存储回收")]
        internal static partial void RecycleSkippedReferenced(ILogger logger, long id, string name, int version);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "技能包 #{Id} 的存储对象 {ObjectKey} 删除失败，保留记录待下一轮重试")]
        internal static partial void RecycleObjectDeleteFailed(ILogger logger, Exception exception, long id,
            string objectKey);
    }
}
