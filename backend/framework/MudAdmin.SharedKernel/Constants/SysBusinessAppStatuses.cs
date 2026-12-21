namespace MudAdmin.SharedKernel.Constants;

/// <summary>业务应用状态常量（sys_business_app.status）。</summary>
public static class SysBusinessAppStatuses
{
    /// <summary>草稿（未发布，仅管理端可见）</summary>
    public const string Draft = "draft";

    /// <summary>已发布（业务端可见）</summary>
    public const string Published = "published";

    /// <summary>已下线</summary>
    public const string Offline = "offline";
}
