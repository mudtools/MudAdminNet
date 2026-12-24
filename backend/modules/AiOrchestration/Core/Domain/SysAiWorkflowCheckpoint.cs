namespace MudAdmin.Modules.AiOrchestration.Domain;

/// <summary>
/// 图执行检查点（sys_ai_workflow_checkpoint）：节点完整成功（含副作用提交）后追加的业务态快照。
/// <para>
/// 只存 <c>CanvasState</c> 序列化与运行绑定三元组，不持久化 MAF 会话/引擎态；
/// 恢复时校验 <see cref="DslHash"/> / <see cref="WorkflowSchemaVersion"/> / <see cref="CompilerVersion"/>
/// 与运行绑定快照一致，禁止用旧检查点执行新图（FR-B.7）。
/// </para>
/// <para>
/// 追加写入、只读不改：行永不删除覆盖；<see cref="Version"/> 仅作单行乐观锁占位，
/// 便于同 run+node 的重复写入防护（当前按追加语义使用）。
/// </para>
/// </summary>
public sealed class SysAiWorkflowCheckpoint : EntityBase
{
    /// <summary>节点 id 列最大长度</summary>
    public const int NodeIdMaxLength = 128;

    /// <summary>哈希 / 编译器版本列最大长度</summary>
    public const int HashMaxLength = 64;

    /// <summary>主键（应用侧雪花）</summary>
    public long Id { get; set; }

    /// <summary>所属编排运行（sys_ai_workflow_run.id）</summary>
    public long RunId { get; set; }

    /// <summary>本检查点覆盖到的最后一个已完成节点 id</summary>
    public string NodeId { get; set; } = string.Empty;

    /// <summary>执行游标（已完成节点数，恢复时用于重放计数）</summary>
    public int Cursor { get; set; }

    /// <summary>画布状态 JSON（全局变量 + 已完成节点输出 + 失败明细 + 终态回答）</summary>
    public string StateJson { get; set; } = string.Empty;

    /// <summary>DSL 语义哈希（排除布局）</summary>
    public string DslHash { get; set; } = string.Empty;

    /// <summary>DSL schema 版本</summary>
    public int WorkflowSchemaVersion { get; set; }

    /// <summary>编译器版本</summary>
    public string CompilerVersion { get; set; } = string.Empty;

    /// <summary>乐观锁版本号（新建默认 1）</summary>
    public int Version { get; set; } = 1;

    /// <summary>写入时间（由审计 AOP 填充，UTC）</summary>
    public DateTime? CreateTime { get; set; }
}
