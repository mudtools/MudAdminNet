namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 技能包治理作用域（PRD-26 版本行模型）：
/// 技能包以 <c>Name</c> 聚合、引用冻结到具体版本行，故"停用/删除"需显式声明作用域，
/// 避免"停用最新版本却漏掉被引用的旧版本"。
/// </summary>
public static class AiSkillScopes
{
    /// <summary>整包：作用于该技能名下的<b>全部未删除版本行</b>（管理端列表/卡片默认）。</summary>
    public const string Package = "package";

    /// <summary>单版本：仅作用于传入的版本行（版本历史抽屉内的进阶治理）。</summary>
    public const string Version = "version";
}