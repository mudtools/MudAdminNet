namespace MudAdmin.Modules.AiKnowledge.Application.OcrProofread;

/// <summary>
/// 重跑保留人工校对的页内三方合并：旧基线行 + 人工已发行程 + 新机器行 -&gt; 新的页载荷。
/// <para>
/// 纯函数，零 IO、零时间读取。以加权 LCS 对齐新旧机器行，再把人工编辑块按锚点重放到新机器序列上；
/// 人工行 <c>originLineIds</c> 重指向新基线 ID，保证下一次重跑仍能稳定锚定。
/// </para>
/// </summary>
public static class ProofreadMergeService
{
    /// <summary>合并单页：返回可直接作为草稿/已发布载荷的有序项与孤儿编辑统计。</summary>
    public static ProofreadMergeResult Merge(
        IReadOnlyList<AiKnowledgeOcrBaselineLine> baseLines,
        IReadOnlyList<AiKnowledgeOcrProofreadItem> publishedItems,
        IReadOnlyList<AiKnowledgeOcrBaselineLine> theirsLines)
    {
        var pairs = Align(baseLines, theirsLines);
        var baseToTheirs = new Dictionary<int, List<int>>();
        var pairStable = new Dictionary<int, bool>();
        var theirsMatchedBase = new int?[theirsLines.Count];
        foreach (var (baseIndex, theirsIndex, stable) in pairs)
        {
            if (!baseToTheirs.TryGetValue(baseIndex, out var list))
            {
                baseToTheirs[baseIndex] = list = [];
            }
            list.Add(theirsIndex);
            pairStable[baseIndex] = stable;
            theirsMatchedBase[theirsIndex] = baseIndex;
        }

        var baseIndexById = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < baseLines.Count; index++)
        {
            baseIndexById.TryAdd(baseLines[index].LineId, index);
        }

        var referencedBase = new HashSet<int>();
        foreach (var item in publishedItems)
        {
            if (!string.Equals(item.ItemType, AiKnowledgeOcrProofreadShape.LineItemType, StringComparison.Ordinal))
            {
                continue;
            }
            foreach (var id in item.OriginLineIds)
            {
                if (baseIndexById.TryGetValue(id, out var index))
                {
                    referencedBase.Add(index);
                }
            }
        }

        var removedTheirs = new HashSet<int>();
        foreach (var (baseIndex, theirsIndices) in baseToTheirs)
        {
            // 仅「稳定匹配」的未引用行可判为人工剔除；机器改写成全新内容的行放行。
            if (referencedBase.Contains(baseIndex) || !pairStable.GetValueOrDefault(baseIndex))
            {
                continue;
            }
            foreach (var theirsIndex in theirsIndices)
            {
                removedTheirs.Add(theirsIndex);
            }
        }

