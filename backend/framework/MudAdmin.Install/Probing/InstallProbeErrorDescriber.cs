namespace MudAdmin.Install;

/// <summary>
/// 数据库/向量连接异常的分类纯函数：把驱动原始消息映射为面向非技术客户的中文原因与建议。
/// 文案与历史实现保持一致，重构不得借分类调整提示口径。
/// </summary>
public static partial class InstallProbeErrorDescriber
{
    internal static (string Category, string Message, string Advice) ClassifyDatabaseError(Exception exception)
    {
        var text = (exception.Message + " " + exception.InnerException?.Message).ToLowerInvariant();

        if (text.Contains("unable to open database file", StringComparison.Ordinal)
            || text.Contains("sqlite error 14", StringComparison.Ordinal))
        {
            return ("data", "无法打开数据库文件", "请检查数据库文件路径是否正确、所在目录是否可写，然后重试。");
        }

        if (text.Contains("file is not a database", StringComparison.Ordinal)
            || text.Contains("file is encrypted", StringComparison.Ordinal)
            || text.Contains("not a database", StringComparison.Ordinal))
        {
            return ("data", "数据库文件格式不正确", "请选择一个全新的 SQLite 文件路径，或联系运维确认文件未被损坏。");
        }

        if (text.Contains("database is locked", StringComparison.Ordinal)
            || text.Contains("sqlite error 5", StringComparison.Ordinal))
        {
            return ("busy", "数据库文件正被占用", "请关闭其他正在使用该数据库文件的程序后重试。");
        }

        if (text.Contains("readonly", StringComparison.Ordinal) || text.Contains("read-only", StringComparison.Ordinal))
        {
            return ("permission", "数据库文件不可写", "请检查数据库文件及其目录的写入权限后重试。");
        }

        if (text.Contains("ora-01017", StringComparison.Ordinal)
            || text.Contains("invalid username/password", StringComparison.Ordinal)
            || text.Contains("login failed", StringComparison.Ordinal))
        {
            return ("auth", "数据库账号或密码不正确", "请核对用户名、密码，以及数据库账号是否允许从当前服务器访问。");
        }

        if (text.Contains("ora-12505", StringComparison.Ordinal) || text.Contains("ora-12514", StringComparison.Ordinal)
            || text.Contains("ora-12154", StringComparison.Ordinal)
            || text.Contains("listener", StringComparison.Ordinal) || text.Contains("service name", StringComparison.Ordinal))
        {
            return ("network", "无法连接 Oracle 服务", "请核对服务名、主机与端口，并确认监听器已启动。");
        }

        if (text.Contains("access denied", StringComparison.Ordinal) || text.Contains("authentication", StringComparison.Ordinal)
            || text.Contains("password", StringComparison.Ordinal))
        {
            return ("auth", "数据库账号或密码不正确", "请核对用户名、密码，以及数据库账号是否允许从当前服务器访问。");
        }

        if (text.Contains("unknown database", StringComparison.Ordinal) || text.Contains("cannot open database", StringComparison.Ordinal)
            || text.Contains("does not exist", StringComparison.Ordinal))
        {
            return ("data", "数据库不存在", "请勾选“数据库不存在时自动创建”，或让运维先创建数据库。");
        }

        if (text.Contains("denied", StringComparison.Ordinal) || text.Contains("privilege", StringComparison.Ordinal)
            || text.Contains("permission", StringComparison.Ordinal))
        {
            return ("permission", "数据库账号权限不足", "安装需要建库和建表权限，请更换账号或由运维授权。");
        }

        if (text.Contains("timeout", StringComparison.Ordinal) || text.Contains("timed out", StringComparison.Ordinal)
            || text.Contains("unable to connect", StringComparison.Ordinal)
            || text.Contains("connection refused", StringComparison.Ordinal) || text.Contains("no such host", StringComparison.Ordinal)
            || text.Contains("network", StringComparison.Ordinal))
        {
            return ("network", "无法连接数据库", "请检查主机、端口、防火墙，并确认数据库服务已启动。");
        }

        return ("internal", "数据库连接失败", "请检查连接信息后重试；若仍失败，请下载日志并联系技术支持。");
    }
}
