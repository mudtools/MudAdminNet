using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 社会化关系仓储端口（对应源 ISysSocialService / SysSocialMapper；sys_social 表）。
/// 语义对齐源端：selectByAuthId（绑定存在性校验）、queryList（用户维度查询）、insertByBo / updateByBo、
/// deleteWithValidById（仅当前用户可删除自己的绑定）。
/// </summary>
public interface ISysSocialRepository
{
    /// <summary>按平台+平台唯一id 查询绑定（源 selectByAuthId；可有重复绑定记录时取第一条）</summary>
    Task<SysSocial?> GetByAuthIdAsync(string authId, CancellationToken ct = default);

    /// <summary>按平台 openid 查询绑定（小程序/xcx 策略：源端打开方式）</summary>
    Task<SysSocial?> GetByOpenIdAsync(string openId, CancellationToken ct = default);

    /// <summary>查询用户在某平台下的绑定（源 queryList(userId + source)）</summary>
    Task<SysSocial?> GetByUserIdAndSourceAsync(long userId, string source, CancellationToken ct = default);

    /// <summary>新增绑定</summary>
    Task<long> AddAsync(SysSocial entity, CancellationToken ct = default);

    /// <summary>更新绑定</summary>
    Task<bool> UpdateAsync(SysSocial entity, CancellationToken ct = default);

    /// <summary>删除绑定（逻辑删除；仅限当前用户本人记录，源 deleteWithValidById 语义）</summary>
    Task<bool> DeleteAsync(long id, long userId, CancellationToken ct = default);
}