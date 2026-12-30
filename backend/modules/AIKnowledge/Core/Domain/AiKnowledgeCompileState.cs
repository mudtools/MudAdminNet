using MudAdmin.Api.Contracts.AI;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>
/// 文档编译任务行：单表承载「入队意图 + 执行租约 + 最近生效产物」事实。
/// 乐观锁（Version）与 <see cref="RunToken"/> 双 fencing：Version 保护整行 CAS，
/// RunToken 保证只有当前租约持有者能推进状态与替换产物。
/// </summary>
public sealed class AiKnowledgeCompileState : ConcurrencyEntity
{
    /// <summary>digest 列宽；与 <c>ai_knowledge_compile_state.artifact_digest</c> 对齐。</summary>
    public const int MaxDigestLength = 64;

    /// <summary>阶段列宽；与 <c>stage</c> 对齐。</summary>
    public const int MaxStageLength = 16;

    /// <summary>错误码列宽；与 <c>error_code</c> 对齐。</summary>
    public const int MaxErrorCodeLength = 48;

    /// <summary>执行令牌列宽；与 <c>run_token</c> 对齐。</summary>
    public const int MaxRunTokenLength = 32;

    /// <summary>租约持有者列宽；与 <c>lease_owner</c> 对齐。</summary>
    public const int MaxLeaseOwnerLength = 64;

    /// <summary>错误信息列宽；与 <c>error_message</c> 对齐。</summary>
    public const int MaxErrorMessageLength = 1_024;

    /// <summary>产物计数 JSON 列宽；与 <c>artifact_counts_json</c> 对齐。</summary>
    public const int MaxArtifactCountsLength = 512;

    /// <summary>手动重编优先级；高于索引自动入队，保证人工动作先被领取。</summary>
    public const int ManualPriority = 10;

    /// <summary>索引完成自动入队与周期对账优先级。</summary>
    public const int AutomaticPriority = 0;

    /// <summary>编译阶段：结构树。</summary>
    public const string StageTree = "tree";

    /// <summary>编译阶段：页索引。</summary>
    public const string StagePageIndex = "page_index";

    /// <summary>编译阶段：Wiki 摘要。</summary>
    public const string StageWiki = "wiki";

    /// <summary>编译阶段：Claim 原子事实抽取。</summary>
    public const string StageClaims = "claims";

    /// <summary>编译阶段：图谱实体/关系抽取。</summary>
    public const string StageGraph = "graph";

    /// <summary>编译阶段：本体断言抽取。</summary>
    public const string StageOntology = "ontology";

    /// <summary>编译阶段：RAPTOR 语义树（P2 变体预留）。</summary>
    public const string StageRaptor = "raptor";

    /// <summary>编译状态行主键。</summary>
    public long Id { get; set; }

    /// <summary>所属知识库主键（创建后不可变）。</summary>
    public long KnowledgeId { get; set; }

    /// <summary>所属文档主键（创建后不可变）。</summary>
    public long DocumentId { get; set; }

    /// <summary>目标调度状态（见 <see cref="AiKnowledgeCompileStatus"/>）。</summary>
    public string Status { get; set; } = AiKnowledgeCompileStatus.Pending;

    /// <summary>当前/最近一次执行阶段。</summary>
    public string? Stage { get; set; }

    /// <summary>当前已落库产物的编译 digest。</summary>
    public string? ArtifactDigest { get; set; }

    /// <summary>最新入队意图序号，原子递增。</summary>
    public long RequestedSeq { get; set; }

    /// <summary>本次执行开始时的 <see cref="RequestedSeq"/> 快照。</summary>
    public long StartedRunSeq { get; set; }

    /// <summary>最近一次成功落库产物对应的 <see cref="RequestedSeq"/>。</summary>
    public long CompletedSeq { get; set; }

    /// <summary>排队侧是否要求 force（抢占时拷入 <see cref="RunningForce"/> 后清零）。</summary>
    public bool RequestedForce { get; set; }

    /// <summary>当前执行租约的 force 快照。</summary>
    public bool RunningForce { get; set; }

    /// <summary>调度优先级（手动 10 / 自动 0）。</summary>
    public int Priority { get; set; }

    /// <summary>请求目标索引代次。</summary>
    public int TargetIndexGeneration { get; set; }

    /// <summary>已生效产物的索引代次。</summary>
    public int ArtifactIndexGeneration { get; set; }

    /// <summary>本次执行唯一 fencing 令牌（Guid "N"）。</summary>
    public string? RunToken { get; set; }

    /// <summary>抢占实例标识。</summary>
    public string? LeaseOwner { get; set; }

    /// <summary>租约到期 UTC 时间。</summary>
    public DateTime? LeaseUntil { get; set; }

