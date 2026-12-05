using System.Globalization;
using System.Resources;

namespace MudAdmin.SharedKernel.Utils;

/// <summary>
/// 国际化消息（对应源 MessageUtils / Spring MessageSource）。
/// 资源清单名与项目根命名空间对齐：<c>MudAdmin.SharedKernel.I18n.Messages</c>，
/// 由 <c>I18n/Messages.resx</c>（中文默认）与 <c>I18n/Messages.en-US.resx</c> 提供。
/// 当前语言由 <c>UseRequestLocalization</c> 写入 <see cref="CultureInfo.CurrentUICulture"/>。
/// </summary>
public static class MessageUtils
{
    private static readonly ResourceManager _manager =
        new("MudAdmin.SharedKernel.I18n.Messages", typeof(MessageUtils).Assembly);

    /// <summary>按 key 取消息；未命中返回 key 本身（与源端默认行为一致）。</summary>
    public static string Message(string code) => Message(code, code, []);

    /// <summary>按 key 取消息并格式化占位符；未命中返回 key 本身。</summary>
    public static string Message(string code, params object[] args) => Message(code, code, args);

    /// <summary>按 key 取消息并格式化占位符；未命中返回 <paramref name="fallback"/>。</summary>
    public static string Message(string code, string fallback, params object[] args)
    {
        string? value;
        try
        {
            value = _manager.GetString(code, CultureInfo.CurrentUICulture);
        }
        catch (MissingManifestResourceException)
        {
            value = null;
        }

        if (string.IsNullOrEmpty(value))
        {
            return fallback;
        }

        return args.Length == 0 ? value : string.Format(CultureInfo.CurrentCulture, value, args);
    }
}
