using Microsoft.Extensions.Logging;

using RuoYi.Api.Contracts.Translation;

namespace RuoYi.Infrastructure.Serialization.Translation;

/// <summary>
/// 翻译服务：把请求按类型键派发给已注册的 <see cref="ITranslationProvider"/>
/// （对应源 TranslationJsonFieldProcessor 构造时建立的 translationMap）。
/// 按请求注册（Scoped）：注入默认 Scoped <c>IFreeSql</c> 代理，回填查询自动加入当前工作单元事务，
/// 无需 keyed 原始实例绕过事务环境。
/// </summary>
public sealed partial class TranslationService : ITranslationService
{
    private static readonly IReadOnlyDictionary<string, string?> Empty = new Dictionary<string, string?>();

    private readonly Dictionary<string, ITranslationProvider> _providers;
    private readonly ILogger _logger;

    public TranslationService(IEnumerable<ITranslationProvider> providers, ILogger<TranslationService> logger)
    {
        _logger = logger;
        _providers = new Dictionary<string, ITranslationProvider>(StringComparer.Ordinal);
        foreach (var provider in providers)
        {
            if (!_providers.TryAdd(provider.TypeKey, provider))
            {
                LogDuplicateProvider(provider.TypeKey, provider.GetType().Name,
                    _providers[provider.TypeKey].GetType().Name);
            }
        }
    }

    /// <inheritdoc />
    public Task<string?> TranslateAsync(string typeKey, string? source, string? other = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(source))
        {
            return Task.FromResult<string?>(null);
        }

        return _providers.TryGetValue(typeKey, out var provider)
            ? provider.TranslateAsync(source, other, ct)
            : Task.FromResult<string?>(null);
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<string, string?>> TranslateBatchAsync(string typeKey,
        IReadOnlyCollection<string> sources, string? other = null, CancellationToken ct = default)
    {
        if (sources.Count == 0 || !_providers.TryGetValue(typeKey, out var provider))
        {
            return Task.FromResult(Empty);
        }

        return provider.TranslateBatchAsync(sources, other, ct);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "翻译类型 {TypeKey} 重复注册，忽略 {Ignored}，保留 {Kept}")]
    private partial void LogDuplicateProvider(string typeKey, string ignored, string kept);
}
