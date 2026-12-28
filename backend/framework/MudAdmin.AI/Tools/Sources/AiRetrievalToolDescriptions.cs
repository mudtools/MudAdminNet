namespace MudAdmin.AI.Tools.Sources;

/// <summary>五个检索工具的说明文案：轮次上限对模型可见，便于其规划多步检索。</summary>
internal sealed record AiRetrievalToolDescriptions(
    string SearchKnowledge,
    string ReadChunk,
    string ListDocuments,
    string GrepChunks,
    string SearchMetadata)
{
    /// <summary>按轮次上限生成说明文案（至少 1 轮）。</summary>
    public static AiRetrievalToolDescriptions Create(int maxRounds)
    {
        var rounds = Math.Max(1, maxRounds);
        return new AiRetrievalToolDescriptions(
            "在多步检索模式下检索当前智能体绑定的知识库，返回带稳定编号 [ID:n] 的命中片段与 Claim 区块"
            + "（claim 含 statement、exact quote 与 ref，重复下发命中的 seen=true 只给指针）。"
            + "入参 intent 说明本次检索目的（1~300 字符），每轮至多 " + rounds
            + " 轮；需要细节时用 read_chunk 精读。不要重复提交相同查询与 intent。",
            "按锚点分段窗口精读：入参 documentId、anchorChunkIds（1~20 个分段 ID 字符串）、numberNeighbors（0~20，"
            + "默认 0）、raw（默认 false 时 Claim 优先返回 statement+quote+ref，无 Claim 回退原文；true 返回原文）"
            + "与 intent（本次精读目的，可省略）。重复正文返回 seen=true 与引用指针。",
            "列出当前用户在这些知识库中有权查看的已就绪文档（最多 20 条），"
            + "用于在检索前确认资料范围。",
            "在用户有权查看的分段正文中做定位：支持子串（isRegex=false）、简单 | 分支、字符类与简单量词等线性安全正则；"
            + "禁止环视、反向引用与原子组。返回命中位置与带 [ID:n] 的上下文片段；入参 intent 说明定位目的。",
            "按知识库声明的元数据字段结构化过滤文档（conditions 为 {key,op,value} 列表，logic 取 and/or），"
            + "只收窄可见范围，不放宽权限；库未声明元数据字段时返回 applied=false。"
        );
    }
}
