namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 分支谱系（flow_token.branch_key）：并行/包容分裂时给每条分支的令牌打标，
/// 分支内后续节点的令牌原样继承；汇聚放行后回落为父谱系。
/// 编码形如 <c>splitA#0|splitB#2</c>：<c>|</c> 分隔嵌套层级，<c>#序号</c> 标识同一分裂下的分支。
/// </summary>
public static class WorkflowBranchKey
{
    private const char LevelSeparator = '|';
    private const char BranchSeparator = '#';

    /// <summary>在父谱系下追加一层分支标识</summary>
    public static string Combine(string? parent, string splitNodeCode, int branchIndex)
        => string.IsNullOrEmpty(parent)
            ? $"{splitNodeCode}{BranchSeparator}{branchIndex}"
            : $"{parent}{LevelSeparator}{splitNodeCode}{BranchSeparator}{branchIndex}";

    /// <summary>回到父谱系（汇聚放行后的下游待办不再携带已结束的分支层级）</summary>
    public static string? Parent(string? branchKey)
    {
        if (string.IsNullOrEmpty(branchKey))
        {
            return null;
        }

        var index = branchKey.LastIndexOf(LevelSeparator);
        return index < 0 ? null : branchKey[..index];
    }
}
