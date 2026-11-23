using MudAdmin.Infrastructure.Configuration;

namespace MudAdmin.UnitTests;

/// <summary>
/// 配置文件定位（Api 与 JobWorker 共用）：
/// 可选文件缺失必须"静默跳过"而不是抛异常（首次安装前没有 appsettings.Install.json），
/// 必需文件缺失则必须立刻失败并给出查找位置，不允许静默退化。
/// </summary>
public sealed class ConfigFileExtensionsTests
{
    [Fact]
    public void 可选文件缺失应返回null()
    {
        var missing = $"missing-{Guid.NewGuid():N}.json";

        Assert.Null(ConfigFileExtensions.ResolveOptional(missing, Path.GetTempPath()));
    }

    [Fact]
    public void 可选文件存在时应返回绝对路径()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mudadmin-cfg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var fileName = $"cfg-{Guid.NewGuid():N}.json";
            var path = Path.Combine(directory, fileName);
            File.WriteAllText(path, "{}");

            Assert.Equal(path, ConfigFileExtensions.ResolveOptional(fileName, directory));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void 必需文件缺失应抛出带定位提示的异常()
    {
        var missing = $"missing-{Guid.NewGuid():N}.json";

        var exception = Assert.Throws<FileNotFoundException>(() =>
            ConfigFileExtensions.ResolveRequired(missing, Path.GetTempPath()));

        Assert.Contains(missing, exception.Message);
    }

    [Fact]
    public void 安装配置文件名为约定名称()
    {
        Assert.Equal("appsettings.Install.json", ConfigFileExtensions.InstallFileName);
        Assert.Equal("appsettings.Shared.json", ConfigFileExtensions.SharedFileName);
    }
}
