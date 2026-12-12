using System.Reflection;

namespace MudAdmin.Seeding;

/// <summary>种子引擎选项：参与种子声明的模块程序集（与安装向导选项 <c>InstallOptions</c> 解耦）。</summary>
public sealed class SeedOptions
{
    /// <summary>参与种子声明的模块程序集。</summary>
    public Assembly[] ModuleAssemblies { get; set; } = [];
}