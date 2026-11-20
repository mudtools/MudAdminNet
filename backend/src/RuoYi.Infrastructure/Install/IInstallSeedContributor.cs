using FreeSql;

namespace RuoYi.Infrastructure.Install;

/// <summary>
/// 模块安装种子贡献者：核心安装包不感知具体模块，模块自行声明需要在安装时初始化的种子数据
/// （如工作流分类、表达式与示例流程）。安装向导在基础数据步骤按已启用模块调用。
/// </summary>
public interface IInstallSeedContributor
{
    /// <summary>模块名（与 <see cref="InstallOptions.ModuleAssemblies"/> 程序集名匹配，用于判断模块是否启用）。</summary>
    string ModuleName { get; }

    /// <summary>写入模块种子数据，返回面向用户的中文摘要；应保证幂等。</summary>
    Task<string?> SeedAsync(IFreeSql fsql, CancellationToken cancellationToken);
}
