using Microsoft.Extensions.Options;

using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiOrchestration.Tests;

/// <summary>
/// 编译器测试夹具：沙箱总闸默认按启用构造，专门测 Code 节点的用例可显式关闭；
/// 编排选项默认值即生产默认（MaxLoopIterations=1024）。
/// </summary>
internal static class AiWorkflowCompilerForTest
{
    public static AiWorkflowCompiler Create(bool sandboxEnabled = true, int? maxLoopIterations = null,
        bool orchestrationEnabled = true)
        => new(new AiNodeComponentRegistry(),
            new FixedOptionsMonitor<AiSandboxOptions>(new AiSandboxOptions { Enabled = sandboxEnabled }),
            new FixedOptionsMonitor<AiOrchestrationOptions>(new AiOrchestrationOptions
            {
                Enabled = orchestrationEnabled,
                MaxLoopIterations = maxLoopIterations ?? 1024
            }));
}

/// <summary>固定值 IOptionsMonitor 测试替身（不触发变更回调）。</summary>
internal sealed class FixedOptionsMonitor<T>(T value) : IOptionsMonitor<T>
{
    public T CurrentValue => value;

    public T Get(string? name) => value;

    public IDisposable? OnChange(Action<T, string?> listener) => null;
}
