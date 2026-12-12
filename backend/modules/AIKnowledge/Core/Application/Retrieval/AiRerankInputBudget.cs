namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// 重排放排前的输入体积收敛：逐条截断超长分段，并在总预算用尽时停止追加。
/// <para>
/// 重排模型对「单条文档」与「单次请求总量」都有 token 上限（部分模型单次仅 3 万～5 万），超限直接 400
/// （如 document index:N is invalid）。这里先做体积收敛，避免历史脏数据（整张表格一个块）把预算打穿；
/// 块本身有界时这一步不会裁剪任何内容。
/// </para>
/// <para>
/// 返回的索引与输入一一对应，重排结果按原始候选下标回填；未入选的候选由调用方按融合分数兜底排序，
/// 不直接丢弃（比静默截掉尾部更能保住召回）。
/// </para>
/// </summary>
public static class AiRerankInputBudget
{
    /// <summary>
    /// 构造送排文本。
    /// <returns>送排文本列表、对应的原始候选下标、是否发生过截断或提前停止。</returns>
    /// <remarks>
    /// 第一条无条件入选（总预算下限即单条上限）：配置失衡（总量 &lt; 单条）时仍能完成重排，
    /// 与"第一条之后再检查预算"的收敛口径一致。
    /// </remarks>
    public static (List<string> Inputs, List<int> Indexes, bool Trimmed) Build(
        IReadOnlyList<string> contents, int maxCharsPerDocument, int maxTotalChars)
    {
        var perDocument = Math.Max(1, maxCharsPerDocument);
        var total = Math.Max(0, maxTotalChars);

        var inputs = new List<string>();
        var indexes = new List<int>();
        var used = 0;
        var trimmed = false;

        for (var index = 0; index < contents.Count; index++)
        {
            var content = contents[index] ?? string.Empty;
            if (content.Length > perDocument)
            {
                content = content[..perDocument];
                trimmed = true;
            }

            if (inputs.Count > 0 && used + content.Length > total)
            {
                // 预算只够装下已入选的部分：停止追加，剩余候选交由调用方兜底（不视为错误）。
                trimmed = true;
                break;
            }

            used += content.Length;
            inputs.Add(content);
            indexes.Add(index);
        }

        return (inputs, indexes, trimmed);
    }
}
