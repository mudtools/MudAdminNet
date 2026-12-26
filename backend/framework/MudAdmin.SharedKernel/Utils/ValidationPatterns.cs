using System.Text.RegularExpressions;

namespace MudAdmin.SharedKernel.Utils;

/// <summary>
/// 用户输入格式校验的统一定义（源 RegexConstants / RegexValidator）：
/// 只收纳「跨层复用」或「对外输入契约」的模式；协议解析、安全清洗、动态拼接的正则留在各自组件内。
/// 全部走 [GeneratedRegex]，编译期生成，避免运行时编译与裁剪告警。
/// </summary>
public static partial class ValidationPatterns
{
    /// <summary>中国大陆手机号（源 RegexConstants.MOBILE）</summary>
    [GeneratedRegex(@"^1[3-9]\d{9}$", RegexOptions.CultureInvariant)]
    public static partial Regex Mobile();

    /// <summary>邮箱（源 RegexValidator.isEmail）</summary>
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.CultureInvariant)]
    public static partial Regex Email();

    /// <summary>登录账号：字母开头，4–30 位字母/数字/下划线（安装向导管理员账号）</summary>
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]{3,29}$", RegexOptions.CultureInvariant)]
    public static partial Regex UserName();

    /// <summary>数据库/缓存主机：字母、数字、点、下划线、冒号、方括号、短横线</summary>
    [GeneratedRegex(@"^[A-Za-z0-9._:\[\]-]{1,255}$", RegexOptions.CultureInvariant)]
    public static partial Regex Host();

    /// <summary>MySQL 数据库名</summary>
    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,64}$", RegexOptions.CultureInvariant)]
    public static partial Regex MySqlDatabaseName();

    /// <summary>SQL Server 数据库名</summary>
    [GeneratedRegex(@"^[A-Za-z0-9_$-]{1,64}$", RegexOptions.CultureInvariant)]
    public static partial Regex SqlServerDatabaseName();

    /// <summary>PostgreSQL 数据库名（小写字母/下划线开头）</summary>
    [GeneratedRegex(@"^[a-z_][a-z0-9_]{0,62}$", RegexOptions.CultureInvariant)]
    public static partial Regex PostgreSqlDatabaseName();

    /// <summary>Oracle 服务名 / Schema（字母开头，最长 30 位）</summary>
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_$#]{0,29}$", RegexOptions.CultureInvariant)]
    public static partial Regex OracleDatabaseName();

    /// <summary>字典类型编码：小写字母开头，仅小写字母/数字/下划线</summary>
    [GeneratedRegex(@"^[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    public static partial Regex DictTypeCode();

    /// <summary>MCP 服务名称：小写字母/数字开头，仅小写字母/数字/下划线/短横线</summary>
    [GeneratedRegex(@"^[a-z0-9][a-z0-9_-]*$", RegexOptions.CultureInvariant)]
    public static partial Regex AiModelKey();

    /// <summary>
    /// AI 模型标识：仅要求可见 ASCII（0x21–0x7E），不允许空白、控制字符与非 ASCII。
    /// 放开大小写与符号是为了直接复用上游模型名（如 <c>teleai/xing4.1-preview:free</c>），
    /// 避免管理员为填标识反复改写；空白/控制字符仍禁，保证 Redis 计数键与日志可读。
    /// </summary>
    [GeneratedRegex(@"^[!-~]+$", RegexOptions.CultureInvariant)]
    public static partial Regex AiModelIdentifier();

    /// <summary>权限码：空串或 <c>域:资源:动作</c>，各段允许字母/数字/下划线，后两段允许 *</summary>
    [GeneratedRegex(@"^$|^[a-zA-Z0-9_]+:[a-zA-Z0-9_*]+:[a-zA-Z0-9_*]+$", RegexOptions.CultureInvariant)]
    public static partial Regex PermissionCode();

    /// <summary>跨模块标识符：字母或下划线开头，1–64 位字母/数字/下划线（单据编码变量、节点 ID、表单字段）</summary>
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.CultureInvariant)]
    public static partial Regex Identifier64();

    /// <summary>单据编号规则编码：字母开头，3–64 位字母/数字/下划线</summary>
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]{2,63}$", RegexOptions.CultureInvariant)]
    public static partial Regex BillRuleCode();

    /// <summary>带短横线的业务标识：字母开头，1–64 位字母/数字/下划线/短横线</summary>
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_-]{0,63}$", RegexOptions.CultureInvariant)]
    public static partial Regex DashedIdentifier64();

    /// <summary>AI 资产标识：小写字母开头，仅小写字母/数字/点/下划线/短横线</summary>
    [GeneratedRegex(@"^[a-z][a-z0-9._-]*$", RegexOptions.CultureInvariant)]
    public static partial Regex AiAssetKey();

    /// <summary>文档模板占位符：<c>${...}</c> 形式，键名最长 128 位</summary>
    [GeneratedRegex(@"\$\{([A-Za-z0-9_.\[\]]{1,128})\}", RegexOptions.CultureInvariant)]
    public static partial Regex TemplatePlaceholder();

    /// <summary>orderBy 白名单：匹配任何不允许出现在排序串中的字符（用于剔除注入）</summary>
    [GeneratedRegex("[^a-zA-Z0-9_ ,]", RegexOptions.CultureInvariant)]
    public static partial Regex OrderByUnsafeChars();

    /// <summary>
    /// 答案中的裸引用编号 <c>[n]</c>：仅用于「本轮无注入片段」时剥离残留死引用，
    /// 不做归一化后进入引用绑定（绑定层只认规范标记 <c>[ID:n]</c>，避免正文下标被误挂）。
    /// </summary>
    [GeneratedRegex(@"\[([1-9]\d{0,2})\](?!\()", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    public static partial Regex BareCitationMarker();
}
