using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Ports;

/// <summary>
/// 流程引擎运行时仓储端口（对应源 warm-flow 的 InsService/TaskService/UserService/HisTaskService 写侧）：
/// 实例、待办任务、办理人、历史任务、业务扩展的读写；逻辑删除统一改 del_flag。
/// 事务边界由管道 Behavior 承载（命令实现 ITransactionalCommand），仓储不注入工作单元。
/// </summary>
public interface IFlowEngineRepository
{
    /// <summary>按主键加载实例</summary>
    Task<FlowInstance?> GetInstanceAsync(long instanceId, CancellationToken ct = default);

    /// <summary>按业务 id 加载实例</summary>
    Task<FlowInstance?> GetInstanceByBusinessIdAsync(string businessId, CancellationToken ct = default);

    /// <summary>按业务 id 批量加载实例（业务单据删除时级联清理）</summary>
    Task<IReadOnlyList<FlowInstance>> GetInstancesByBusinessIdsAsync(IReadOnlyCollection<string> businessIds,
        CancellationToken ct = default);

    /// <summary>级联逻辑删除实例及其待办/办理人/历史任务（子流程实例一并递归删除）</summary>
    Task<int> DeleteInstancesCascadeAsync(IReadOnlyCollection<long> instanceIds, CancellationToken ct = default);

    /// <summary>父实例派生的子流程实例（按父实例 id，未删除）</summary>
    Task<IReadOnlyList<FlowInstance>> GetChildInstancesAsync(long parentInstanceId,
        CancellationToken ct = default);

    /// <summary>新增实例（主键由雪花算法回填）</summary>
    Task AddInstanceAsync(FlowInstance instance, CancellationToken ct = default);

    /// <summary>更新实例的运行时字段（节点、状态、变量、快照、激活态）</summary>
    Task<bool> UpdateInstanceAsync(FlowInstance instance, CancellationToken ct = default);

    /// <summary>按主键加载待办任务</summary>
    Task<FlowTask?> GetTaskAsync(long taskId, CancellationToken ct = default);

    /// <summary>实例下的全部待办任务</summary>
    Task<IReadOnlyList<FlowTask>> GetTasksAsync(long instanceId, CancellationToken ct = default);

    /// <summary>新增待办任务</summary>
    Task AddTasksAsync(IReadOnlyList<FlowTask> tasks, CancellationToken ct = default);

    /// <summary>按主键加载令牌</summary>
    Task<FlowToken?> GetTokenAsync(long tokenId, CancellationToken ct = default);

    /// <summary>实例下的全部令牌（未删除，按生成顺序升序）</summary>
    Task<IReadOnlyList<FlowToken>> GetTokensAsync(long instanceId, CancellationToken ct = default);

    /// <summary>
    /// 实例下指定汇聚组的活跃作用域令牌（status=ACTIVE 且 join_group 匹配，取最新一条）：
    /// 到达汇聚时读取期望到达数与原子累计计数。
    /// </summary>
    Task<FlowToken?> GetJoinScopeTokenAsync(long instanceId, string joinGroup, CancellationToken ct = default);

    /// <summary>实例下指定汇聚组的等待令牌（status=WAITING_JOIN，按到达顺序升序）</summary>
    Task<IReadOnlyList<FlowToken>> GetJoinWaitTokensAsync(long instanceId, string joinGroup,
        CancellationToken ct = default);

    /// <summary>新增令牌（主键由雪花算法回填）</summary>
    Task AddTokensAsync(IReadOnlyList<FlowToken> tokens, CancellationToken ct = default);

    /// <summary>按版本号 CAS 更新令牌的状态/汇聚归组/期望计数；成功时版本号自增</summary>
    Task<bool> UpdateTokenAsync(FlowToken token, CancellationToken ct = default);

    /// <summary>
    /// 到达汇聚（原子）：已到达数 +1；达到期望值时作用域令牌置 COMPLETED、join_group 置 NULL 并返回 true，
    /// 并发到达时只有唯一获胜方拿到 true 继续放行下游，其余分支保持等待。
    /// </summary>
    Task<bool> ArriveJoinTokenAsync(long scopeTokenId, CancellationToken ct = default);

