using FreeSql;

using RuoYi.Application.System.Ports;
using RuoYi.Domain.System;

namespace RuoYi.Infrastructure.Persistence.Repositories;

/// <summary>
/// 社会化关系仓储实现（对应源 SysSocialMapper / ISysSocialService；sys_social）。
/// 事务由 Scoped IFreeSql（UnitOfWorkManager 代理）随当前工作单元自动传递；审计/雪花主键由 AuditAop 填充；
/// 删除采用逻辑删除（del_flag='1'，与领域 LogicalDeleteEntity 约定一致；全局过滤器默认排除已删记录）。
/// </summary>
public sealed class SysSocialRepository(IFreeSql fsql) : ISysSocialRepository
{
    public async Task<SysSocial?> GetByAuthIdAsync(string authId, CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.AuthId == authId).FirstAsync(ct);

    public async Task<SysSocial?> GetByOpenIdAsync(string openId, CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.OpenId == openId).OrderByDescending(a => a.Id).FirstAsync(ct);

    public async Task<SysSocial?> GetByUserIdAndSourceAsync(long userId, string source, CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.UserId == userId && a.Source == source).FirstAsync(ct);

    public async Task<long> AddAsync(SysSocial entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        return entity.Id; // 雪花主键由 AuditAop 在 Insert 时回填（sys_social 非聚合根，无领域事件派发）
    }

    public async Task<bool> UpdateAsync(SysSocial entity, CancellationToken ct = default)
    {
        var affected = await fsql.Update<SysSocial>()
            .Set(a => a.AuthId, entity.AuthId)
            .Set(a => a.OpenId, entity.OpenId)
            .Set(a => a.UserName, entity.UserName)
            .Set(a => a.NickName, entity.NickName)
            .Set(a => a.Email, entity.Email)
            .Set(a => a.Avatar, entity.Avatar)
            .Set(a => a.AccessToken, entity.AccessToken)
            .Set(a => a.ExpireIn, entity.ExpireIn)
            .Set(a => a.RefreshToken, entity.RefreshToken)
            .Set(a => a.UnionId, entity.UnionId)
            .Set(a => a.Scope, entity.Scope)
            .Set(a => a.TokenType, entity.TokenType)
            .Set(a => a.IdToken, entity.IdToken)
            .Set(a => a.Code, entity.Code)
            .Where(a => a.Id == entity.Id)
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        return true;
    }

    public async Task<bool> DeleteAsync(long id, long userId, CancellationToken ct = default)
    {
        var affected = await fsql.Update<SysSocial>()
            .Set(a => a.DelFlag, "1")
            .Where(a => a.Id == id && a.UserId == userId)
            .ExecuteAffrowsAsync(ct);
        return affected > 0;
    }

    private ISelect<SysSocial> ScopedSelect() => fsql.Select<SysSocial>();
}