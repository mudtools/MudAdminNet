using System.Collections.Concurrent;

using Microsoft.Extensions.Logging;

using RuoYi.Api.Contracts.Translation;

namespace RuoYi.Infrastructure.Serialization.Translation;

/// <summary>
/// 翻译服务：把请求按类型键派发给已注册的 <see cref="ITranslationProvider"/>
/// （对应源 TranslationJsonFieldProcessor 构造时建立的 translationMap）。
/// 按请求注册（Scoped）：注入默认 Scoped <c>IFreeSql</c> 代理，回填查询自动加入当前工作单元事务，
/// 无需 keyed 原始实例绕过事务环境。
/// 未注册类型键只告警一次（进程内去重），便于发现“模块运行时才注册失败”的配置问题。
/// </summary>
public sealed partial class TranslationService : ITranslationService
{
    private static readonly IReadOnlyDictionary<string, string?> Empty = new Dictionary<string, string?>();

    /// <summary>已告警过的未知类型键（静态：跨请求只提示一次）</summary>
    private static readonly ConcurrentDictionary<string, byte> WarnedUnknownTypes = new(StringComparer.Ordinal);

    /// <summary>已告警过的重复注册类型键（静态：构造按请求执行，不能每请求刷日志）</summary>
    private static readonly ConcurrentDictionary<string, byte> WarnedDuplicateTypes = new(StringComparer.Ordinal);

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
                // Scoped 服务每请求构造：重复注册只在进程内首次告警，避免日志刷屏
                if (WarnedDuplicateTypes.TryAdd(provider.TypeKey, 0))
                {
                    LogDuplicateProvider(provider.TypeKey, provider.GetType().Name,
                        _providers[provider.TypeKey].GetType().Name);
                }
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

        if (!_providers.TryGetValue(typeKey, out var provider))
        {
            WarnUnknownType(typeKey);
            return Task.FromResult<string?>(null);
        }

        return provider.TranslateAsync(source, other, ct);
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<string, string?>> TranslateBatchAsync(string typeKey,
        IReadOnlyCollection<string> sources, string? other = null, CancellationToken ct = default)
    {
        if (sources.Count == 0)
        {
            return Task.FromResult(Empty);
        }

        if (!_providers.TryGetValue(typeKey, out var provider))
        {
            WarnUnknownType(typeKey);
            return Task.FromResult(Empty);
        }

        return provider.TranslateBatchAsync(sources, other, ct);
    }

    /// <summary>未知类型键只提示一次（避免每请求刷日志）</summary>
    private void WarnUnknownType(string typeKey)
    {
        if (WarnedUnknownTypes.TryAdd(typeKey, 0))
        {
            LogUnknownTypeKey(typeKey);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "翻译类型 {TypeKey} 未注册实现，字段将保持为空；请检查 [Translation] 标注与模块装配")]
    private partial void LogUnknownTypeKey(string typeKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "翻译类型 {TypeKey} 重复注册，忽略 {Ignored}，保留 {Kept}")]
    private partial void LogDuplicateProvider(string typeKey, string ignored, string kept);
}
