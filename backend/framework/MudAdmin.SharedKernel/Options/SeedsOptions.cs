namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// 种子数据运行期补种配置（配置节 <c>Seeds</c>）：启动后自动缺补菜单/字典/参数。
/// </summary>
public sealed class SeedsOptions
{
    /// <summary>配置节名</summary>
    public const string SectionName = "Seeds";

    /// <summary>启动后自动补种（默认开启）</summary>
    public bool AutoSync { get; set; } = true;

    /// <summary>
    /// 模块裁剪后停用其菜单而不删除（sys_module_seed.disabled 打标，重新启用后自动恢复 status=0）
    /// </summary>
    public bool DisableOrphanedMenus { get; set; } = true;
}