    /// <summary>取消实例下全部未完成令牌（退回重走、撤销、终止、结束清理）</summary>
    Task<int> CancelInstanceTokensAsync(long instanceId, CancellationToken ct = default);

    /// <summary>取消实例下指定汇聚组的作用域与等待令牌（重新分裂时清旧组，避免期望值叠加）</summary>
    Task<int> CancelJoinTokensAsync(long instanceId, string joinGroup, CancellationToken ct = default);

    /// <summary>更新待办任务的顺签队列（pending_handlers）</summary>
    Task<bool> UpdateTaskAsync(FlowTask task, CancellationToken ct = default);

    /// <summary>
    /// 候选任务认领（原子）：仅当 claimed_by 为空且任务未删除时写入认领人，影响 1 行才算成功；
    /// 并发认领时只有一方拿到 true，另一方按「已被他人认领」处理。
    /// </summary>
    Task<bool> TryClaimTaskAsync(long taskId, long userId, CancellationToken ct = default);

    /// <summary>逻辑删除待办任务</summary>
    Task<int> DeleteTasksAsync(IReadOnlyCollection<long> taskIds, CancellationToken ct = default);

    /// <summary>
    /// 条件关闭单条待办（仅影响 1 行时返回 true）：并发办理时后到者拿到 false，
    /// 由引擎转成"任务已被他人办理"的业务异常，避免重复审批。
    /// </summary>
    Task<bool> CloseTaskAsync(long taskId, CancellationToken ct = default);

    /// <summary>按任务行 id（待办/历史任务）加载办理人</summary>
    Task<IReadOnlyList<FlowTaskUser>> GetTaskUsersAsync(IReadOnlyCollection<long> associatedIds, CancellationToken ct = default);

    /// <summary>新增办理人</summary>
    Task AddTaskUsersAsync(IReadOnlyList<FlowTaskUser> users, CancellationToken ct = default);

    /// <summary>按任务行 id 逻辑删除办理人</summary>
    Task<int> DeleteTaskUsersAsync(IReadOnlyCollection<long> associatedIds, CancellationToken ct = default);

    /// <summary>新增抄送接收人（flow_cc）</summary>
    Task AddCcsAsync(IReadOnlyList<FlowCc> ccs, CancellationToken ct = default);

    /// <summary>标记抄送已读（仅本人的未读行，影响 1 行返回 true；重复标记幂等返回 false）</summary>
    Task<bool> MarkCcReadAsync(long hisTaskId, long userId, CancellationToken ct = default);

    /// <summary>新增历史任务（办理留痕）</summary>
    Task AddHisTasksAsync(IReadOnlyList<FlowHisTask> hisTasks, CancellationToken ct = default);

    /// <summary>
    /// 实例最近一条"审批类"中间节点历史任务（退回时定位上一节点办理人）：
    /// 排除协作留痕（skip_type=NONE）与抄送留痕（flow_status=copy），并排除指定节点（通常是当前节点），
    /// 避免退回落点命中抄送/协作记录而退回自己。
    /// </summary>
    Task<FlowHisTask?> GetLatestBetweenHisTaskAsync(long instanceId, string? excludeNodeCode = null,
        CancellationToken ct = default);

    /// <summary>实例已办理过的中间节点编码（退回目标白名单：只能退回到办理过的节点）</summary>
    Task<IReadOnlySet<string>> GetVisitedNodeCodesAsync(long instanceId, CancellationToken ct = default);

    /// <summary>按主键加载历史任务（已办表单回显 execute/hisLoad）</summary>
    Task<FlowHisTask?> GetHisTaskAsync(long hisTaskId, CancellationToken ct = default);

    /// <summary>会签/票签场景下某任务已办理的历史记录（按任务 id 归集）</summary>
    Task<IReadOnlyList<FlowHisTask>> GetHisTasksByTaskAsync(long taskId, CancellationToken ct = default);

