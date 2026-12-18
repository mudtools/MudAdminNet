using System.Reflection;

using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Seeding;

namespace MudAdmin.ContractTests;

/// <summary>
/// 模块种子贡献者必须注册进宿主 DI：<see cref="ModuleSeedSynchronizer"/> 只消费容器中的
/// <see cref="IInstallSeedContributor"/>，仅在模块程序集里声明类而不注册，安装与启动补种会静默漏掉该模块的字典/菜单。
/// </summary>
public sealed class ModuleSeedRegistrationTests(ApiHostFactory factory) : IClassFixture<ApiHostFactory>
{
    [Fact]
    public void 模块种子贡献者应全部注册到宿主容器()
    {
        foreach (var name in typeof(Program).Assembly.GetReferencedAssemblies()
                     .Where(name => name.Name!.StartsWith("MudAdmin.Modules.", StringComparison.Ordinal)))
        {
            Assembly.Load(name);
        }

        var moduleAssemblies = AppDomain.CurrentDomain.GetAssemblies()
            .Where(assembly => assembly.GetName().Name!.StartsWith("MudAdmin.Modules.", StringComparison.Ordinal))
            .ToArray();
        var declared = InstallSeedCatalog.LoadContributors(moduleAssemblies)
            .Select(contributor => contributor.GetType())
            .ToArray();
        var registered = factory.Services.GetServices<IInstallSeedContributor>()
            .Select(contributor => contributor.GetType())
            .ToHashSet();

        var missing = declared.Where(type => !registered.Contains(type)).ToArray();
        Assert.True(missing.Length == 0,
            "以下模块种子贡献者已声明但未注册到宿主 DI：\n  "
            + string.Join("\n  ", missing.Select(type => type.FullName)));
    }
}