    /// <summary>最近心跳 UTC 时间。</summary>
    public DateTime? HeartbeatAtUtc { get; set; }

    /// <summary>下次允许被领取的 UTC 时间；立即领取写当前时间或 null。</summary>
    public DateTime? NextRetryAtUtc { get; set; }

    /// <summary>本轮目标已执行尝试次数。</summary>
    public int AttemptCount { get; set; }

    /// <summary>失败分类（闭合集合）。</summary>
    public string? ErrorCode { get; set; }

    /// <summary>失败原因（展示截断文本）。</summary>
    public string? ErrorMessage { get; set; }

    /// <summary>产物计数 JSON。</summary>
    public string? ArtifactCountsJson { get; set; }

    /// <summary>编译开始时间（UTC）。</summary>
    public DateTime? StartedAtUtc { get; set; }

    /// <summary>编译结束时间（UTC）。</summary>
    public DateTime? FinishedAtUtc { get; set; }

    /// <summary>新建编译状态行。</summary>
    public static AiKnowledgeCompileState Create(long knowledgeId, long documentId)
        => new()
        {
            KnowledgeId = knowledgeId,
            DocumentId = documentId,
            Status = AiKnowledgeCompileStatus.Pending,
            Version = 1
        };

    /// <summary>
    /// 登记新的入队意图：<see cref="RequestedSeq"/> 原子 +1，合并 force 与优先级，清理上次失败展示。
    /// 正在执行且租约有效时保持 compiling（只追加后续目标）；否则回到 pending 并释放旧租约字段。
    /// </summary>
    public void RequestNext(int targetIndexGeneration, bool force, int priority, DateTime nowUtc,
        bool keepActiveLease)
    {
        RequestedSeq++;
        RequestedForce |= force;
        Priority = Math.Max(Priority, priority);
        TargetIndexGeneration = Math.Max(TargetIndexGeneration, targetIndexGeneration);
        AttemptCount = 0;
        NextRetryAtUtc = nowUtc;
        ErrorCode = null;
        ErrorMessage = null;

        if (keepActiveLease && Status == AiKnowledgeCompileStatus.Compiling)
        {
            return;
        }

        Status = AiKnowledgeCompileStatus.Pending;
        ClearLease();
    }

    /// <summary>抢占成功：写入新租约、消费排队侧 force，并记录本次执行快照。</summary>
    public void MarkClaimed(string runToken, string leaseOwner, DateTime leaseUntil, DateTime nowUtc)
    {
        Status = AiKnowledgeCompileStatus.Compiling;
        RunToken = Normalize(runToken, MaxRunTokenLength) ?? "";
        LeaseOwner = Normalize(leaseOwner, MaxLeaseOwnerLength);
        LeaseUntil = leaseUntil;
        HeartbeatAtUtc = nowUtc;
        StartedRunSeq = RequestedSeq;
        RunningForce = RequestedForce;
        RequestedForce = false;
        AttemptCount++;
        StartedAtUtc = nowUtc;
        FinishedAtUtc = null;
        Stage = null;
    }

    /// <summary>心跳续租。</summary>
    public void MarkRenewed(DateTime leaseUntil, DateTime nowUtc)
    {
        LeaseUntil = leaseUntil;
        HeartbeatAtUtc = nowUtc;
    }

    /// <summary>写入产物并收口状态：<paramref name="nextStatus"/> 由调用方按目标序号判定。</summary>
    public void MarkCompleted(string? artifactDigest, int artifactIndexGeneration, long completedSeq,
        string nextStatus, AiKnowledgeCompileArtifactCounts counts, DateTime finishedAtUtc)
    {
        Status = nextStatus;
        ArtifactDigest = Normalize(artifactDigest, MaxDigestLength);
        ArtifactIndexGeneration = artifactIndexGeneration;
        CompletedSeq = completedSeq;
        ArtifactCountsJson = SerializeCounts(counts);
        Stage = null;
        ErrorCode = null;
        ErrorMessage = null;
        FinishedAtUtc = finishedAtUtc;
        ClearLease();
    }

    /// <summary>可重试失败：回到 pending 并写退避时间；不可重试/达到上限落 failed。</summary>
    public void MarkFailed(string errorCode, string? message, string nextStatus, DateTime? nextRetryAtUtc,
        DateTime finishedAtUtc)
    {
        Status = nextStatus;
        ErrorCode = Normalize(errorCode, MaxErrorCodeLength);
        ErrorMessage = Normalize(message, MaxErrorMessageLength);
        NextRetryAtUtc = nextStatus == AiKnowledgeCompileStatus.Pending ? nextRetryAtUtc : null;
        if (nextStatus == AiKnowledgeCompileStatus.Failed)
        {
            FinishedAtUtc = finishedAtUtc;
        }
        ClearLease();
    }

