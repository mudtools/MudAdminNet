using System.Globalization;
using System.Runtime.CompilerServices;

namespace MudAdmin.IntegrationTests;

/// <summary>
/// 测试进程文化固定为 zh-CN：词条与格式化断言依赖 <see cref="CultureInfo.CurrentUICulture"/>，
/// 而 runner 的系统区域（CI 为 en-US）会让未显式设文化的线程拿到英文词条或异构格式。
/// 显式赋值 CurrentUICulture/CurrentCulture 的用例不受此默认值影响。
/// </summary>
internal static class TestGlobalization
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        var culture = new CultureInfo("zh-CN");
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }
}
