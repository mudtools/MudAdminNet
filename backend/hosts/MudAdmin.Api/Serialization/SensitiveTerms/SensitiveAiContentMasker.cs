using System.Text;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.Api.Serialization.SensitiveTerms;

/// <summary>
/// AI 内容敏感词掩码（docs/ai-assistant-remediation-plan.md E-6）：
/// 对话正文按业务敏感词规则替换为别名，豁免口径与 <see cref="Middleware.SensitiveTermMiddleware"/> 一致
/// （未登录不豁免；超管豁免；声明角色/权限时须各自命中；均未声明则全员脱敏）。
/// <para>
/// SSE 端点被中间件整体放行（流式响应无法整体缓冲改写），因此 AI 对话的流式回复
/// 由 <see cref="MudAdmin.Ai.MafAiChatClient"/> 在客户端内经本实现增量掩码：
/// 滑窗保留最长词长 - 1 字符，保证跨帧截断的词不漏掩码、不重掩码。
/// </para>
/// </summary>
public sealed class SensitiveTermAiContentMasker(
    ISensitiveTermRuleSetProvider ruleSetProvider,
    TimeProvider timeProvider) : IAiContentMasker
{
    public async Task<string> MaskAsync(string content, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(content))
        {
            return content;
        }

        var matcher = await ResolveMatcherAsync(ct);
        return matcher.IsEmpty ? content : matcher.Replace(content);
    }

    public async Task<IAiStreamingMask> StartAsync(CancellationToken ct = default)
    {
        var matcher = await ResolveMatcherAsync(ct);
        return matcher.IsEmpty ? NoOpStreamingMask.Instance : new SlidingWindowMask(matcher);
    }

    /// <summary>输出匹配器：生效规则（术语 → 别名），按当前用户豁免过滤</summary>
    private async Task<TermAliasMatcher> ResolveMatcherAsync(CancellationToken ct)
    {
        var ruleSet = await ruleSetProvider.GetAsync(ct);
        if (ruleSet.IsEmpty)
        {
            return TermAliasMatcher.Empty;
        }

        if (!ruleSet.HasConditionalRules)
        {
            return ruleSet.DefaultOutputMatcher;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var user = CurrentUserAmbient.Current;
        var active = ruleSet.AllRules
            .Where(rule => !rule.IsExemptFor(user) && rule.IsEffectiveAt(now))
            .ToList();
        return active.Count == 0
            ? TermAliasMatcher.Empty
            : TermAliasMatcher.Create(active.Select(rule => (rule.Term, rule.Alias)));
    }

    /// <summary>直通掩码会话（规则为空时）</summary>
    private sealed class NoOpStreamingMask : IAiStreamingMask
    {
        public static readonly NoOpStreamingMask Instance = new();

        public string Push(string delta) => delta;

        public string Flush() => string.Empty;
    }

    /// <summary>
    /// 滑窗流式掩码：只"定稿"已不可能再成为更长词前缀的区域。
    /// 定稿上限 = 缓冲长度 -（最长词长 - 1）；跨越该上限的命中一律保留到下一帧，
    /// 因此跨帧截断的词不会漏掩码，已下发的区域也绝不会被重掩码。
    /// </summary>
    private sealed class SlidingWindowMask(TermAliasMatcher matcher) : IAiStreamingMask
    {
        /// <summary>尾窗大小：任何可能仍未完结的词最长这么长</summary>
        private readonly int _holdBack = Math.Max(0, matcher.MaxPatternLength - 1);

        private readonly StringBuilder _buffer = new();

        public string Push(string delta)
        {
            if (delta.Length == 0)
            {
                return string.Empty;
            }

            _buffer.Append(delta);
            var limit = _buffer.Length - _holdBack;
            if (limit <= 0)
            {
                return string.Empty;
            }

            return Finalize(limit);
        }

        public string Flush()
        {
            if (_buffer.Length == 0)
            {
                return string.Empty;
            }

            var result = Finalize(_buffer.Length);
            return result;
        }

        /// <summary>定稿缓冲前 <paramref name="limit"/> 个字符：命中替换，其余原样下发</summary>
        private string Finalize(int limit)
        {
            // 全量扫描缓冲（起点在 limit 之前的词必然已完整可匹配）：
            // 只有起点落在安全线（limit - 最长词长 + 1）以内的命中才可定稿——
            // 更靠后的命中可能是更长词的前缀（其尾部仍在尾窗里），必须从起点起整体保留
            var safeLimit = limit - matcher.MaxPatternLength + 1;
            var cut = limit;
            var output = new StringBuilder();
            var pos = 0;
            foreach (var (start, length, to) in matcher.FindMatches(_buffer.ToString()))
            {
                if (start > safeLimit)
                {
                    cut = Math.Min(cut, start);
                    break;
                }

                output.Append(_buffer, pos, start - pos).Append(to);
                pos = start + length;
                // 完整命中可以延伸到尾窗内（起点恰在安全线时）：定稿线推进到命中末尾
                cut = Math.Max(cut, pos);
            }

            output.Append(_buffer, pos, cut - pos);
            _buffer.Remove(0, cut);
            return output.ToString();
        }
    }
}