    /// <summary>置为跳过并保留降级分类；错误码与原因一并写入状态行。</summary>
    public void MarkSkipped(string errorCode, string? reason)
    {
        Status = AiKnowledgeCompileStatus.Skipped;
        ErrorCode = Normalize(errorCode, MaxErrorCodeLength);
        ErrorMessage = Normalize(reason, MaxErrorMessageLength);
        FinishedAtUtc = null;
        ClearLease();
    }

    /// <summary>停机取消释放租约：回到 pending、立即可取，不增加退避也不消耗尝试次数。</summary>
    public void MarkReleasedPending(DateTime nowUtc)
    {
        Status = AiKnowledgeCompileStatus.Pending;
        NextRetryAtUtc = nowUtc;
        ClearLease();
    }

    /// <summary>短暂延迟重试：文档正在重索引时退回 pending，保留尝试计数与已有产物事实。</summary>
    public void MarkDeferred(DateTime nextRetryAtUtc)
    {
        Status = AiKnowledgeCompileStatus.Pending;
        NextRetryAtUtc = nextRetryAtUtc;
        Stage = null;
        ClearLease();
    }

    /// <summary>代次已被刷新：把本任务目标切到新代次并释放当前租约，下一轮按新代次执行。</summary>
    public void SupersedeTarget(int targetIndexGeneration, DateTime nowUtc)
    {
        TargetIndexGeneration = Math.Max(TargetIndexGeneration, targetIndexGeneration);
        Status = AiKnowledgeCompileStatus.Pending;
        NextRetryAtUtc = nowUtc;
        ErrorCode = null;
        ErrorMessage = null;
        ClearLease();
    }

    /// <summary>是否存在已落库的编译产物。</summary>
    public bool HasArtifact => !string.IsNullOrWhiteSpace(ArtifactDigest) && CompletedSeq > 0;

    /// <summary>当前目标代次是否已编译就绪（产物存在、序号追平且代次一致）。</summary>
    public bool IsTargetReady(int documentIndexGeneration)
        => Status == AiKnowledgeCompileStatus.Ready
           && CompletedSeq == RequestedSeq
           && ArtifactIndexGeneration == documentIndexGeneration
           && ArtifactIndexGeneration == TargetIndexGeneration;

    /// <summary>解析产物计数；空或非法返回零计数。</summary>
    public AiKnowledgeCompileArtifactCounts GetArtifactCounts()
    {
        if (string.IsNullOrWhiteSpace(ArtifactCountsJson))
        {
            return new AiKnowledgeCompileArtifactCounts(0, 0, 0);
        }

        try
        {
            var parsed = System.Text.Json.JsonSerializer.Deserialize<CountRow>(ArtifactCountsJson, JsonDefaults.Storage);
            return new AiKnowledgeCompileArtifactCounts(
                parsed?.StructureNodes ?? 0, parsed?.PageIndexRows ?? 0, parsed?.WikiEntries ?? 0,
                parsed?.GraphEntities ?? 0, parsed?.GraphRelations ?? 0, parsed?.OntologyAssertions ?? 0,
                parsed?.GraphSkipped ?? false, parsed?.OntologySkipped ?? false, parsed?.Claims ?? 0,
                parsed?.SemanticTreeNodes ?? 0);
        }
        catch (System.Text.Json.JsonException)
        {
            return new AiKnowledgeCompileArtifactCounts(0, 0, 0);
        }
    }

    private void ClearLease()
    {
        RunToken = null;
        LeaseOwner = null;
        LeaseUntil = null;
        HeartbeatAtUtc = null;
    }

    private static string? SerializeCounts(AiKnowledgeCompileArtifactCounts counts)
        => System.Text.Json.JsonSerializer.Serialize(new CountRow(counts.StructureNodes, counts.PageIndexRows,
            counts.WikiEntries, counts.GraphEntities, counts.GraphRelations, counts.OntologyAssertions,
            counts.GraphSkipped, counts.OntologySkipped, counts.Claims, counts.SemanticTreeNodes),
            JsonDefaults.Storage);

    private static string? Normalize(string? value, int maxLength)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim() is { Length: > 0 } trimmed
            ? trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength]
            : null;

    /// <summary>产物计数的私有序列化行；非持久化领域类型，不参与实体映射。</summary>
    [NonPersistentDomainType]
    private sealed record CountRow(
        int StructureNodes,
        int PageIndexRows,
        int WikiEntries,
        int GraphEntities = 0,
        int GraphRelations = 0,
        int OntologyAssertions = 0,
        bool GraphSkipped = false,
        bool OntologySkipped = false,
        int Claims = 0,
        int SemanticTreeNodes = 0);
}