        var (blocks, orphanCount) = BuildBlocks(publishedItems, baseLines, baseIndexById, baseToTheirs);
        return Replay(baseLines, theirsLines, blocks, orphanCount, baseToTheirs, removedTheirs,
            theirsMatchedBase);
    }

    private static (List<EditBlock> Blocks, int OrphanCount) BuildBlocks(
        IReadOnlyList<AiKnowledgeOcrProofreadItem> publishedItems,
        IReadOnlyList<AiKnowledgeOcrBaselineLine> baseLines,
        Dictionary<string, int> baseIndexById,
        Dictionary<int, List<int>> baseToTheirs)
    {
        var orphanCount = 0;
        var blocks = new List<EditBlock>(publishedItems.Count);
        var rawAnchor = new int?[publishedItems.Count];
        var isPassthrough = new bool[publishedItems.Count];
        var lastPassthroughIndex = -1;
        for (var index = 0; index < publishedItems.Count; index++)
        {
            var item = publishedItems[index];
            if (string.Equals(item.ItemType, AiKnowledgeOcrProofreadShape.LockedSectionItemType,
                    StringComparison.Ordinal))
            {
                var groupKey = AiKnowledgeOcrBaselineBuilder.TryParseGroupKey(item.OriginGroupKey);
                rawAnchor[index] = FindGroupFirstBaseIndex(baseLines, groupKey);
                continue;
            }

            var indices = ResolveBaseIndices(item, baseIndexById);
            rawAnchor[index] = indices.Count > 0 ? indices.Min() : null;
            if (IsUntouchedRunMember(item, indices, lastPassthroughIndex))
            {
                isPassthrough[index] = true;
                lastPassthroughIndex = indices[0];
            }
        }

        for (var index = 0; index < publishedItems.Count; index++)
        {
            var item = publishedItems[index];
            var isLocked = string.Equals(item.ItemType, AiKnowledgeOcrProofreadShape.LockedSectionItemType,
                StringComparison.Ordinal);
            var isLine = string.Equals(item.ItemType, AiKnowledgeOcrProofreadShape.LineItemType,
                StringComparison.Ordinal);
            if ((!isLocked && !isLine) || isPassthrough[index])
            {
                continue;
            }

            var indices = isLine ? ResolveBaseIndices(item, baseIndexById) : [];
            var anchor = rawAnchor[index];
            var after = false;
            if (anchor is null)
            {
                anchor = ResolveInsertionAnchor(rawAnchor, index, baseLines.Count);
                after = HasPreviousAnchor(rawAnchor, index);
            }

            var theirsIndices = new List<int>();
            foreach (var baseIndex in indices)
            {
                if (baseToTheirs.TryGetValue(baseIndex, out var mapped))
                {
                    theirsIndices.AddRange(mapped);
                }
            }
            theirsIndices.Sort();

            var isOrphan = isLine && indices.Count > 0 && theirsIndices.Count == 0;
            if (isOrphan)
            {
                orphanCount++;
            }

            blocks.Add(new EditBlock(item, anchor ?? baseLines.Count, after, index, theirsIndices.ToArray(),
                isOrphan));
        }
        return (blocks, orphanCount);
    }

    /// <summary>
    /// 未改机器流成员：单行、未修改且基线索引严格递增，交给新机器行自然重放（自动吸收机器改进）。
    /// </summary>
    private static bool IsUntouchedRunMember(AiKnowledgeOcrProofreadItem item, List<int> indices,
        int lastPassthroughIndex)
        => !item.Modified && indices.Count == 1 && indices[0] > lastPassthroughIndex;

    private static int ResolveInsertionAnchor(int?[] rawAnchor, int index, int baseLineCount)
    {
        for (var previous = index - 1; previous >= 0; previous--)
        {
            if (rawAnchor[previous] is int value)
            {
                return value;
            }
        }
        for (var next = index + 1; next < rawAnchor.Length; next++)
        {
            if (rawAnchor[next] is int value)
            {
                return value;
            }
        }
        return baseLineCount;
    }

    private static bool HasPreviousAnchor(int?[] rawAnchor, int index)
    {
        for (var previous = index - 1; previous >= 0; previous--)
        {
            if (rawAnchor[previous] is not null)
            {
                return true;
            }
        }
        return false;
    }

    private static List<int> ResolveBaseIndices(AiKnowledgeOcrProofreadItem item,
        Dictionary<string, int> baseIndexById)
    {
        var indices = new List<int>();
        foreach (var id in item.OriginLineIds)
        {
            if (baseIndexById.TryGetValue(id, out var index) && !indices.Contains(index))
            {
                indices.Add(index);
            }
        }
        indices.Sort();
        return indices;
    }

    private static int? FindGroupFirstBaseIndex(IReadOnlyList<AiKnowledgeOcrBaselineLine> baseLines, int? groupKey)
    {
        if (groupKey is null)
        {
            return null;
        }
        for (var index = 0; index < baseLines.Count; index++)
        {
            if (AiKnowledgeOcrBaselineBuilder.TryParseGroupKey(baseLines[index].LineId) == groupKey)
            {
                return index;
            }
        }
        return null;
    }

    private static ProofreadMergeResult Replay(
        IReadOnlyList<AiKnowledgeOcrBaselineLine> baseLines,
        IReadOnlyList<AiKnowledgeOcrBaselineLine> theirsLines,
        List<EditBlock> blocks,
        int orphanCount,
        Dictionary<int, List<int>> baseToTheirs,
        HashSet<int> removedTheirs,
        int?[] theirsMatchedBase)
    {
        var trigger = new Dictionary<int, EditBlock>();
        var suppressed = new HashSet<int>();
        foreach (var block in blocks)
        {
            if (block.TheirsIndices.Length == 0)
            {
                continue;
            }
            trigger[block.TheirsIndices[0]] = block;
            foreach (var theirsIndex in block.TheirsIndices[1..])
            {
                suppressed.Add(theirsIndex);
            }
        }

        var beforeAt = new Dictionary<int, List<EditBlock>>();
        var afterAt = new Dictionary<int, List<EditBlock>>();
        var endBlocks = new List<EditBlock>();
        foreach (var block in blocks.OrderBy(block => block.Anchor).ThenBy(block => block.Sequence))
        {
            if (block.TheirsIndices.Length > 0)
            {
                continue;
            }
            if (block.Anchor >= baseLines.Count)
            {
                endBlocks.Add(block);
            }
            else if (block.After)
            {
                Add(afterAt, block.Anchor, block);
            }
            else
            {
                Add(beforeAt, block.Anchor, block);
            }
        }

        var matchedTheirs = new HashSet<int>(trigger.Keys);
        matchedTheirs.UnionWith(suppressed);
        var preExtras = new List<int>();
        var extrasAt = new Dictionary<int, List<int>>();
        for (var theirsIndex = 0; theirsIndex < theirsLines.Count; theirsIndex++)
        {
            if (theirsMatchedBase[theirsIndex] is not null || matchedTheirs.Contains(theirsIndex))
            {
                continue;
            }
            var predecessor = -1;
            for (var previous = 0; previous < theirsIndex; previous++)
            {
                if (theirsMatchedBase[previous] is not null)
                {
                    predecessor = theirsMatchedBase[previous]!.Value;
                }
            }
            if (predecessor < 0)
            {
                preExtras.Add(theirsIndex);
            }
            else
            {
                Add(extrasAt, predecessor, theirsIndex);
            }
        }

        var result = new List<AiKnowledgeOcrProofreadItem>(blocks.Count + theirsLines.Count);
        EmitExtras(preExtras);

        for (var baseIndex = 0; baseIndex < baseLines.Count; baseIndex++)
        {
            foreach (var block in beforeAt.GetValueOrDefault(baseIndex) ?? [])
            {
                result.Add(BlockItem(block));
            }
            foreach (var theirsIndex in baseToTheirs.GetValueOrDefault(baseIndex, []).OrderBy(value => value))
            {
                if (removedTheirs.Contains(theirsIndex) || suppressed.Contains(theirsIndex))
                {
                    continue;
                }
                if (trigger.TryGetValue(theirsIndex, out var replacement))
                {
                    result.Add(BuildReplacement(replacement, theirsLines));
                    continue;
                }
                result.Add(MachineItem(theirsLines[theirsIndex]));
            }
            EmitExtras(extrasAt.GetValueOrDefault(baseIndex) ?? []);
            foreach (var block in afterAt.GetValueOrDefault(baseIndex) ?? [])
            {
                result.Add(BlockItem(block));
            }
        }
        foreach (var block in endBlocks.OrderBy(block => block.Sequence))
        {
            result.Add(BlockItem(block));
        }

        return new ProofreadMergeResult(result, orphanCount, IsOrderChanged(result, theirsLines));

        void EmitExtras(IEnumerable<int> theirsIndices)
        {
            foreach (var theirsIndex in theirsIndices)
            {
                result.Add(MachineItem(theirsLines[theirsIndex]));
            }
        }
    }

    private static AiKnowledgeOcrProofreadItem BlockItem(EditBlock block)
        => block.IsOrphan
            ? block.Item with { OriginLineIds = [], NeedsReview = true }
            : block.Item;

    private static AiKnowledgeOcrProofreadItem BuildReplacement(EditBlock block,
        IReadOnlyList<AiKnowledgeOcrBaselineLine> theirsLines)
    {
        var left = block.TheirsIndices.Select(index => theirsLines[index].Left)
            .Where(value => value is not null).Min();
        var top = block.TheirsIndices.Select(index => theirsLines[index].Top)
            .Where(value => value is not null).Min();
        var right = block.TheirsIndices.Select(index => theirsLines[index].Right)
            .Where(value => value is not null).Max();
        var bottom = block.TheirsIndices.Select(index => theirsLines[index].Bottom)
            .Where(value => value is not null).Max();
        return block.Item with
        {
            OriginLineIds = block.TheirsIndices.Select(index => theirsLines[index].LineId).ToArray(),
            Left = left,
            Top = top,
            Right = right,
            Bottom = bottom,
            NeedsReview = false
        };
    }

    private static AiKnowledgeOcrProofreadItem MachineItem(AiKnowledgeOcrBaselineLine line)
        => new(
            AiKnowledgeOcrProofreadShape.LineItemType,
            GroupKeyOf(line.LineId),
            [line.LineId],
            line.Text,
            line.Left,
            line.Top,
            line.Right,
            line.Bottom,
            line.Score,
            AiKnowledgeOcrProofreadShape.OriginBaseline,
            false,
            false,
            null,
            false);

    private static string? GroupKeyOf(string lineId)
    {
        var groupIndex = AiKnowledgeOcrBaselineBuilder.TryParseGroupKey(lineId);
        return groupIndex is int index ? AiKnowledgeOcrBaselineBuilder.GroupKey(index) : lineId;
    }

    private static bool IsOrderChanged(IReadOnlyList<AiKnowledgeOcrProofreadItem> merged,
        IReadOnlyList<AiKnowledgeOcrBaselineLine> theirsLines)
    {
        if (merged.Any(item => string.Equals(item.ItemType, AiKnowledgeOcrProofreadShape.LineItemType,
                StringComparison.Ordinal) && item.OriginLineIds.Count == 0))
        {
            return true;
        }

        var machineIds = theirsLines.Select(line => line.LineId).ToArray();
        var machineSet = new HashSet<string>(machineIds, StringComparer.Ordinal);
        var actual = merged
            .Where(item => string.Equals(item.ItemType, AiKnowledgeOcrProofreadShape.LineItemType,
                StringComparison.Ordinal))
            .SelectMany(item => item.OriginLineIds)
            .Where(machineSet.Contains)
            .ToArray();
        var expected = machineIds.Where(actual.Contains).ToArray();
        return !actual.SequenceEqual(expected);
    }

    private static void Add<TKey, TValue>(Dictionary<TKey, List<TValue>> map, TKey key, TValue value)
        where TKey : notnull
    {
        if (!map.TryGetValue(key, out var list))
        {
            map[key] = list = [];
        }
        list.Add(value);
    }

    private static List<(int Base, int Theirs, bool Stable)> Align(
        IReadOnlyList<AiKnowledgeOcrBaselineLine> baseLines,
        IReadOnlyList<AiKnowledgeOcrBaselineLine> theirsLines)
    {
        if (baseLines.Count == 0 || theirsLines.Count == 0)
        {
            return [];
        }
        if (baseLines.Count > AiKnowledgeOcrProofreadShape.MaxLcsLinesPerPage
            || theirsLines.Count > AiKnowledgeOcrProofreadShape.MaxLcsLinesPerPage)
        {
            return ExactAlign(baseLines, theirsLines);
        }

        var rowCount = baseLines.Count;
        var columnCount = theirsLines.Count;
        var score = new int[rowCount + 1, columnCount + 1];
        var weight = new int[rowCount + 1, columnCount + 1];
        var typicalHeight = TypicalLineHeight(baseLines);
        for (var row = 1; row <= rowCount; row++)
        {
            for (var column = 1; column <= columnCount; column++)
            {
                var match = MatchWeight(baseLines[row - 1], theirsLines[column - 1], typicalHeight);
                weight[row, column] = match;
                var diagonal = match > 0 ? score[row - 1, column - 1] + match : int.MinValue;
                score[row, column] = Math.Max(Math.Max(score[row - 1, column], score[row, column - 1]), diagonal);
            }
        }

        var pairs = new List<(int Base, int Theirs, bool Stable)>();
        var cursorRow = rowCount;
        var cursorColumn = columnCount;
        while (cursorRow > 0 && cursorColumn > 0)
        {
            var match = weight[cursorRow, cursorColumn];
            if (match > 0 && score[cursorRow, cursorColumn] == score[cursorRow - 1, cursorColumn - 1] + match)
            {
                var baseIndex = cursorRow - 1;
                var theirsIndex = cursorColumn - 1;
                pairs.Add((baseIndex, theirsIndex,
                    IsStableMatch(baseLines[baseIndex], theirsLines[theirsIndex], typicalHeight)));
                cursorRow--;
                cursorColumn--;
            }
            else if (score[cursorRow, cursorColumn] == score[cursorRow - 1, cursorColumn])
            {
                cursorRow--;
            }
            else
            {
                cursorColumn--;
            }
        }
        pairs.Reverse();
        return pairs;
    }

    /// <summary>稳定匹配：几何兼容且文本基本未变（相似度不低于 0.9），用于判定「剔除」是否误伤机器改写。</summary>
    private static bool IsStableMatch(AiKnowledgeOcrBaselineLine baseLine, AiKnowledgeOcrBaselineLine theirsLine,
        double typicalHeight)
        => GeometryCompatible(baseLine, theirsLine, typicalHeight)
            && Similarity(baseLine.Text, theirsLine.Text) >= 0.9;

    private static int MatchWeight(AiKnowledgeOcrBaselineLine baseLine, AiKnowledgeOcrBaselineLine theirsLine,
        double typicalHeight)
    {
        if (!GeometryCompatible(baseLine, theirsLine, typicalHeight))
        {
            return 0;
        }
        if (string.Equals(baseLine.Text, theirsLine.Text, StringComparison.Ordinal))
        {
            return 2;
        }
        return Similarity(baseLine.Text, theirsLine.Text) >= AiKnowledgeOcrProofreadShape.LineSimilarityThreshold
            ? 1
            : 0;
    }

    private static bool GeometryCompatible(AiKnowledgeOcrBaselineLine baseLine,
        AiKnowledgeOcrBaselineLine theirsLine, double typicalHeight)
    {
        if (baseLine.Top is not double baseTop || baseLine.Bottom is not double baseBottom
            || theirsLine.Top is not double theirsTop || theirsLine.Bottom is not double theirsBottom)
        {
            return true;
        }
        var threshold = Math.Max(typicalHeight, 8) * 1.5;
        return Math.Abs((baseTop + baseBottom) / 2 - (theirsTop + theirsBottom) / 2) <= threshold;
    }

    private static double TypicalLineHeight(IReadOnlyList<AiKnowledgeOcrBaselineLine> lines)
    {
        var heights = lines
            .Where(line => line.Top is not null && line.Bottom is not null && line.Bottom > line.Top)
            .Select(line => line.Bottom!.Value - line.Top!.Value)
            .OrderBy(height => height)
            .ToArray();
        return heights.Length == 0 ? 16 : heights[heights.Length / 2];
    }

    private static double Similarity(string left, string right)
    {
        if (left.Length == 0 || right.Length == 0)
        {
            return 0;
        }
        var distance = Levenshtein(left, right);
        return 1.0 - distance / (double)Math.Max(left.Length, right.Length);
    }

    private static int Levenshtein(string left, string right)
    {
        var previous = new int[right.Length + 1];
        var current = new int[right.Length + 1];
        for (var column = 0; column <= right.Length; column++)
        {
            previous[column] = column;
        }
        for (var row = 1; row <= left.Length; row++)
        {
            current[0] = row;
            for (var column = 1; column <= right.Length; column++)
            {
                var cost = left[row - 1] == right[column - 1] ? 0 : 1;
                current[column] = Math.Min(Math.Min(current[column - 1] + 1, previous[column] + 1),
                    previous[column - 1] + cost);
            }
            (previous, current) = (current, previous);
        }
        return previous[right.Length];
    }

    private static List<(int Base, int Theirs, bool Stable)> ExactAlign(
        IReadOnlyList<AiKnowledgeOcrBaselineLine> baseLines,
        IReadOnlyList<AiKnowledgeOcrBaselineLine> theirsLines)
    {
        var queues = new Dictionary<string, Queue<int>>(StringComparer.Ordinal);
        for (var index = 0; index < theirsLines.Count; index++)
        {
            if (!queues.TryGetValue(theirsLines[index].Text, out var queue))
            {
                queues[theirsLines[index].Text] = queue = new Queue<int>();
            }
            queue.Enqueue(index);
        }

        var pairs = new List<(int Base, int Theirs, bool Stable)>();
        var lastTheirs = -1;
        for (var baseIndex = 0; baseIndex < baseLines.Count; baseIndex++)
        {
            var queue = queues.GetValueOrDefault(baseLines[baseIndex].Text);
            if (queue is null)
            {
                continue;
            }
            while (queue.Count > 0 && queue.Peek() <= lastTheirs)
            {
                queue.Dequeue();
            }
            if (queue.Count == 0)
            {
                continue;
            }
            lastTheirs = queue.Dequeue();
            pairs.Add((baseIndex, lastTheirs, true));
        }
        return pairs;
    }

    private sealed class EditBlock(
        AiKnowledgeOcrProofreadItem item,
        int anchor,
        bool after,
        int sequence,
        int[] theirsIndices,
        bool isOrphan)
    {
        public AiKnowledgeOcrProofreadItem Item { get; } = item;

        public int Anchor { get; } = anchor;

        public bool After { get; } = after;

        public int Sequence { get; } = sequence;

        public int[] TheirsIndices { get; } = theirsIndices;

        public bool IsOrphan { get; } = isOrphan;
    }
}
