using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Application.Ai;

/// <summary>
/// 上下文预算/压缩算法（纯函数，不触库）：
/// token 口径与调用方同源（<see cref="IAiTokenCounter"/>），字符预算兜底；
/// 触发判定与裁剪执行在同一个加载周期内完成，避免两次读库与两套口径。
/// </summary>
public sealed class AiContextBudgetPlanner(IAiTokenCounter? tokenCounter = null) : IAiContextBudgetPlanner
{
    /// <inheritdoc />
    public AiContextSplit Split(IReadOnlyList<AiChatHistoryRow> rows, int maxChars, int maxTokens,
        AiCompactionPolicy? policy)
    {
        var (charBudget, tokenBudget, triggered, minKeep) =
            ResolveEffectiveBudget(rows, maxChars, maxTokens, policy);

        var kept = new List<AiChatHistoryRow>();
        var usedChars = 0;
        var usedTokens = 0L;
        // rows[0..cutIndex) 为裁剪区；默认 0 表示全部保留
        var cutIndex = 0;
        for (var i = rows.Count - 1; i >= 0; i--)
        {
            var content = rows[i].Content ?? string.Empty;
            var tokens = CountTokens(content);
            // 保底轮次之内无条件保留；第一条始终保留，避免预算过小导致完全丢上下文
            var forceKeep = kept.Count < minKeep;
            if (!forceKeep && (usedChars + content.Length > charBudget || usedTokens + tokens > tokenBudget))
            {
                cutIndex = i + 1;
                break;
            }

            kept.Add(rows[i]);
            usedChars += content.Length;
            usedTokens += tokens;
            cutIndex = i;
        }

        kept.Reverse();

        // 证据链保护：携带附件的 user 消息不参与历史裁剪。
        // 保留区是连续后缀，因此把裁剪边界前移到最旧的附件消息处，宁可超预算也不丢证据。
        for (var i = 0; i < rows.Count && i < cutIndex; i++)
        {
            if (IsAttachmentTurn(rows[i]))
            {
                cutIndex = i;
                // rows 本身按时间正序，直接切片即可，不能再反转（kept 在上一条已反转为正序）
                kept = rows.Skip(cutIndex).ToList();
                break;
            }
        }

        var dropped = rows.Take(cutIndex).ToList();
        // 裁剪边界可能落在 assistant 上：保留区历史首条必须是 user，悬空的 assistant 归入裁剪区
        // （裁剪区按时间正序维护，追加到末尾以保持先后关系）
        while (kept.Count > 0 && !string.Equals(kept[0].Role, SysAiChatTurn.RoleUser, StringComparison.Ordinal))
        {
            dropped.Add(kept[0]);
            kept.RemoveAt(0);
        }

        var throughSeq = kept.Count > 0 ? kept[0].Seq - 1
            : dropped.Count > 0 ? dropped[^1].Seq
            : 0;
        var source = dropped.Count == 0
            ? null
            : triggered ? AiCompactionSources.Trigger : AiCompactionSources.Passive;
        return new AiContextSplit(
            kept.Select(ToHistoryMessage).ToList(),
            dropped.Select(ToHistoryMessage).ToList(),
            throughSeq,
            source);
    }

    /// <summary>
    /// 有效预算：未触发时用满额字符/token 预算；触发后收紧到目标水位。
    /// 返回 <c>minKeep</c>（保底消息条数，至少 1）。
    /// </summary>
    private (int CharBudget, int TokenBudget, bool Triggered, int MinKeep) ResolveEffectiveBudget(
        IReadOnlyList<AiChatHistoryRow> rows, int maxChars, int maxTokens, AiCompactionPolicy? policy)
    {
        var charBudget = Math.Max(1, maxChars);
        var tokenBudget = maxTokens > 0 ? Math.Max(1, maxTokens) : charBudget;
        var minKeep = 1;
        if (policy is null)
        {
            return (charBudget, tokenBudget, false, minKeep);
        }

        var normalized = policy.Normalize();
        minKeep = Math.Min(rows.Count, Math.Max(1, normalized.MinKeptTurns * 2));
        if (normalized.TriggerRatio <= 0 || rows.Count <= minKeep)
        {
            return (charBudget, tokenBudget, false, minKeep);
        }

        long historyTokens = 0;
        foreach (var row in rows)
        {
            historyTokens += CountTokens(row.Content);
        }

        if (historyTokens < normalized.TriggerRatio * tokenBudget)
        {
            return (charBudget, tokenBudget, false, minKeep);
        }

        return ((int)Math.Max(1, charBudget * normalized.TargetRatio),
            (int)Math.Max(1, tokenBudget * normalized.TargetRatio),
            true,
            minKeep);
    }

    private static bool IsAttachmentTurn(AiChatHistoryRow row)
        => string.Equals(row.Role, SysAiChatTurn.RoleUser, StringComparison.Ordinal)
           && !string.IsNullOrWhiteSpace(row.AttachmentsJson);

    private int CountTokens(string? text)
        => string.IsNullOrEmpty(text)
            ? 0
            : tokenCounter?.Count(text) ?? text.Length;

    private static AiChatHistoryMessage ToHistoryMessage(AiChatHistoryRow row)
        => new(row.Role, row.Content ?? string.Empty);
}
