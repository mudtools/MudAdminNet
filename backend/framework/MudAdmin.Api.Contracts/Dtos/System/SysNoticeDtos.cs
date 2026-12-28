using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Excel;

namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>
/// 通知公告视图对象（createByName 由翻译管线回填）。
/// </summary>
public class SysNoticeVo
{
    /// <summary>公告ID</summary>
    [ExcelColumn("公告序号", Order = 1)]
    public long NoticeId { get; set; }

    /// <summary>公告标题</summary>
    [ExcelColumn("公告标题", Order = 2)]
    public string? NoticeTitle { get; set; }

    /// <summary>公告类型（1通知 2公告）</summary>
    [ExcelColumn("公告类型", Order = 3, DictType = "sys_notice_type")]
    public string? NoticeType { get; set; }

    /// <summary>公告内容</summary>
    public string? NoticeContent { get; set; }

    /// <summary>公告状态（0正常 1关闭）</summary>
    [ExcelColumn("公告状态", Order = 4, DictType = "sys_notice_status")]
    public string? Status { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>创建者</summary>
    public long? CreateBy { get; set; }

    /// <summary>创建者账号（翻译回填，源 @Translation(USER_ID_TO_NAME, mapper = "createBy")）</summary>
    [Translation(TranslationType.UserIdToName, Mapper = nameof(CreateBy))]
    [ExcelColumn("创建者", Order = 5)]
    public string? CreateByName { get; set; }

    /// <summary>创建时间（yyyy-MM-dd HH:mm:ss）</summary>
    [ExcelColumn("创建时间", Order = 6)]
    public DateTime? CreateTime { get; set; }
}

/// <summary>通知公告业务对象（列表筛选与新增/修改共用）</summary>
public class SysNoticeBo
{
    /// <summary>公告ID（编辑必填）</summary>
    public long? NoticeId { get; set; }

    /// <summary>公告标题</summary>
    public string? NoticeTitle { get; set; }

    /// <summary>公告类型（1通知 2公告）</summary>
    public string? NoticeType { get; set; }

    /// <summary>公告内容</summary>
    public string? NoticeContent { get; set; }

    /// <summary>公告状态（0正常 1关闭）</summary>
    public string? Status { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}
