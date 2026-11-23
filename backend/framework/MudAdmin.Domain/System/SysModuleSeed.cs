namespace MudAdmin.Domain.System;

/// <summary>
/// 模块种子注册表（sys_module_seed）：记录各模块最近一次种子同步的版本、时间与明细。
/// 仅用于报告、版本比较与模块裁剪治理，<b>不是</b>幂等的前提（幂等仍由“只补缺”保证）。
/// </summary>
public sealed class SysModuleSeed
{
    /// <summary>模块名（与 <c>IInstallSeedContributor.ModuleName</c> 一致；核心为 Core）</summary>
    public string ModuleName { get; set; } = string.Empty;

    /// <summary>最近一次同步时的种子版本</summary>
    public string SeedVersion { get; set; } = string.Empty;

    /// <summary>最近一次同步时间（UTC）</summary>
    public DateTime AppliedAt { get; set; }

    /// <summary>同步明细（JSON：声明数量、菜单 ID、字典类型、参数键、同步时间）</summary>
    public string? Detail { get; set; }

    /// <summary>
    /// 模块当前未启用，其登记菜单已被安装/同步流程停用（<c>status=1</c>，数据保留）。
    /// 模块重新启用后由下一次同步把受治理停用的菜单恢复为正常状态。
    /// </summary>
    public bool Disabled { get; set; }
}
