using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Security;

namespace MudAdmin.Api.Serialization.Json;

/// <summary>
/// 字段脱敏转换器（对应源 Jackson JsonValueEnhancer 的 @Sensitive 处理）。
/// JsonTypeInfo Modifier 遍历属性，将带 [Sensitive] 的 string 属性替换为掩码转换器（写入时脱敏）。
/// 边界：仅处理 <see cref="string"/> 属性；标在数值/复杂类型上的 [Sensitive] 会被忽略，
/// 这类字段必须在契约层改为字符串类型或自行脱敏。
/// </summary>
public static class SensitiveModifier
{
    public static void Apply(JsonTypeInfo typeInfo)
    {
        foreach (var property in typeInfo.Properties)
        {
            var attribute = property.AttributeProvider?
                .GetCustomAttributes(typeof(SensitiveAttribute), false)
                .OfType<SensitiveAttribute>()
                .FirstOrDefault();
            if (attribute is null || property.PropertyType != typeof(string))
            {
                continue;
            }
            property.CustomConverter = new SensitiveConverter(attribute);
        }
    }
}

/// <summary>
/// 字符串脱敏转换器（写入时脱敏，读取原样）。
/// 免脱敏判定复刻源 SysSensitiveServiceImpl.isSensitive：
/// 未登录一律脱敏；roleKey/perms 单一维度命中即免脱敏，两者同时声明须同时满足；超级管理员始终免脱敏。
/// 转换器属进程级回调，只能读取契约层环境值 CurrentUserAmbient（受控例外）。
/// </summary>
public sealed class SensitiveConverter(SensitiveAttribute attribute) : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => reader.GetString();

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
    {
        var masked = ShouldMask() ? SensitiveMasker.Mask(value, attribute.Strategy) : value;
        if (masked is null)
        {
            // 源 CLEAR_TO_NULL 策略输出 null
            writer.WriteNullValue();
            return;
        }
        writer.WriteStringValue(masked);
    }

    private bool ShouldMask()
    {
        var user = CurrentUserAmbient.Current;
        if (user is null)
        {
            return true;
        }
        // 超管豁免统一走 LoginUser.IsSuperAdmin（userId/roleKey/通配三条件唯一来源）
        if (user.IsSuperAdmin)
        {
            return false;
        }

        var roles = attribute.RoleKey;
        var perms = attribute.Perms;
        var roleExist = roles is { Length: > 0 };
        var permExist = perms is { Length: > 0 };
        if (roleExist || permExist)
        {
            var roleAllowed = !roleExist || PermissionChecker.HasAnyRole(user.RolePermission, roles!);
            var permAllowed = !permExist || PermissionChecker.HasAnyPermission(user.MenuPermission, perms!);
            if (roleAllowed && permAllowed)
            {
                return false;
            }
        }

        return true;
    }
}