    /// <summary>
    /// 实例内晚于指定时间的审批类历史记录数（拿回前置校验）：
    /// 只统计 pass/back/auto_pass，排除协作留痕（NONE）与抄送，避免把抄送误判成"已被他人办理"。
    /// </summary>
    Task<long> CountApprovalHisTasksAfterAsync(long instanceId, long excludeHisTaskId, DateTime time,
        CancellationToken ct = default);

    /// <summary>移除指定办理人的待办权限（会签未达阈值时只记录当前人）</summary>
    Task<int> DeleteTaskUserAsync(long taskId, long userId, CancellationToken ct = default);

    /// <summary>新增业务扩展（业务编码/标题）</summary>
    Task AddBizExtAsync(FlowInstanceBizExt bizExt, CancellationToken ct = default);

    /// <summary>新增事件等待行（定时/消息捕获节点）</summary>
    Task AddEventWaitAsync(FlowEventWait wait, CancellationToken ct = default);

    /// <summary>加载等待行</summary>
    Task<FlowEventWait?> GetEventWaitAsync(long id, CancellationToken ct = default);

    /// <summary>到期（next_trigger_at &lt;= now）的定时等待行（TIMER_START/TIMER_CATCH/TIMER_BOUNDARY/TIMER_TASK，按触发时间升序）</summary>
    Task<IReadOnlyList<FlowEventWait>> GetDueEventWaitsAsync(DateTime now, int limit, CancellationToken ct = default);

    /// <summary>取消某定义下待触发的启动事件等待行（TIMER_START/MESSAGE_START；定义下架/挂起/删除时调用）</summary>
    Task<int> CancelStartWaitsAsync(long definitionId, CancellationToken ct = default);

    /// <summary>实例下的等待行</summary>
    Task<IReadOnlyList<FlowEventWait>> GetEventWaitsByInstanceAsync(long instanceId, CancellationToken ct = default);

    /// <summary>实例下的消息等待行（MESSAGE_CATCH/MESSAGE_BOUNDARY，按事件名匹配）</summary>
    Task<IReadOnlyList<FlowEventWait>> GetMessageWaitsAsync(long instanceId, string eventName,
        CancellationToken ct = default);

    /// <summary>按事件名匹配的消息启动等待行（MESSAGE_START，无实例，按定义升序）</summary>
    Task<IReadOnlyList<FlowEventWait>> GetMessageStartWaitsAsync(string eventName, CancellationToken ct = default);

    /// <summary>取消附属待办上的边界/超时等待行（待办关闭后边界事件与任务超时都不再生效）</summary>
    Task<int> CancelBoundaryWaitsAsync(IReadOnlyCollection<long> attachedTaskIds, CancellationToken ct = default);

    /// <summary>更新等待行（状态/触发时间/载荷/错误摘要）</summary>
    Task<bool> UpdateEventWaitAsync(FlowEventWait wait, CancellationToken ct = default);

    /// <summary>
    /// 抢占等待行（status ∈ WAITING/RETRY → RUNNING，写入 lock_owner/lock_until）：
    /// 影响 1 行即抢占成功，多实例同时扫描同一条到期行时只有一方能继续处理。
    /// </summary>
    Task<bool> TryLockEventWaitAsync(long eventWaitId, string lockOwner, DateTime lockUntil,
        CancellationToken ct = default);

    /// <summary>回收租约过期的 RUNNING 行（进程崩溃自愈），重置为 WAITING 并清理锁字段</summary>
    Task<int> ReleaseExpiredEventLocksAsync(DateTime now, CancellationToken ct = default);

    /// <summary>按状态统计等待行（扫描日志的堆积观测）</summary>
    Task<int> CountEventWaitsAsync(string status, CancellationToken ct = default);

    /// <summary>实例下指定节点的待办任务（事件唤醒时定位）</summary>
    Task<FlowTask?> GetTaskByNodeAsync(long instanceId, string nodeCode, CancellationToken ct = default);

}
