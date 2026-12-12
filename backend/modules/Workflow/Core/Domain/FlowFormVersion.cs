namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 表单版本（flow_form_version）：一表一义，同一表头下按整数版本递增，历史单据按固化版本渲染。
/// 草稿版本（is_publish=0）可改结构；发布后不可变，只能复制出新草稿；被新版本发布后自动转为已失效(9)。
/// 版本行随草稿整表删除物理删除，不挂逻辑删除。
/// </summary>
public class FlowFormVersionRecord : AuditableEntity
{
    /// <summary>发布状态：草稿（版本可改）</summary>
    public const int Draft = WorkflowPublishStatus.Unpublished;

    /// <summary>发布状态：已发布（当前版本，不可改）</summary>
    public const int Published = WorkflowPublishStatus.Published;

    /// <summary>发布状态：已失效（被更新版本取代或表单失效）</summary>
    public const int Invalid = WorkflowPublishStatus.Expired;

    /// <summary>主键id</summary>
    public long Id { get; set; }

    /// <summary>表单表头id（flow_form.id）</summary>
    public long FormId { get; set; }

    /// <summary>版本号（同一表头内递增，从 1 开始）</summary>
    public int Version { get; set; }

    /// <summary>表单结构（内置表单 rule JSON；业务表单为空）</summary>
    public string? FormContent { get; set; }

    /// <summary>发布状态（0草稿 1已发布 9已失效）</summary>
    public int IsPublish { get; set; }

    /// <summary>变更说明</summary>
    public string? ChangeLog { get; set; }

    /// <summary>发布时间</summary>
    public DateTime? PublishedAt { get; set; }

    /// <summary>草稿版本可改结构</summary>
    public bool IsDraft() => IsPublish == Draft;

    /// <summary>创建草稿版本</summary>
    public static FlowFormVersionRecord CreateDraft(long formId, int version, string? formContent)
    {
        // 初始草稿随新表头插入，插入前尚无雪花 id；负值仍非法。
        if (formId < 0)
        {
            throw new DomainException("表单id不能为负数");
        }
        if (version <= 0)
        {
            throw new DomainException("表单版本号必须为正整数");
        }
        return new FlowFormVersionRecord
        {
            FormId = formId,
            Version = version,
            FormContent = formContent,
            IsPublish = Draft
        };
    }

    /// <summary>保存结构（仅草稿版本）</summary>
    public void SaveContent(string? formContent)
    {
        EnsureDraft(IsPublish == Published ? "表单已发布，不能修改表单内容" : "表单已失效，不能修改表单内容");
        FormContent = formContent;
    }

    /// <summary>发布版本（仅草稿；内容完整性由应用层按表单类型校验）</summary>
    public void Publish(DateTime publishedAt)
    {
        EnsureDraft(IsPublish == Published ? "表单已发布，不能重复发布" : "表单已失效，不能发布");
        IsPublish = Published;
        PublishedAt = publishedAt;
    }

    /// <summary>被更新版本取代或表单失效</summary>
    public void Invalidate()
    {
        if (IsPublish != Published)
        {
            return;
        }
        IsPublish = Invalid;
    }

    private void EnsureDraft(string message)
    {
        if (IsPublish != Draft)
        {
            throw new DomainException(message);
        }
    }
}

/// <summary>表单版本号规则：同一表头内取最大整数版本递增。</summary>
public static class FlowFormVersion
{
    /// <summary>下一版本号：max(n)+1；无有效版本时返回 1</summary>
    public static int Next(IEnumerable<int> versions)
    {
        var max = 0;
        foreach (var version in versions)
        {
            max = Math.Max(max, version);
        }
        return max + 1;
    }

    /// <summary>展示用版本号（v1/v2/...）</summary>
    public static string Format(int version) => $"v{version}";

    /// <summary>解析展示版本号（vN → N；非法/缺省返回 null）</summary>
    public static int? Parse(string? display)
    {
        if (string.IsNullOrWhiteSpace(display))
        {
            return null;
        }
        var value = display.Trim();
        if (value[0] is 'v' or 'V')
        {
            value = value[1..];
        }
        return int.TryParse(value, out var version) && version > 0 ? version : null;
    }
}
