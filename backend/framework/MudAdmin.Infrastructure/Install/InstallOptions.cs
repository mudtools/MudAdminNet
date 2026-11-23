using System.Reflection;

namespace MudAdmin.Infrastructure.Install;

/// <summary>安装向导基础设施选项（路径默认落在部署目录，便于容器挂载持久化）。</summary>
public sealed class InstallOptions
{
    /// <summary>部署根目录</summary>
    public string ContentRoot { get; set; } = AppContext.BaseDirectory;

    /// <summary>安装状态文件</summary>
    public string StateFile { get; set; } = string.Empty;

    /// <summary>安装完成后写入的配置覆盖文件（appsettings.Install.json）</summary>
    public string ConfigFile { get; set; } = string.Empty;

    /// <summary>安装日志文件</summary>
    public string LogFile { get; set; } = string.Empty;

    /// <summary>安装报告文件</summary>
    public string ReportFile { get; set; } = string.Empty;

    /// <summary>服务器本机访问安装入口时是否免令牌（默认允许）</summary>
    public bool AllowLocalTokenBypass { get; set; } = true;

    /// <summary>是否强制托管模式（null 表示按环境自动识别）</summary>
    public bool? ManagedMode { get; set; }

    /// <summary>安装数据版本（写入报告与系统参数）</summary>
    public string Version { get; set; } = "1.0.0";

    /// <summary>参与实体映射的模块程序集（安装建表时一并同步模块表结构）</summary>
    public Assembly[] ModuleAssemblies { get; set; } = [];
}
