namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>流程令牌状态（flow_token.status）：活跃、等待汇聚、等待事件、等待子流程、已完成、已取消</summary>
public static class WorkflowTokenStatus
{
    /// <summary>活跃：节点已进入并持有待办/正在同步执行</summary>
    public const string Active = "ACTIVE";

    /// <summary>等待汇聚：分支已到达汇聚点，等待其余分支</summary>
    public const string WaitingJoin = "WAITING_JOIN";

    /// <summary>等待事件：定时/消息捕获节点挂起，等待唤醒</summary>
    public const string WaitingEvent = "WAITING_EVENT";

    /// <summary>等待子流程：子实例运行中，父令牌挂起</summary>
    public const string WaitingSub = "WAITING_SUB";

    /// <summary>已完成：令牌已消费（节点放行或汇聚被合并）</summary>
    public const string Completed = "COMPLETED";

    /// <summary>已取消：退回/撤销/终止/级联删除</summary>
    public const string Cancelled = "CANCELLED";
}

/// <summary>令牌的节点种类编码（审批类直接复用 <see cref="WorkflowNodeKind"/>，此处为结构节点补充）</summary>
public static class WorkflowTokenKind
{
    /// <summary>开始节点</summary>
    public const string Start = "start";

    /// <summary>结束节点</summary>
    public const string End = "end";

    /// <summary>网关节点（互斥/并行/包容，含分裂与汇聚作用域）</summary>
    public const string Gateway = "gateway";

    /// <summary>事件捕获节点（定时/消息等待）</summary>
    public const string Event = "event";
}

/// <summary>
/// 流程令牌（flow_token）：引擎推进的最小执行单元，一个节点一条令牌。
/// 并行/包容分裂为每条分支派生带 <see cref="BranchKey"/> 的子令牌；汇聚点等待令牌以
/// <see cref="JoinGroup"/> 归组，唯一索引 (instance_id, join_group, branch_key) 兜底重复到达；
/// 汇聚作用域令牌（node_code=分裂网关）记录 <see cref="JoinExpect"/>/<see cref="JoinArrived"/>，
/// 原子累计到期望值的一方负责放行下游，其余分支令牌随实例结束级联取消。
/// 令牌完成/到达后置 join_group=NULL 释放唯一约束，便于退回重走时重新分裂。
/// </summary>
public class FlowToken : LogicalDeleteEntity
{
    /// <summary>主键id（雪花算法）</summary>
    public long Id { get; set; }

    /// <summary>流程实例id</summary>
    public long InstanceId { get; set; }

    /// <summary>节点编码</summary>
    public string NodeCode { get; set; } = string.Empty;

    /// <summary>节点类型（见 <see cref="WorkflowNodeType"/>）</summary>
    public int NodeType { get; set; }

    /// <summary>节点种类（节点处理器注册表键，见 <see cref="WorkflowNodeKind"/> 与 <c>IWorkflowNodeHandler.Kind</c>）</summary>
    public string NodeKind { get; set; } = string.Empty;

    /// <summary>令牌状态（见 <see cref="WorkflowTokenStatus"/>）</summary>
    public string Status { get; set; } = WorkflowTokenStatus.Active;

    /// <summary>父令牌id（分裂派生的子令牌、汇聚合并令牌均指向来源令牌）</summary>
    public long? ParentTokenId { get; set; }

    /// <summary>分支谱系（分裂产生，汇聚合并后回落到父谱系）</summary>
    public string? BranchKey { get; set; }

    /// <summary>汇聚组 = 目标汇聚节点编码；完成/取消后置 NULL 释放唯一约束</summary>
    public string? JoinGroup { get; set; }

    /// <summary>汇聚作用域令牌的期望到达数（本次分裂实际命中的分支数）</summary>
    public int JoinExpect { get; set; }

    /// <summary>汇聚作用域令牌的已到达数（原子累加，仅唯一获胜方继续放行）</summary>
    public int JoinArrived { get; set; }

    /// <summary>乐观锁版本（每次令牌状态变更递增）</summary>
    public int Version { get; set; }
}
