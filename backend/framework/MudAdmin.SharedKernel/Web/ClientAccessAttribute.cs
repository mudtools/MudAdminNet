namespace MudAdmin.SharedKernel.Web;

/// <summary>
/// 客户端域/设备端点策略。未标注的 MVC 端点默认仅 admin/pc；
/// 业务端点显式放行，操作级声明优先于控制器级声明。
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class ClientAccessAttribute(string domains, string deviceTypes) : Attribute
{
    /// <summary>
    /// 允许的客户端域。
    /// </summary>
    public IReadOnlySet<string> Domains { get; } = Split(domains);

    /// <summary>
    /// 允许的设备类型。
    /// </summary>
    public IReadOnlySet<string> DeviceTypes { get; } = Split(deviceTypes);

    private static HashSet<string> Split(string values) => values
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);
}