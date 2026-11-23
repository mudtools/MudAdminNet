using System.Text;

using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Api.Serialization;

/// <summary>
/// 字段脱敏实现（对应源 SensitiveStrategy.desensitizer()）：逐策略复刻 hutool DesensitizedUtil 的规则。
/// 源策略表：身份证 idCardNum(s,3,4)、手机号 mobilePhone、地址 address(s,8)、邮箱 email、银行卡 bankCard、
/// 中文名/首字符 firstMask、固定电话 4+2、用户ID 0、密码全掩码、IPv4/IPv6 首段、车牌、通用掩码、清空。
/// </summary>
public static class SensitiveMasker
{
    /// <summary>按策略脱敏；空白值的处理与源端逐方法保持一致</summary>
    public static string? Mask(string? value, SensitiveStrategy strategy) => strategy switch
    {
        SensitiveStrategy.IdCard => IdCard(value),
        SensitiveStrategy.Phone => IsBlank(value) ? string.Empty : Hide(value!, 3, value!.Length - 4),
        SensitiveStrategy.Address => IsBlank(value) ? string.Empty : Hide(value!, value!.Length - 8, value!.Length),
        SensitiveStrategy.Email => Email(value),
        SensitiveStrategy.BankCard => BankCard(value),
        SensitiveStrategy.ChineseName => FirstMask(value),
        SensitiveStrategy.FixedPhone => IsBlank(value) ? string.Empty : Hide(value!, 4, value!.Length - 2),
        SensitiveStrategy.UserId => "0",
        SensitiveStrategy.Password => IsBlank(value) ? string.Empty : new string(SensitiveDefaults.MaskChar, value!.Length),
        SensitiveStrategy.Ipv4 => SubBefore(value, '.') + ".*.*.*",
        SensitiveStrategy.Ipv6 => SubBefore(value, ':') + ":*:*:*:*:*:*:*",
        SensitiveStrategy.CarLicense => CarLicense(value),
        SensitiveStrategy.FirstMask => FirstMask(value),
        SensitiveStrategy.StringMask => StringMask(value, 4, 4, 4),
        SensitiveStrategy.MaskHighSecurity => MaskHighSecurity(value, 2, 2),
        SensitiveStrategy.Clear => string.Empty,
        SensitiveStrategy.ClearToNull => null,
        _ => value
    };

    /// <summary>身份证：保留前 3 位与后 4 位；长度不足 front+end 时按源端返回空串</summary>
    private static string IdCard(string? value)
    {
        const int front = 3;
        const int end = 4;
        if (IsBlank(value))
        {
            return string.Empty;
        }
        return value!.Length < front + end ? string.Empty : Hide(value, front, value.Length - end);
    }

    /// <summary>邮箱：前缀仅保留首字母，@ 及域名原样；@ 位置 ≤1 时原样返回</summary>
    private static string Email(string? value)
    {
        if (IsBlank(value))
        {
            return string.Empty;
        }
        var index = value!.IndexOf('@');
        return index <= 1 ? value : Hide(value, 1, index);
    }

    /// <summary>银行卡：保留前 4 位与末尾 1~4 位，中间按 4 位一组打码（先剔除空白）</summary>
    private static string BankCard(string? value)
    {
        if (IsBlank(value))
        {
            return value ?? string.Empty;
        }
        var card = new string(value!.Where(c => !char.IsWhiteSpace(c)).ToArray());
        if (card.Length < 9)
        {
            return card;
        }
        var endLength = card.Length % 4 == 0 ? 4 : card.Length % 4;
        var midLength = card.Length - 4 - endLength;

        var buffer = new StringBuilder();
        buffer.Append(card, 0, 4);
        for (var i = 0; i < midLength; i++)
        {
            if (i % 4 == 0)
            {
                buffer.Append(' ');
            }
            buffer.Append(SensitiveDefaults.MaskChar);
        }
        buffer.Append(' ').Append(card, card.Length - endLength, endLength);
        return buffer.ToString();
    }

    /// <summary>车牌：7 位普通牌打码 3-6 位，8 位新能源牌打码 3-7 位，其余原样</summary>
    private static string CarLicense(string? value)
    {
        if (IsBlank(value))
        {
            return string.Empty;
        }
        return value!.Length switch
        {
            7 => Hide(value, 3, 6),
            8 => Hide(value, 3, 7),
            _ => value
        };
    }

    private static string FirstMask(string? value)
        => IsBlank(value) ? string.Empty : Hide(value!, 1, value!.Length);

    /// <summary>通用掩码（对应源 DesensitizedUtils.mask）：前/后可见位 + 固定长度掩码</summary>
    private static string StringMask(string? value, int prefixVisible, int suffixVisible, int maskLength)
    {
        if (IsBlank(value))
        {
            return value ?? string.Empty;
        }
        var length = value!.Length;
        var prefixMaskLimit = prefixVisible + maskLength;
        var fullLimit = prefixMaskLimit + suffixVisible;
        var mask = new string(SensitiveDefaults.MaskChar, maskLength);

        if (length <= maskLength)
        {
            return new string(SensitiveDefaults.MaskChar, length);
        }
        if (length <= prefixMaskLimit)
        {
            return value[..(length - maskLength)] + mask;
        }
        var prefix = value[..prefixVisible];
        if (length <= fullLimit)
        {
            var suffixLength = length - prefixMaskLimit;
            return prefix + mask + value[(length - suffixLength)..];
        }
        return prefix + mask + value[(length - suffixVisible)..];
    }

    /// <summary>高安全掩码（对应源 DesensitizedUtils.maskHighSecurity）：前后各保留指定位，中间全部打码</summary>
    private static string MaskHighSecurity(string? value, int prefixVisible, int suffixVisible)
    {
        if (IsBlank(value))
        {
            return value ?? string.Empty;
        }
        var length = value!.Length;
        if (length <= prefixVisible)
        {
            return new string(SensitiveDefaults.MaskChar, length);
        }
        if (length <= prefixVisible + suffixVisible)
        {
            return value[..(length - prefixVisible)] + new string(SensitiveDefaults.MaskChar, prefixVisible);
        }
        return value[..prefixVisible]
               + new string(SensitiveDefaults.MaskChar, length - prefixVisible - suffixVisible)
               + value[(length - suffixVisible)..];
    }

    /// <summary>取分隔符前的片段（对应源 StrUtil.subBefore，未命中时返回原串）</summary>
    private static string SubBefore(string? value, char separator)
    {
        if (value is null)
        {
            return string.Empty;
        }
        var index = value.IndexOf(separator);
        return index < 0 ? value : value[..index];
    }

    /// <summary>区间字符替换为掩码字符（对应源 StrUtil.hide：越界夹取，start &gt; end 时不替换）</summary>
    private static string Hide(string value, int startInclude, int endExclude)
    {
        var chars = value.ToCharArray();
        if (startInclude < 0)
        {
            startInclude = 0;
        }
        if (endExclude > chars.Length)
        {
            endExclude = chars.Length;
        }
        if (startInclude > chars.Length)
        {
            startInclude = chars.Length;
        }
        for (var i = startInclude; i < endExclude; i++)
        {
            chars[i] = SensitiveDefaults.MaskChar;
        }
        return new string(chars);
    }

    private static bool IsBlank(string? value) => string.IsNullOrWhiteSpace(value);
}
