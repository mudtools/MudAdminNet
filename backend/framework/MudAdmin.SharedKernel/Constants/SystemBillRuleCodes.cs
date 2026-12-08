namespace MudAdmin.SharedKernel.Constants;

/// <summary>
/// 系统内置业务编码规则编码：随启动同步补齐规则与计数器，不允许删除、停用或修改模板。
/// 业务表只消费取号端口，不感知规则模板本身。
/// </summary>
public static class SystemBillRuleCodes
{
    /// <summary>文档中心文档编号</summary>
    public const string Document = "DOC";

    /// <summary>AI 知识库编号</summary>
    public const string AiKnowledge = "AIKB";

    /// <summary>AI 知识库文档编号（全局唯一，独立于来源文档编号）</summary>
    public const string AiKnowledgeDocument = "KBDOC";

    public static bool IsSystem(string? ruleCode)
        => ruleCode is Document or AiKnowledge or AiKnowledgeDocument;
}
