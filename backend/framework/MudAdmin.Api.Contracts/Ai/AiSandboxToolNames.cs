namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 代码沙箱工具名（<c>execute_code</c>）：契约层唯一真相。
/// <para>
/// 与 Code 编排节点共用同一 <see cref="ICodeExecutionSandbox"/> 端口；
/// 默认 <c>Ai:Sandbox:Enabled=false</c>，关闭时工具与节点均不登记/不可用。
/// </para>
/// </summary>
public static class AiSandboxToolNames
{
    /// <summary>在受控沙箱内执行 python/javascript 代码片段</summary>
    public const string ExecuteCode = "execute_code";

    /// <summary>支持的语言（小写代码）</summary>
    public static IReadOnlySet<string> SupportedLanguages { get; } =
        new HashSet<string>(StringComparer.Ordinal) { "python", "javascript" };
}
