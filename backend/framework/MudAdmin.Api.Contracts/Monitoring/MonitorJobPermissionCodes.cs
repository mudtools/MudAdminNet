namespace MudAdmin.Api.Contracts.Monitoring;

/// <summary>
/// 调度中心任务权限码字面量：种子数据、管理端控制器授权、AI 提案工具登记与确认端点分流共用同一组常量，
/// 避免同一权限在四处各写一次字符串导致口径漂移。
/// </summary>
public static class MonitorJobPermissionCodes
{
    /// <summary>任务查询</summary>
    public const string List = "monitor:job:list";

    /// <summary>执行日志查询（调度日志类 AI 只读工具的功能权限）</summary>
    public const string JobLogList = "monitor:jobLog:list";

    /// <summary>手动触发（对话触发提案的确认权限）</summary>
    public const string Trigger = "monitor:job:trigger";

    /// <summary>暂停（对话暂停提案的确认权限）</summary>
    public const string Pause = "monitor:job:pause";

    /// <summary>恢复（对话恢复提案的确认权限）</summary>
    public const string Resume = "monitor:job:resume";

    /// <summary>新增（对话新建任务提案的确认权限）</summary>
    public const string Add = "monitor:job:add";

    /// <summary>编辑（对话修改任务提案的确认权限）</summary>
    public const string Edit = "monitor:job:edit";
}
