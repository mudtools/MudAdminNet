namespace RuoYi.SharedKernel.Serialization.Attributes;

/// <summary>
/// 敏感数据类型（对应源 org.dromara.common.sensitive 枚举 SensitiveStrategy）。
/// 置于 SharedKernel：DTO（Application/Api.Contracts）声明 + Infrastructure 管线消费，均无环引用。
/// </summary>
public enum SensitiveType
{
    /// <summary>手机号 138****1234</summary>
    Mobile,

    /// <summary>身份证 110************011</summary>
    IdCard,

    /// <summary>银行卡 6212**********1234</summary>
    BankCard,

    /// <summary>邮箱 a***@qq.com</summary>
    Email,

    /// <summary>地址</summary>
    Address,

    /// <summary>自定义（实现 ISensitiveMaskHandler 或正则）</summary>
    Custom
}

/// <summary>
/// 字段级脱敏标记（序列化期由 SensitiveConverter 读取并脱敏，对应源 @Sensitive）。
/// 用法：<c>[Sensitive(SensitiveType.Mobile)] public string? PhoneNumberTag { get; set; }</c>
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SensitiveAttribute(SensitiveType type) : Attribute
{
    public SensitiveType Type { get; } = type;

    /// <summary>Custom 类型时的正则（替换为 <see cref="Replacement"/>）</summary>
    public string? Pattern { get; set; }

    /// <summary>Custom 类型时的替换串</summary>
    public string? Replacement { get; set; } = "****";

    /// <summary>
    /// 免脱敏权限（对应源 @Sensitive(perms = "system:user:edit")）：
    /// 当前登录用户持有该权限（或超管）时输出原值，否则脱敏。
    /// </summary>
    public string? Perms { get; set; }

    /// <summary>
    /// 免脱敏角色（对应源 @Sensitive(roleKey = "common")）：持有该角色即免脱敏；
    /// 与 <see cref="Perms"/> 同时声明时为「或」关系（源 SensitiveService 语义）。
    /// </summary>
    public string? RoleKey { get; set; }
}