namespace MudAdmin.Modules.AiOrchestration.Compile.Rules;

/// <summary>
/// DSL 静态校验规则：按领域拆分（节点/边/变量/作用域/拓扑/分支/输入绑定/模板/重试），
/// 统一读写 <see cref="CompileContext"/>，由编译器按顺序装配成规则链。
/// </summary>
internal interface IAiCompileRule
{
    /// <summary>执行本领域校验并向上下文累积问题（必要时填充节点/边/变量产物）。</summary>
    void Validate(CompileContext context);
}
