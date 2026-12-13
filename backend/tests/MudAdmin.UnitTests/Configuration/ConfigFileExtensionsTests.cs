using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using MudAdmin.Infrastructure.Configuration;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Configuration;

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

    [Fact]
    public void 安装配置路径固定在内容根下且文件不存在也返回()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mudadmin-install-cfg-" + Guid.NewGuid().ToString("N"));
        var expected = Path.Combine(Path.GetFullPath(directory), ConfigFileExtensions.InstallFileName);

        // 首次安装前文件必然不存在：仍必须返回同一路径，保证配置源注册与向导写入指向同一文件
        Assert.Equal(expected, ConfigFileExtensions.ResolveInstallConfigPath(directory));
        Assert.False(File.Exists(expected));
    }

    [Fact]
    public void 自定义安装配置路径应同时用于配置源监听与重载()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mudadmin-install-cfg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var relativePath = Path.Combine("config", "install.json");
            var expected = ConfigFileExtensions.ResolveInstallConfigPath(directory, relativePath);
            Assert.Equal(Path.Combine(directory, relativePath), expected);
            Directory.CreateDirectory(Path.GetDirectoryName(expected)!);

            var configuration = new ConfigurationManager();
            configuration.AddMudAdminInstallConfiguration(directory, relativePath);
            File.WriteAllText(expected,
                """{ "FreeSql": { "Provider": "sqlite", "ConnectionString": "Data Source=custom.db" } }""");

            Assert.True(configuration.TryReload(out var error));
            Assert.Null(error);
            Assert.Equal("Data Source=custom.db", configuration["FreeSql:ConnectionString"]);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void 向导写入配置后显式重载即可读到新值()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mudadmin-install-cfg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var configuration = new ConfigurationManager();
            configuration.AddMudAdminInstallConfiguration(directory);
            Assert.True(string.IsNullOrEmpty(configuration["FreeSql:ConnectionString"]));

            // 模拟安装向导落盘（原子替换前的中间态不重要，重载读的是最终文件）
            File.WriteAllText(ConfigFileExtensions.ResolveInstallConfigPath(directory),
                """
                {
                  "FreeSql": { "Provider": "sqlite", "ConnectionString": "Data Source=after-install.db" },
                  "Redis": { "Configuration": "127.0.0.1:6379", "Database": 2 }
                }
                """);

            Assert.True(configuration.TryReload(out var error));
            Assert.Null(error);
            Assert.Equal("Data Source=after-install.db", configuration["FreeSql:ConnectionString"]);
            Assert.Equal("127.0.0.1:6379", configuration["Redis:Configuration"]);
            Assert.Equal("2", configuration["Redis:Database"]);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void 重载后选项监视器应看到新连接串()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mudadmin-install-cfg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var configuration = new ConfigurationManager();
            configuration.AddMudAdminInstallConfiguration(directory);

            var services = new ServiceCollection();
            services.Configure<FreeSqlOptions>(configuration.GetSection("FreeSql"));
            using var provider = services.BuildServiceProvider();
            var monitor = provider.GetRequiredService<IOptionsMonitor<FreeSqlOptions>>();
            Assert.True(string.IsNullOrEmpty(monitor.CurrentValue.ConnectionString));

            File.WriteAllText(ConfigFileExtensions.ResolveInstallConfigPath(directory),
                """{ "FreeSql": { "Provider": "sqlite", "ConnectionString": "Data Source=after-install.db" } }""");
            Assert.True(configuration.TryReload(out _));

            // 运行期热加载依赖这条链路：配置源重载 → IOptionsMonitor.CurrentValue 跟随更新
            Assert.Equal("Data Source=after-install.db", monitor.CurrentValue.ConnectionString);
            Assert.Equal("sqlite", monitor.CurrentValue.Provider);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void 共享环境覆盖应赢共享基线且宿主配置仍最高()
    {
        var configuration = new ConfigurationManager();
        configuration.AddMudAdminSharedConfiguration(environmentName: "Development");

        // 共享环境覆盖（appsettings.Shared.Development.json）必须赢共享基线（appsettings.Shared.json）：
        // 基线 Oss:RootPath=upload / UseAdoStore=false，开发覆盖为 ../../data/upload / true
        Assert.Equal("../../data/upload", configuration["Oss:RootPath"]);
        Assert.Equal("True", configuration["Scheduling:UseAdoStore"]);

        // 未被环境覆盖的基线键仍生效（共享文件是合并而非替换）
        Assert.Equal("Single", configuration["Scheduling:InstanceRegistry"]);

        // 宿主配置在共享源之后追加：插入位置在 Sources 底部，宿主基线必须覆盖共享环境覆盖
        configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Oss:RootPath"] = "host-root"
        });
        Assert.Equal("host-root", configuration["Oss:RootPath"]);
        Assert.Equal("True", configuration["Scheduling:UseAdoStore"]);
    }

    [Fact]
    public void Local环境应回退加载Development共享覆盖()
    {
        var configuration = new ConfigurationManager();
        configuration.AddMudAdminSharedConfiguration(environmentName: "Local");

        // Local 与 Development 等价（HostEnvironmentNames.IsDevelopmentLike），开发覆盖只有一份：
        // 不回退会让 Local 拿不到 Encryption:Password，被启动自检拒绝（配置一致性自检失败）
        Assert.Equal("../../data/upload", configuration["Oss:RootPath"]);
        Assert.Equal("True", configuration["Scheduling:UseAdoStore"]);
        Assert.False(string.IsNullOrWhiteSpace(configuration["Encryption:Password"]));
    }

    [Fact]
    public void 共享环境覆盖文件缺失时不报错且基线仍生效()
    {
        var configuration = new ConfigurationManager();
        configuration.AddMudAdminSharedConfiguration(environmentName: "NoSuchEnvironment");

        // 覆盖文件不存在时静默跳过，基线值原样生效
        Assert.Equal("upload", configuration["Oss:RootPath"]);
        Assert.Equal("False", configuration["Scheduling:UseAdoStore"]);
    }
}
