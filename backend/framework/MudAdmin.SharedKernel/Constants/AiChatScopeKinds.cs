namespace MudAdmin.SharedKernel.Constants;

/// <summary>会话检索作用域类型（写入会话表与流式帧的稳定小写码）。</summary>
public static class AiChatScopeKinds
{
    /// <summary>智能体作用域：知识集合取自发布快照</summary>
    public const string Agent = "agent";

    /// <summary>知识库作用域：知识集合恒为该单库</summary>
    public const string Knowledge = "knowledge";
}
