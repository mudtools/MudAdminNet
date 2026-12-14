using System.ComponentModel;
using System.Text;

namespace MudAdmin.Infrastructure.Hosting;

/// <summary>
/// 控制台输出编码统一到 UTF-8：Windows 控制台默认代码页（CI runner 为 CP437）为单字节编码，
/// 中文日志会被写成 '?'，重定向到管道后不可逆，宿主启动标记一类的中文判据因此无法匹配，
/// CI 日志里的中文也全部丢失。
/// </summary>
public static class ConsoleEncoding
{
    /// <summary>把控制台输出切换为 UTF-8（不带 BOM），须在任何控制台输出之前调用。</summary>
    public static void EnsureUtf8()
    {
        // Unix 控制台编码恒为 UTF-8，无需切换
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        }
        catch (Exception ex) when (ex is IOException or Win32Exception)
        {
            // 无可用控制台句柄时（服务 / 容器）无法切换代码页，保持平台默认行为
        }
    }
}
