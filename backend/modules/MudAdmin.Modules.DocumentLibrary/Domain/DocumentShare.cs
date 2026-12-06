using System.Security.Cryptography;

using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.DocumentLibrary.Domain;

public sealed class DocumentShare : ConcurrencyEntity, IAggregateRoot
{
    public long Id { get; set; }
    public long DocumentId { get; set; }
    public string ShareCode { get; set; } = "";
    public string? PasswordHash { get; set; }
    public DateTime ExpireTime { get; set; }
    public long VisitCount { get; set; }
    public long? MaxVisit { get; set; }
    public long? CancelledBy { get; set; }
    public DateTime? CancelledTime { get; set; }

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

    public bool IsCancelled => CancelledBy is not null || CancelledTime is not null;

    public bool IsExpired(DateTime nowUtc) => ExpireTime <= nowUtc;

    public bool IsExhausted => MaxVisit is { } max && VisitCount >= max;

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

    public static string GenerateCode()
    {
        var bytes = RandomNumberGenerator.GetBytes(16);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}

public sealed class DocumentAccessLog : EntityBase
{
    public long Id { get; set; }
    public long DocumentId { get; set; }
    public long? ShareId { get; set; }
    public long? UserId { get; set; }
    public string Action { get; set; } = "";
    public string? Ip { get; set; }
    public string? UserAgent { get; set; }
    public DateTime CreateTime { get; set; }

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
