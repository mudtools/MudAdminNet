using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Dsl;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Lifecycle;

/// <summary>
/// 编译产物三元组校验单一实现：DSL 语义哈希 / schema 版本 / 编译器版本必须跨快照一致，
/// 任何漂移都拒绝续跑或分叉；调用方按自身错误语义（运行恢复 vs 分叉）映射异常类型。
/// </summary>
internal static class AiCompiledWorkflowGuard
{
    /// <summary>两组三元组是否完全一致。</summary>
    public static bool TripleMatches(string dslHash, int schemaVersion, string compilerVersion,
        string boundDslHash, int boundSchemaVersion, string boundCompilerVersion)
        => string.Equals(dslHash, boundDslHash, StringComparison.Ordinal)
           && schemaVersion == boundSchemaVersion
           && string.Equals(compilerVersion, boundCompilerVersion, StringComparison.Ordinal);

    /// <summary>运行恢复边界：编译产物同时匹配运行绑定与检查点快照。</summary>
    public static void EnsureRunBound(AiCompiledWorkflow compiled, SysAiWorkflowRun run,
        SysAiWorkflowCheckpoint checkpoint)
    {
        var matches = TripleMatches(compiled.SemanticHash, compiled.Dsl.SchemaVersion,
                          AiWorkflowDslCodec.CompilerVersion, run.WorkflowDslHash, run.WorkflowSchemaVersion,
                          run.CompilerVersion)
            && TripleMatches(checkpoint.DslHash, checkpoint.WorkflowSchemaVersion, checkpoint.CompilerVersion,
                          run.WorkflowDslHash, run.WorkflowSchemaVersion, run.CompilerVersion);
        if (!matches)
        {
            throw new AiChatException(AiChatErrorCodes.WorkflowResumeRejected,
                "DSL 语义哈希/schema 版本/编译器版本与运行绑定快照不一致，拒绝续跑");
        }
    }

    /// <summary>分叉边界：检查点快照匹配当前编译产物。</summary>
    public static void EnsureCheckpointBound(SysAiWorkflowCheckpoint checkpoint, AiCompiledWorkflow compiled)
    {
        var tripleOk = TripleMatches(compiled.SemanticHash, compiled.Dsl.SchemaVersion,
            AiWorkflowDslCodec.CompilerVersion, checkpoint.DslHash, checkpoint.WorkflowSchemaVersion,
            checkpoint.CompilerVersion);
        if (!tripleOk)
        {
            throw new AiCheckpointForkException(AiCheckpointForkException.TripleMismatch,
                "检查点 DSL 语义哈希/schema 版本/编译器版本与当前编译结果不一致，拒绝分叉");
        }
    }
}
