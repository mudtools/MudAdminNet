using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

using RuoYi.Api.Contracts.Context;
using RuoYi.SharedKernel.Security;
using RuoYi.SharedKernel.Serialization.Attributes;

namespace RuoYi.Api.Serialization.Json;

/// <summary>
/// 字段脱敏转换器（对应源 Jackson JsonValueEnhancer 的 @Sensitive 处理）。
/// JsonTypeInfo Modifier 遍历属性，将带 [Sensitive] 的 string 属性替换为掩码转换器（写入时脱敏）。
/// </summary>
public static class SensitiveModifier
{
    public static void Apply(JsonTypeInfo typeInfo)
    {
        foreach (var property in typeInfo.Properties)
        {
            var attr = property.AttributeProvider?
                .GetCustomAttributes(typeof(SensitiveAttribute), false)
                .OfType<SensitiveAttribute>()
                .FirstOrDefault();
            if (attr is null || property.PropertyType != typeof(string))
            {
                continue;
            }
            property.CustomConverter = new SensitiveConverter(attr);
        }
    }
}

/// <summary>
/// 字符串脱敏转换器（写入时脱敏，读取原样）。
/// 支持 <see cref="SensitiveAttribute.Perms"/>：当前用户持有该权限（或超管）时输出原值（对应源 @Sensitive(perms)）。
/// 转换器属进程级回调，只能读取契约层环境值 CurrentUserAmbient（受控例外）。
/// </summary>
public sealed class SensitiveConverter(SensitiveAttribute attribute) : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => reader.GetString();

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
        => writer.WriteStringValue(ShouldMask() ? SensitiveMasker.Mask(value, attribute.Type, attribute.Pattern, attribute.Replacement) : value);

    private bool ShouldMask()
    {
        if (attribute.Perms is null && attribute.RoleKey is null)
        {
            return true;
        }

        var user = CurrentUserAmbient.Current;
        if (user is null)
        {
            return true;
        }
        if (user.IsSuperAdmin)
        {
            return false;
        }

        // 源 SensitiveService：roleKey 或 perms 命中任一即免脱敏
        var byRole = attribute.RoleKey is not null
                     && PermissionChecker.HasAnyRole(user.RolePermission, [attribute.RoleKey]);
        var byPerm = attribute.Perms is not null
                     && PermissionChecker.HasAnyPermission(user.MenuPermission, [attribute.Perms]);
        return !byRole && !byPerm;
    }
}
