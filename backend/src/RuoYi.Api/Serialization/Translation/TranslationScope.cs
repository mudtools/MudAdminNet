using RuoYi.Api.Contracts.Translation;

namespace RuoYi.Api.Serialization.Translation;

/// <summary>
/// 翻译执行作用域（AsyncLocal）。
/// 序列化器（JsonTypeInfo.OnSerializing 钩子）无法直接注入 DI，由表示层中间件在请求开始时
/// 注入 request services 中的 ITranslationService，请求结束清理；后台作业/无上下文时翻译退化为返回原始值。
/// </summary>
public static class TranslationScope
{
    private static readonly AsyncLocal<ITranslationService?> _current = new();

    /// <summary>当前请求的翻译服务（未设置返回 null → 不翻译）</summary>
    public static ITranslationService? Current
    {
        get => _current.Value;
        set => _current.Value = value;
    }
}
