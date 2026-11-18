using System.Text.RegularExpressions;

using RuoYi.SharedKernel.Serialization.Attributes;

namespace RuoYi.Api.Serialization;

/// <summary>
/// 字段脱敏实现（对应源 SensitiveHandler 五类 + 自定义正则）。
/// 掩码规则与源端一致：手机号保留 3+4、身份证保留 3+3、银行卡保留 4+4、邮箱保留首字符/域名、地址保留 3+3。
/// </summary>
public static class SensitiveMasker
{
    public static string? Mask(string? value, SensitiveType type, string? pattern = null, string? replacement = null)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        switch (type)
        {
            case SensitiveType.Mobile:
                return Regex.Replace(value, @"(\d{3})\d{4}(\d{4})", "$1****$2");
            case SensitiveType.IdCard:
                return Regex.Replace(value, @"(\d{3})\d{11}(\w{3})", "$1***********$2");
            case SensitiveType.BankCard:
                return Regex.Replace(value, @"(\d{4})\d+(\d{4})", "$1********$2");
            case SensitiveType.Email:
                {
                    var at = value.IndexOf('@');
                    if (at > 0)
                    {
                        return value[..1] + "***" + value[at..];
                    }
                    return value;
                }
            case SensitiveType.Address:
                return value.Length <= 6
                    ? value[..1] + "****" + value[^1..]
                    : value[..3] + "****" + value[^3..];
            case SensitiveType.Custom:
                return pattern is null ? value : Regex.Replace(value, pattern, replacement ?? "****");
            default:
                return value;
        }
    }
}
