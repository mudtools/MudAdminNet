using System.Globalization;
using System.Resources;

namespace MudAdmin.SharedKernel.Utils;

/// <summary>
/// 国际化消息（对应源 MessageUtils / Spring MessageSource）。
/// 当前以资源包兜底 + 环境变量覆盖；I18n 中间件（UseRequestLocalization）在 §3.4 管道第 8 位。
/// </summary>
public static class MessageUtils
{
    private static readonly ResourceManager? _manager;
    private static readonly string _baseName = "i18n.messages";

    static MessageUtils()
    {
        try
        {
            _manager = new ResourceManager(_baseName, typeof(MessageUtils).Assembly);
        }
        catch
        {
            // 无资源包时降级返回原始 key
        }
    }

    /// <summary>按 key 取消息（无则返回 key 本身，与源端默认行为一致）</summary>
    public static string Message(string code)
    {
        try
        {
            var val = _manager?.GetString(code, CultureInfo.CurrentCulture);
            return string.IsNullOrEmpty(val) ? code : val;
        }
        catch
        {
            return code;
        }
    }
}