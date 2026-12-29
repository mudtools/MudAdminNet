namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>向量同步发件箱发布模式：普通索引或人工校对增量。</summary>
public static class AiKnowledgeVectorPublishMode
{
    /// <summary>普通索引代次。</summary>
    public const string Index = "index";

    /// <summary>人工校对增量代次，走独立的任务校验与非阻断切换分支。</summary>
    public const string Proofread = "proofread";
}
