namespace MudAdmin.SharedKernel.TreeImport;

/// <summary>
/// 树形批量导入规划器：把输入行解析为「待创建节点 + 逐行错误」。
/// 纯函数，不触碰数据库；结构特定规则（编码、权限、实体工厂）由调用方补充。
/// </summary>
/// <remarks>
/// 解析语义：
/// list-item [逐段解析] 从根（parent=0）开始，每一段优先匹配库内既有子节点，其次匹配本批已创建的节点，否则创建；
/// list-item [叶节点冲突] 叶段命中库内节点即 DUPLICATE_EXISTING，命中本批节点即 DUPLICATE_IN_SHEET；
/// list-item [歧义] 同父下命中多个同名库内节点即 AMBIGUOUS_PARENT，要求补全路径；
/// list-item [排序] 显式排序优先，缺省按同级出现顺序自增。
/// </remarks>
public static class TreeImportPlanner
{
    /// <summary>临时节点 ID 基数：保证规划期父子引用在入库前可追踪（负数，不与真实主键冲突）。</summary>
    private const long TempIdBase = 1000L;

    /// <summary>
    /// 执行规划。
    /// </summary>
    /// <param name="inputs">解析成功的输入行（已含行号与路径段）</param>
    /// <param name="existing">库内现有节点（含逻辑删除以外的全部节点）</param>
    /// <param name="maxDepth">层级上限</param>
    public static TreeImportPlan Plan(IReadOnlyList<TreeImportInput> inputs, IReadOnlyList<TreeImportNode> existing,
        int maxDepth)
    {
        var errors = new List<TreeImportPlanError>();
        var nodes = new List<TreeImportPlannedNode>();

        // 库内节点：父级索引 + 路径键映射（仅登记解析过程中真正复用到的祖先）
        var childrenByParent = new Dictionary<long, List<TreeImportNode>>();
        foreach (var node in existing)
        {
            if (!childrenByParent.TryGetValue(node.ParentId, out var list))
            {
                list = [];
                childrenByParent[node.ParentId] = list;
            }
            list.Add(node);
        }

        var existingIdByPath = new Dictionary<string, long>(StringComparer.Ordinal);

        // 本批已创建节点：父令牌（真实 ID 或临时 ID）→ 名称键 → 临时 ID
        var createdByParent = new Dictionary<long, Dictionary<string, long>>();
        var autoOrderCounters = new Dictionary<long, int>();

        foreach (var input in inputs)
        {
            var rowNumber = input.RowNumber;
            var segments = input.Segments;
            var depthOrError = CheckDepth(segments, maxDepth, rowNumber, errors);
            if (depthOrError is not null)
            {
                continue;
            }

            long parentId = 0;
            var pathSoFar = new List<string>(segments.Count);

            for (var index = 0; index < segments.Count; index++)
            {
                var segment = segments[index];
                var nameKey = Normalize(segment);
                pathSoFar.Add(segment);
                var isLeaf = index == segments.Count - 1;

                var existingMatches = FindExisting(childrenByParent, parentId, nameKey);

                if (existingMatches.Count > 1)
                {
                    errors.Add(new TreeImportPlanError(rowNumber, TreeImportErrorCodes.AmbiguousParent,
                        $"路径'{string.Join(TreeImportParser.Separator, pathSoFar)}'存在多个同名上级节点，请补全路径消歧"));
                    break;
                }

                if (existingMatches.Count == 1)
                {
                    if (isLeaf)
                    {
                        // 增量语义：叶节点命中库内节点即冲突（前缀复用不受影响）
                        errors.Add(new TreeImportPlanError(rowNumber, TreeImportErrorCodes.DuplicateExisting,
                            $"节点'{string.Join(TreeImportParser.Separator, pathSoFar)}'已存在"));
                        break;
                    }

                    var matched = existingMatches[0];
                    parentId = matched.Id;
                    existingIdByPath[TreeImportParser.PathKey(pathSoFar)] = matched.Id;
                    continue;
                }

                if (isLeaf && TryFindCreated(createdByParent, parentId, nameKey, out _))
                {
                    errors.Add(new TreeImportPlanError(rowNumber, TreeImportErrorCodes.DuplicateInSheet,
                        $"本批次中节点'{string.Join(TreeImportParser.Separator, pathSoFar)}'重复"));
                    break;
                }

                // 需要创建：叶段为 New，中间段为 Supplement
                if (!TryFindCreated(createdByParent, parentId, nameKey, out var createdId))
                {
                    createdId = -(rowNumber * TempIdBase + index + 1);
                    // 用户排序只作用于叶子节点；自动补齐层固定按同级出现顺序自增，保证可复现
                    var order = isLeaf ? input.Order ?? NextAutoOrder(autoOrderCounters, parentId)
                        : NextAutoOrder(autoOrderCounters, parentId);
                    var planned = new TreeImportPlannedNode(
                        rowNumber,
                        string.Join(TreeImportParser.Separator, pathSoFar),
                        segment,
                        index + 1,
                        order,
                        isLeaf ? TreeImportNodeKind.New : TreeImportNodeKind.Supplement,
                        TreeImportParser.PathKey(pathSoFar));
                    nodes.Add(planned);

                    if (!createdByParent.TryGetValue(parentId, out var siblings))
                    {
                        siblings = new Dictionary<string, long>(StringComparer.Ordinal);
                        createdByParent[parentId] = siblings;
                    }
                    siblings[nameKey] = createdId;
                }

                parentId = createdId;
            }
        }

        // 深度升序输出，保证入库时父级先于子级落库
        nodes.Sort(static (a, b) => a.Depth != b.Depth ? a.Depth.CompareTo(b.Depth) : a.RowNumber.CompareTo(b.RowNumber));
        errors.Sort(static (a, b) => a.RowNumber != b.RowNumber
            ? a.RowNumber.CompareTo(b.RowNumber)
            : string.CompareOrdinal(a.Code, b.Code));

        return new TreeImportPlan(nodes, errors, inputs.Count, existingIdByPath);
    }

    private static string? CheckDepth(IReadOnlyList<string> segments, int maxDepth, int rowNumber,
        List<TreeImportPlanError> errors)
    {
        if (segments.Count > maxDepth)
        {
            errors.Add(new TreeImportPlanError(rowNumber, TreeImportErrorCodes.DepthExceeded,
                $"节点路径层级不能超过 {maxDepth} 层"));
            return "skip";
        }

        return null;
    }

    private static List<TreeImportNode> FindExisting(Dictionary<long, List<TreeImportNode>> childrenByParent,
        long parentId, string nameKey)
    {
        if (!childrenByParent.TryGetValue(parentId, out var children))
        {
            return [];
        }

        return children.Where(child => string.Equals(Normalize(child.Name), nameKey, StringComparison.Ordinal)).ToList();
    }

    private static bool TryFindCreated(Dictionary<long, Dictionary<string, long>> createdByParent, long parentId,
        string nameKey, out long createdId)
    {
        if (createdByParent.TryGetValue(parentId, out var siblings)
            && siblings.TryGetValue(nameKey, out createdId))
        {
            return true;
        }

        createdId = 0;
        return false;
    }

    private static int NextAutoOrder(Dictionary<long, int> counters, long parentId)
    {
        var next = counters.GetValueOrDefault(parentId) + 1;
        counters[parentId] = next;
        return next;
    }

    private static string Normalize(string name) => name.ToUpperInvariant();
}
