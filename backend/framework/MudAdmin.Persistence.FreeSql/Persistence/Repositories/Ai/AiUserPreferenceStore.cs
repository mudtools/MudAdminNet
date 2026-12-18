using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 用户 AI 偏好存储（sys_ai_user_pref；一人一行，主键即 user_id）。
/// 先更新后插入：更新用实体路径（保留 create_* 审计列，只刷新 default_model_key 与 update_*）；
/// 并发首写撞主键时退化为"再更新一次"，不向上抛错（偏好保存失败不该影响对话）。
/// </summary>
public sealed partial class AiUserPreferenceStore(IFreeSql fsql, ILogger<AiUserPreferenceStore> logger)
    : IAiUserPreferenceStore
{
    public async Task<string?> GetDefaultModelKeyAsync(long userId, CancellationToken ct = default)
        => (await fsql.Select<SysAiUserPreference>().Where(a => a.UserId == userId).FirstAsync(ct))?.DefaultModelKey;

    public async Task SaveAsync(long userId, string? modelKey, CancellationToken ct = default)
    {
        var existing = await fsql.Select<SysAiUserPreference>().Where(a => a.UserId == userId).FirstAsync(ct);
        if (existing is not null)
        {
            existing.DefaultModelKey = modelKey;
            await fsql.Update<SysAiUserPreference>().SetSource(existing).ExecuteAffrowsAsync(ct);
            return;
        }

        try
        {
            await fsql.Insert(new SysAiUserPreference { UserId = userId, DefaultModelKey = modelKey })
                .ExecuteAffrowsAsync(ct);
        }
        catch (Exception ex)
        {
            // 同一用户两个标签页并发首写：另一请求已插入，退化为更新
            Log.InsertRace(logger, ex, userId);
            await fsql.Update<SysAiUserPreference>()
                .Set(a => a.DefaultModelKey, modelKey)
                .Where(a => a.UserId == userId)
                .ExecuteAffrowsAsync(ct);
        }
    }

    public async Task<bool> HasAttachmentConsentAsync(long userId, CancellationToken ct = default)
        => (await fsql.Select<SysAiUserPreference>().Where(a => a.UserId == userId).FirstAsync(ct))
            ?.HasAttachmentConsent ?? false;

    public async Task SaveAttachmentConsentAsync(long userId, bool consented, DateTime nowUtc,
        CancellationToken ct = default)
    {
        var existing = await fsql.Select<SysAiUserPreference>().Where(a => a.UserId == userId).FirstAsync(ct);
        if (existing is not null)
        {
            if (consented)
            {
                existing.GrantAttachmentConsent(nowUtc);
            }
            else
            {
                existing.RevokeAttachmentConsent();
            }
            await fsql.Update<SysAiUserPreference>().SetSource(existing).ExecuteAffrowsAsync(ct);
            return;
        }

        var consentTime = consented ? nowUtc : (DateTime?)null;
        try
        {
            await fsql.Insert(new SysAiUserPreference { UserId = userId, AttachmentConsentTime = consentTime })
                .ExecuteAffrowsAsync(ct);
        }
        catch (Exception ex)
        {
            // 同一用户两个标签页并发首写：另一请求已插入，退化为更新
            Log.InsertRace(logger, ex, userId);
            await fsql.Update<SysAiUserPreference>()
                .Set(a => a.AttachmentConsentTime, consentTime)
                .Where(a => a.UserId == userId)
                .ExecuteAffrowsAsync(ct);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "AI 偏好首写撞主键，退化为更新（userId={UserId}）")]
        public static partial void InsertRace(ILogger logger, Exception exception, long userId);
    }
}