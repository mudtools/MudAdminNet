namespace MudAdmin.SharedKernel.Attributes;

/// <summary>
/// 敏感数据脱敏策略（对应源 SensitiveStrategy；脱敏规则与 hutool DesensitizedUtil 一致）。
/// 置于 SharedKernel：DTO（Application/Api.Contracts）声明 + Infrastructure 管线消费，均无环引用。
/// </summary>
public enum SensitiveStrategy
{
    /// <summary>身份证：保留前 3 位与后 4 位</summary>
    IdCard,

    /// <summary>手机号：保留前 3 位与后 4 位</summary>
    Phone,

    /// <summary>地址：隐藏末尾 8 位，如 北京市海淀区****</summary>
    Address,

    /// <summary>邮箱：前缀仅留首字母，保留 @域名</summary>
    Email,

    /// <summary>银行卡：保留前 4 位与末尾 1-4 位，中间按 4 位分组打码</summary>
    BankCard,

    /// <summary>中文名：只保留首字符</summary>
    ChineseName,

    /// <summary>固定电话：保留前 4 位与后 2 位</summary>
    FixedPhone,

    /// <summary>用户 ID：统一输出 0</summary>
    UserId,

    /// <summary>密码：全部字符替换为 *</summary>
    Password,

    /// <summary>IPv4：只保留第一段</summary>
    Ipv4,

    /// <summary>IPv6：只保留第一段</summary>
    Ipv6,

    /// <summary>中国大陆车牌：普通车牌与新能源车牌分别打码</summary>
    CarLicense,

    /// <summary>只显示第一个字符</summary>
    FirstMask,

    /// <summary>通用掩码：前 4 位可见、中间 4 个 *、后 4 位可见</summary>
    StringMask,

    /// <summary>高安全掩码（Token/私钥）：前后各 2 位可见，中间全部打码</summary>
    MaskHighSecurity,

    /// <summary>清空为空字符串</summary>
    Clear,

    /// <summary>清空为 null</summary>
    ClearToNull
}

/// <summary>
/// 字段级脱敏标记（序列化期由 SensitiveConverter 读取并脱敏，对应源 @Sensitive）。
/// 用法：<c>[Sensitive(SensitiveStrategy.Phone)] public string? PhoneNumberTag { get; set; }</c>
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SensitiveAttribute(SensitiveStrategy strategy) : Attribute
{
    /// <summary>脱敏策略</summary>
    public SensitiveStrategy Strategy { get; } = strategy;

    /// <summary>
    /// 免脱敏角色（对应源 roleKey，命中任一即可）。
    /// 与 <see cref="Perms"/> 同时声明时为「同时满足」关系（源 SensitiveService：hasRoleOr &amp;&amp; hasPermissionOr）。
    /// </summary>
    public string[]? RoleKey { get; set; }

    /// <summary>免脱敏权限（对应源 perms，命中任一即可）</summary>
    public string[]? Perms { get; set; }
}
