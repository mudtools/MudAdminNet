using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.System;

/// <summary>技能启停入参（状态只在技能资产层）。</summary>
public sealed record AiSkillStatusBo(long[] Ids, string Status);

/// <summary>在线编辑 SKILL.md 入参（基于当前最新版本生成新版本；元数据为空表示继承基准版本）。</summary>
public sealed record AiSkillEditBo(long BaseVersionId, string Description, string Content, string? Remark = null,
    AiSkillMetadata? Metadata = null);

/// <summary>回滚技能入参（把目标历史版本复制为当前最新版本之后的新版本）。</summary>
public sealed record AiSkillRollbackBo(long BaseVersionId, long TargetVersionId, string? Remark = null);

/// <summary>已绑定技能版本解析入参。</summary>
public sealed record AiSkillBindInfoBo(long[] VersionIds);

/// <summary>
/// 上传技能 ZIP：同名同内容幂等返回既有版本；同名不同内容在同一技能下升版。
/// ZIP 字节经 OSS 落库，事务回滚时由补偿清理对象。
/// </summary>
public sealed record UploadAiSkillCommand(string OriginalName, string? ContentType, byte[] Content,
    string? ChangeNote) : ICommand<AiSkillUploadResult>, ITransactionalCommand, ICompensatingCommand
{
    private Func<Task>? _compensation;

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

/// <summary>在线编辑 SKILL.md：保留资源条目，重建 ZIP 并生成递增的新版本（来源 Edit）。</summary>
public sealed record CreateAiSkillVersionCommand(long SkillId, long BaseVersionId, string Description,
    string Content, string? Remark = null, AiSkillMetadata? Metadata = null)
    : ICommand<AiSkillVersionDetailVo>, ITransactionalCommand, ICompensatingCommand
{
    private Func<Task>? _compensation;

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

/// <summary>回滚（来源 Rollback）：读取目标版本 ZIP 字节重新上传为独立 OSS 对象并生成新版本。</summary>
public sealed record RollbackAiSkillCommand(long SkillId, long BaseVersionId, long TargetVersionId, string? Remark)
    : ICommand<AiSkillVersionDetailVo>, ITransactionalCommand, ICompensatingCommand
{
    private Func<Task>? _compensation;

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

/// <summary>启用 / 停用技能资产；停用受活动引用保护，启用直接放行。</summary>
public sealed record SetAiSkillStatusCommand(long[] Ids, string Status) : ICommand<object?>, ITransactionalCommand;

/// <summary>删除技能资产（逻辑删除资产与全部版本，活动引用保护；回收任务宽限后清理 OSS）。</summary>
public sealed record DeleteAiSkillCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>删除历史版本（仅非最新且无活动引用；逻辑删除并进入回收）。</summary>
public sealed record DeleteAiSkillVersionCommand(long[] VersionIds) : ICommand<object?>, ITransactionalCommand;

/// <summary>回收宽限期后的技能版本存储：对象删除失败保留记录与未回收标记，下一轮重试。</summary>
public sealed record RecycleAiSkillStorageCommand(int BatchSize = 100) : ICommand<AiSkillRecycleResult>;

/// <summary>回收结果：已回收 / 因仍被引用跳过 / 对象删除失败。</summary>
public sealed record AiSkillRecycleResult(int Recycled, int SkippedReferenced, int ObjectDeleteFailed);
