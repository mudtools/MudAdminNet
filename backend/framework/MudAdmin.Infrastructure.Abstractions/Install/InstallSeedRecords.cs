namespace MudAdmin.Infrastructure.Abstractions.Install;

/// <summary>菜单种子行（安装向导初始化基础数据时使用）。</summary>
/// <param name="Demo">演示数据：仅安装时勾选"写入演示数据"或管理端手工导入才落库，运行期缺补同步永不补。</param>
/// <param name="I18nKey">内置菜单的国际化键；为空表示按 <paramref name="Name"/> 中文原样展示。</param>
public sealed record MenuSeed(
    long Id,
    long ParentId,
    string Name,
    int Order,
    string Type,
    string? Path,
    string? Component,
    string? Perms,
    string? Icon,
    bool Hidden = false,
    string Domain = MenuSeed.AdminDomain,
    long? BusinessAppId = null,
    bool Mobile = false,
    bool Demo = false,
    string? I18nKey = null,
    string? Group = null)
{
    /// <summary>管理域（平台治理与设计）。</summary>
    public const string AdminDomain = "admin";

    /// <summary>业务域（个人作业与业务应用）。</summary>
    public const string BizDomain = "biz";
}

/// <summary>字典类型种子。</summary>
public sealed record DictTypeSeed(long Id, string Name, string Type, bool Demo = false);

/// <summary>字典数据种子。</summary>
public sealed record DictDataSeed(long Id, string Type, string Label, string Value, int Sort, string? ListClass = null, string? CssClass = null, bool Default = false, bool Demo = false);

/// <summary>系统参数种子。</summary>
public sealed record ConfigSeed(long Id, string Name, string Key, string Value, string Type = "Y", string? Remark = null);

/// <summary>安装数据版本元数据（核心与模块共用的默认值）。</summary>
public static class InstallSeedMetadata
{
    /// <summary>数据版本（写入报告与 sys_config）。</summary>
    public const string SeedVersion = "1.6.1";
}

/// <summary>安装种子主键段基线（模块与核心的默认边界）。</summary>
public static class InstallSeedIdRanges
{
    /// <summary>核心菜单/按钮上界（不含）：1761400000000020000 起分配给新模块</summary>
    public const long CoreMenuEnd = 1761400000000020000L;

    /// <summary>新模块菜单起点：每个模块 1000 个</summary>
    public const long ModuleMenuStart = 1761400000000020000L;

    /// <summary>核心字典上界（不含）：核心字典类型 1761600000000000001 起、字典数据 1761601000000000001 起</summary>
    public const long CoreDictEnd = 1761602000000000000L;

    /// <summary>新模块字典起点</summary>
    public const long ModuleDictStart = 1761602000000000000L;

    /// <summary>核心参数上界（不含）</summary>
    public const long CoreConfigEnd = 1761700000000000100L;

    /// <summary>新模块参数起点</summary>
    public const long ModuleConfigStart = 1761700000000000100L;
}
