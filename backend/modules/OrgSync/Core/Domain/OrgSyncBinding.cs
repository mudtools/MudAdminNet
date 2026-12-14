namespace MudAdmin.Modules.OrgSync.Domain;

/// <summary>
/// 三方绑定关系（org_sync_binding）：外部对象 → 本地部门/用户的唯一映射。
/// 认领键优先级：union_id（稳定优先） &gt; employee_no（跨源同人归并） &gt; nick_name + primary_dept_name &gt; user_name + primary_dept_name。
/// </summary>
public class OrgSyncBinding : AuditableEntity
{
    /// <summary>source 长度上限</summary>
    public const int MaxSourceLength = 32;

    /// <summary>external_type 长度上限（dept / user）</summary>
    public const int MaxExternalTypeLength = 16;

    /// <summary>external_id 长度上限</summary>
    public const int MaxExternalIdLength = 128;

    /// <summary>union_id 长度上限</summary>
    public const int MaxUnionIdLength = 128;

    /// <summary>指纹长度上限（参与同步字段的稳定哈希，十六进制小写）</summary>
    public const int MaxFingerprintLength = 64;

    /// <summary>绑定有效标记</summary>
    public const string BoundFlag = "1";

    /// <summary>解绑标记</summary>
    public const string UnboundFlag = "0";

    /// <summary>记录主键</summary>
    public long Id { get; set; }

    /// <summary>带源标识</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>外部对象类型（dept / user）</summary>
    public string ExternalType { get; set; } = string.Empty;

    /// <summary>外部对象 id</summary>
    public string ExternalId { get; set; } = string.Empty;

    /// <summary>外部 union_id（同一开发者下稳定标识，认领最高优先级）</summary>
    public string? UnionId { get; set; }

    /// <summary>本地对象 id（sys_dept.dept_id / sys_user.user_id）</summary>
    public long LocalId { get; set; }

    /// <summary>绑定状态（1有效 0解绑）</summary>
    public string BindStatus { get; set; } = BoundFlag;

    /// <summary>最后同步时间</summary>
    public DateTime? LastSyncTime { get; set; }

    /// <summary>参与同步字段的稳定指纹；相同则视为无变化，跳过写入（幂等判据）</summary>
    public string? Fingerprint { get; set; }

    /// <summary>连续未在三方快照中出现的次数（宽限期满才可停用）</summary>
    public int MissCount { get; set; }

    public static OrgSyncBinding Create(string source, string externalType, string externalId,
        string? unionId, long localId)
    {
        Validate(source, externalType, externalId);
        if (unionId is { Length: > MaxUnionIdLength })
        {
            throw new DomainException($"union_id 不超过 {MaxUnionIdLength} 字");
        }

        return new OrgSyncBinding
        {
            Source = source.Trim(),
            ExternalType = externalType,
            ExternalId = externalId,
            UnionId = string.IsNullOrWhiteSpace(unionId) ? null : unionId,
            LocalId = localId,
            BindStatus = BoundFlag
        };
    }

    /// <summary>更新本地对象 id（认领重定向）与同步时间</summary>
    public void Relink(long localId, DateTime syncTime)
    {
        LocalId = localId;
        LastSyncTime = syncTime;
    }

    /// <summary>回写本次成功同步的指纹与时间，清零漏见计数</summary>
    public void MarkSeen(string? fingerprint, DateTime syncTime)
    {
        Fingerprint = fingerprint;
        LastSyncTime = syncTime;
        MissCount = 0;
    }

    /// <summary>本次快照未见：累加漏见计数（宽限期满才允许停用）</summary>
    public void MarkMissed() => MissCount++;

    /// <summary>解绑（删除仍存在于三方时由 Planner 生成 DeleteOp）</summary>
    public void Unbind() => BindStatus = UnboundFlag;

    public bool IsBound => BindStatus == BoundFlag;

    private static void Validate(string source, string externalType, string externalId)
    {
        if (string.IsNullOrWhiteSpace(source) || source.Length > MaxSourceLength)
        {
            throw new DomainException("带源标识必填且不超过 32 字");
        }
        if (externalType is not ("dept" or "user"))
        {
            throw new DomainException("外部对象类型只能是 dept 或 user");
        }
        if (string.IsNullOrWhiteSpace(externalId) || externalId.Length > MaxExternalIdLength)
        {
            throw new DomainException("外部对象 id 必填且不超过 128 字");
        }
    }
}
