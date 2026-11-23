using System.Text.RegularExpressions;

namespace RuoYi.SharedKernel.Utils;

/// <summary>
/// 通用格式校验（源 RegexConstants / RegexValidator）：正则只在此处定义，避免各层重复声明。
/// </summary>
public static partial class ValidationPatterns
{
    /// <summary>中国大陆手机号（源 RegexConstants.MOBILE）</summary>
    [GeneratedRegex(@"^1[3-9]\d{9}$")]
    public static partial Regex Mobile();
}
