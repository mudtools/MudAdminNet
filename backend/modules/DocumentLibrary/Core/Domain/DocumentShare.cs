using System.Security.Cryptography;

using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.DocumentLibrary.Domain;

/// <summary>文档分享聚合：管理分享码、有效期、访问上限与取消状态。</summary>
public sealed class DocumentShare : ConcurrencyEntity, IAggregateRoot
{
    /// <summary>分享主键。</summary>
    public long Id { get; set; }

    /// <summary>被分享的文档主键。</summary>
    public long DocumentId { get; set; }

    /// <summary>分享码（URL 安全 Base64）。</summary>
    public string ShareCode { get; set; } = "";

    /// <summary>访问口令哈希；<c>null</c> 表示无需口令。</summary>
    public string? PasswordHash { get; set; }

    /// <summary>分享过期时间（UTC）。</summary>
    public DateTime ExpireTime { get; set; }

    /// <summary>累计访问次数。</summary>
    public long VisitCount { get; set; }

    /// <summary>访问次数上限；<c>null</c> 表示不限。</summary>
    public long? MaxVisit { get; set; }

    /// <summary>取消操作人主键。</summary>
    public long? CancelledBy { get; set; }

    /// <summary>取消时间（UTC）。</summary>
    public DateTime? CancelledTime { get; set; }

    /// <summary>新建分享并生成分享码；校验文档标识、过期时间与访问上限。</summary>
    public static DocumentShare Create(long documentId, string? passwordHash, DateTime expireTimeUtc,
        long? maxVisit, DateTime nowUtc)
    {
        if (documentId <= 0)
        {
            throw new DomainException("文档标识无效");
        }
        if (expireTimeUtc <= nowUtc)
        {
            throw new DomainException("分享过期时间必须晚于当前时间");
        }
        if (maxVisit is <= 0)
        {
            throw new DomainException("访问次数上限必须大于零");
        }
        return new DocumentShare
        {
            DocumentId = documentId,
            ShareCode = GenerateCode(),
            PasswordHash = passwordHash,
            ExpireTime = expireTimeUtc,
            MaxVisit = maxVisit,
            CreateTime = nowUtc,
            Version = 1
        };
    }

    /// <summary>是否已取消。</summary>
    public bool IsCancelled => CancelledBy is not null || CancelledTime is not null;

    /// <summary>是否已过期。</summary>
    public bool IsExpired(DateTime nowUtc) => ExpireTime <= nowUtc;

    /// <summary>访问次数是否已达上限。</summary>
    public bool IsExhausted => MaxVisit is { } max && VisitCount >= max;

    /// <summary>取消分享，记录操作人与时间。</summary>
    public void Cancel(long operatorId, DateTime nowUtc)
    {
        if (IsCancelled)
        {
            throw new DomainException("分享已取消");
        }
        CancelledBy = operatorId;
        CancelledTime = nowUtc;
    }

    /// <summary>续期/重生成：只允许未取消的分享；重生成后旧码立即失效。</summary>
    public void Renew(DateTime expireTimeUtc, long? maxVisit, bool regenerateCode, DateTime nowUtc)
    {
        if (IsCancelled)
        {
            throw new DomainException("分享已取消，不能续期");
        }
        if (expireTimeUtc <= nowUtc)
        {
            throw new DomainException("分享过期时间必须晚于当前时间");
        }
        if (maxVisit is <= 0)
        {
            throw new DomainException("访问次数上限必须大于零");
        }
        ExpireTime = expireTimeUtc;
        MaxVisit = maxVisit;
        if (regenerateCode)
        {
            ShareCode = GenerateCode();
        }
    }

    /// <summary>访问前校验：已取消、已过期或次数耗尽均抛出业务异常。</summary>
    public void EnsureAccessible(DateTime nowUtc)
    {
        if (IsCancelled)
        {
            throw new ServiceException("分享已取消");
        }
        if (IsExpired(nowUtc))
        {
            throw new ServiceException("分享已过期");
        }
        if (IsExhausted)
        {
            throw new ServiceException("分享访问次数已达上限");
        }
    }

    /// <summary>生成 URL 安全的随机分享码。</summary>
    public static string GenerateCode()
    {
        var bytes = RandomNumberGenerator.GetBytes(16);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}

/// <summary>文档访问日志：记录查看、下载与 AI 读取等访问行为。</summary>
public sealed class DocumentAccessLog : EntityBase
{
    /// <summary>日志主键。</summary>
    public long Id { get; set; }

    /// <summary>被访问的文档主键。</summary>
    public long DocumentId { get; set; }

    /// <summary>经分享访问时的分享主键。</summary>
    public long? ShareId { get; set; }

    /// <summary>登录用户主键；匿名访问为 <c>null</c>。</summary>
    public long? UserId { get; set; }

    /// <summary>访问动作（Preview/Download/SharePreview/ShareDownload/AiRead）。</summary>
    public string Action { get; set; } = "";

    /// <summary>访问者 IP（最多 64 字符）。</summary>
    public string? Ip { get; set; }

    /// <summary>访问者 User-Agent（最多 512 字符）。</summary>
    public string? UserAgent { get; set; }

    /// <summary>访问时间（UTC）。</summary>
    public DateTime CreateTime { get; set; }

    /// <summary>新建访问日志，校验动作类型并按列宽截断 IP 与 User-Agent。</summary>
    public static DocumentAccessLog Create(long documentId, long? shareId, long? userId, string action,
        string? ip, string? userAgent, DateTime nowUtc)
    {
        if (documentId <= 0 || action is not ("Preview" or "Download" or "SharePreview" or "ShareDownload"
                or "AiRead"))
        {
            throw new DomainException("访问日志参数无效");
        }
        return new DocumentAccessLog
        {
            DocumentId = documentId,
            ShareId = shareId,
            UserId = userId,
            Action = action,
            Ip = ip is { Length: > 64 } ? ip[..64] : ip,
            UserAgent = userAgent is { Length: > 512 } ? userAgent[..512] : userAgent,
            CreateTime = nowUtc
        };
    }
}
