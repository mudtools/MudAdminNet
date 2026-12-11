namespace MudAdmin.Infrastructure.Abstractions.Install;

/// <summary>
/// 模块安装种子贡献者：核心安装包不感知具体模块，模块自行声明需要在安装时初始化的种子数据
/// （菜单、按钮、字典、参数）以及模块自有表数据（如工作流分类、表达式与示例流程）。
/// 安装向导在基础数据步骤按已启用模块调用；声明数据由核心统一校验、落库与授权。
/// </summary>
public interface IInstallSeedContributor
{
    /// <summary>模块名（对应 <c>MudAdmin.Modules.{ModuleName}</c> 程序集族，三拆后为 <c>.Core</c>/<c>.Api</c>/<c>.Jobs</c>，用于判断模块是否启用）。</summary>
    string ModuleName { get; }

    /// <summary>编排顺序（小者先），用于父级依赖与报告排序。</summary>
    int Order { get; }

    /// <summary>
    /// 种子版本（写入 <c>sys_module_seed</c> 供报告与升级比较）。默认沿用核心安装数据版本，模块可覆盖。
    /// </summary>
    string SeedVersion => InstallSeedMetadata.SeedVersion;

    /// <summary>
    /// 模块占用的主键段；默认 <c>null</c> 表示使用新模块段（<see cref="InstallSeedIdRanges.ModuleMenuStart"/> 起）。
    /// 沿用源端既有 ID 段的模块必须显式声明，核心不再按模块名硬编码任何段位。
    /// </summary>
    SeedIdRange? IdRange => null;

    /// <summary>声明式种子数据，必须为纯函数（不查库、不读环境、无副作用）。</summary>
    ModuleSeedData GetSeedData();

    /// <summary>写入模块自有表种子数据，返回面向用户的中文摘要；必须保证幂等。</summary>
    Task<string?> SeedAsync(ISeedDataAccess seed, CancellationToken cancellationToken);

    /// <summary>
    /// 写入模块自有表的<b>演示数据</b>（示例流程、演示单据规则等），返回中文摘要；必须保证幂等。
    /// 只在安装勾选"演示数据"或管理端手工导入时调用，运行期缺补同步永不调用。
    /// </summary>
    Task<string?> SeedDemoAsync(ISeedDataAccess seed, CancellationToken cancellationToken)
        => Task.FromResult<string?>(null);
}

/// <summary>模块声明的种子数据集合。</summary>
/// <param name="Menus">菜单与按钮。</param>
/// <param name="DictTypes">字典类型。</param>
/// <param name="DictData">字典数据。</param>
/// <param name="Configs">系统参数。</param>
/// <param name="SelfServiceMenuIds">需要授权给“仅本人”演示角色的菜单范围。</param>
public sealed record ModuleSeedData(
    IReadOnlyList<MenuSeed> Menus,
    IReadOnlyList<DictTypeSeed> DictTypes,
    IReadOnlyList<DictDataSeed> DictData,
    IReadOnlyList<ConfigSeed> Configs,
    IReadOnlyCollection<long> SelfServiceMenuIds);

/// <summary>模块主键段（菜单与字典各一段，左闭右开），用于安装前的跨模块冲突校验。</summary>
/// <param name="MenuFrom">菜单/按钮主键下界（含）。</param>
/// <param name="MenuTo">菜单/按钮主键上界（不含）。</param>
/// <param name="DictFrom">字典类型/字典数据主键下界（含）。</param>
/// <param name="DictTo">字典类型/字典数据主键上界（不含）。</param>
public sealed record SeedIdRange(long MenuFrom, long MenuTo, long DictFrom, long DictTo);

/// <summary>参与安装种子编排的数据包（核心或某个已启用模块）。</summary>
/// <param name="ModuleName">模块名（核心固定为 <see cref="InstallSeedCatalog.CoreModuleName"/>）。</param>
/// <param name="Data">声明的种子数据。</param>
/// <param name="IdRange">模块声明的主键段；核心与未登记的模块由核心按默认段处理。</param>
public sealed record SeedBundle(string ModuleName, ModuleSeedData Data, SeedIdRange? IdRange = null);
