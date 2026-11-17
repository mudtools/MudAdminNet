using FreeSql;
using Microsoft.Extensions.Caching.Memory;
using RuoYi.SharedKernel.Serialization.Attributes;

namespace RuoYi.Infrastructure.Serialization.Translation;

/// <summary>
/// 翻译服务（对应源 org.dromara.common.translation 的 TranslationService + 各 TranslationInterface 实现）。
/// PoC 落地：字典标签/用户昵称/部门名称/OSS URL 直查数据源 + 进程内缓存；
/// M1.7 起字典/配置类改为 HybridCache tag 失效（docs WP0.11/1.7）。为保证跨事务一致性，翻译以 DB 为最终源。
/// </summary>
public interface ITranslationService
{
    /// <summary>按翻译类型解析 source（源值为 mapper 字段的原始值）</summary>
    Task<string?> TranslateAsync(TranslationType type, string? source, string? dictType, CancellationToken ct = default);
}

/// <summary>
/// 翻译服务默认实现：字典标签（sys_dict_data）/用户昵称（sys_user）/部门名称（sys_dept）/OSS URL（sys_oss）。
/// </summary>
public sealed class TranslationService : ITranslationService
{
    private static readonly TimeSpan DictCacheTtl = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MapCacheTtl = TimeSpan.FromMinutes(5);

    private readonly IFreeSql _fsql;
    private readonly IMemoryCache _cache;

    public TranslationService(IFreeSql fsql, IMemoryCache cache)
    {
        _fsql = fsql;
        _cache = cache;
    }

    public Task<string?> TranslateAsync(TranslationType type, string? source, string? dictType, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(source))
        {
            return Task.FromResult<string?>(null);
        }

        return type switch
        {
            TranslationType.DICT_LABEL => TranslateDictAsync(dictType, source, ct),
            TranslationType.USER_ID_TO_NICKNAME => TranslateUserAsync(source, ct),
            TranslationType.DEPT_ID_TO_NAME => TranslateDeptAsync(source, ct),
            TranslationType.OSS_ID_TO_URL => TranslateOssAsync(source, ct),
            _ => Task.FromResult<string?>(source)
        };
    }

    private async Task<string?> TranslateDictAsync(string? dictType, string dictValue, CancellationToken _ct)
    {
        if (string.IsNullOrEmpty(dictType))
        {
            return dictValue;
        }

        var key = $"tr:dict:{dictType}";
        var dict = await _cache.GetOrCreateAsync(key, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = DictCacheTtl;
            // 字典项全量缓存（源端字典缓存语义：启用项），标签翻译按 value 查找
            return await _fsql.Select<Domain.System.SysDictData>()
                .Where(a => a.DictType == dictType)
                .ToListAsync(a => new KeyValuePair<string, string>(a.DictValue ?? string.Empty, a.DictLabel ?? string.Empty));
        });

        return dict?.FirstOrDefault(d => d.Key == dictValue).Value ?? dictValue;
    }

    private async Task<string?> TranslateUserAsync(string userId, CancellationToken ct)
    {
        if (!long.TryParse(userId, out var id))
        {
            return userId;
        }
        var key = $"tr:user:{id}";
        return await _cache.GetOrCreateAsync(key, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = MapCacheTtl;
            return await _fsql.Select<Domain.System.SysUser>().Where(a => a.UserId == id).ToOneAsync(a => a.NickName);
        });
    }

    private async Task<string?> TranslateDeptAsync(string deptId, CancellationToken ct)
    {
        if (!long.TryParse(deptId, out var id))
        {
            return deptId;
        }
        var key = $"tr:dept:{id}";
        return await _cache.GetOrCreateAsync(key, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = MapCacheTtl;
            return await _fsql.Select<Domain.System.SysDept>().Where(a => a.DeptId == id).ToOneAsync(a => a.DeptName);
        });
    }

    private async Task<string?> TranslateOssAsync(string ossId, CancellationToken ct)
    {
        if (!long.TryParse(ossId, out var id))
        {
            return ossId;
        }
        var key = $"tr:oss:{id}";
        return await _cache.GetOrCreateAsync(key, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = MapCacheTtl;
            return await _fsql.Select<Domain.System.SysOss>().Where(a => a.OssId == id).ToOneAsync(a => a.Url);
        });
    }
}