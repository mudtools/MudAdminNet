using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 块坐标契约自检：对策略产出的块逐条校验不变量，违反即抛领域异常。
/// <para>
/// 恒开执行、不提供关闭开关：分块出口必须产出可回链的精确坐标，否则检索定位与引用区间都不可信。
/// 零长区间只允许无语义正文的占位块（Text 只能等于前缀），其余块必须覆盖非空正文区间。
/// </para>
/// </summary>
internal static class ChunkCoordinateContract
{
    public static void Verify(string fullText, IReadOnlyList<TextChunk> chunks)
    {
        for (var index = 0; index < chunks.Count; index++)
        {
            var chunk = chunks[index];
            if (chunk.StartPosition < 0 || chunk.EndPosition < chunk.StartPosition
                || chunk.EndPosition > fullText.Length)
            {
                throw new DomainException(
                    $"分块 #{index} 的坐标区间 [{chunk.StartPosition}, {chunk.EndPosition}) 非法");
            }

            // 占位块允许锚定零长区间（纯图形/印章/图片页上下文锚点），但除前缀外不能凭空携带正文。
            if (chunk.ContentKind == ChunkContentKind.Placeholder)
            {
                if (chunk.StartPosition == chunk.EndPosition
                    && !string.Equals(chunk.Text, chunk.PrefixText, StringComparison.Ordinal))
                {
                    throw new DomainException($"分块 #{index} 为零长占位块，正文必须等于前缀文本");
                }
            }
            else if (chunk.EndPosition <= chunk.StartPosition)
            {
                throw new DomainException(
                    $"分块 #{index} 的坐标区间为零长且内容类别为 {chunk.ContentKind}，仅占位块允许零长区间");
            }

            // 用 Span 逐段比较，避免大文档逐块切分子串分配；语义等价于 Text == PrefixText + fullText[Start..End]。
            var body = fullText.AsSpan(chunk.StartPosition, chunk.EndPosition - chunk.StartPosition);
            var text = chunk.Text.AsSpan();
            var prefixLength = chunk.PrefixText.Length;
            var matches = prefixLength == 0
                ? body.SequenceEqual(text)
                : text.Length == prefixLength + body.Length
                  && text[..prefixLength].SequenceEqual(chunk.PrefixText.AsSpan())
                  && text[prefixLength..].SequenceEqual(body);
            if (!matches)
            {
                throw new DomainException($"分块 #{index} 的正文与坐标区间不一致（坐标契约被破坏）");
            }

            if (index > 0 && chunk.StartPosition < chunks[index - 1].StartPosition)
            {
                throw new DomainException($"分块 #{index} 的起始偏移回退，块顺序与文档顺序不一致");
            }
        }

        // 父子包含关系：同一 ParentKey 下每个可见子块都必须落在隐藏父行区间内，保证喂父块正文一定覆盖命中子块原文。
        // 生成期由父子切块器保证父行恰好等于子块并集边界；DSL 变换（filter/merge）丢弃或合并子块后父行保留原覆盖范围
        // 仍然安全，因此契约只强制包含关系而非恰等，避免合法变换在索引期被误判为坐标破坏。
        var parents = chunks.Where(chunk => !chunk.IsVisible && chunk.ParentKey is not null)
            .GroupBy(chunk => chunk.ParentKey!)
            .ToDictionary(group => group.Key, group => group.First());
        var childBounds = chunks.Where(chunk => chunk.IsVisible && chunk.ParentKey is not null)
            .GroupBy(chunk => chunk.ParentKey!);
        foreach (var bounds in childBounds)
        {
            if (!parents.TryGetValue(bounds.Key, out var parent))
            {
                throw new DomainException($"可见子块的父块不存在或未标记隐藏：{bounds.Key}");
            }

            var expectedStart = bounds.Min(chunk => chunk.StartPosition);
            var expectedEnd = bounds.Max(chunk => chunk.EndPosition);
            if (parent.StartPosition > expectedStart || parent.EndPosition < expectedEnd)
            {
                throw new DomainException(
                    $"父块 {bounds.Key} 的坐标区间 [{parent.StartPosition}, {parent.EndPosition}) " +
                    $"未覆盖子块实际区间 [{expectedStart}, {expectedEnd})");
            }
        }
    }
}
