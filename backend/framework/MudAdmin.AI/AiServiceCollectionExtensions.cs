using System.Net;

using MudAdmin.AI.Caching;
using MudAdmin.AI.Chat;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Governance;
using MudAdmin.AI.Information;
using MudAdmin.AI.Memory;
using MudAdmin.AI.Orchestration;
using MudAdmin.AI.Recommendation;
using MudAdmin.AI.Retrieval;
using MudAdmin.AI.Runtime;
using MudAdmin.AI.Sandbox;
using MudAdmin.AI.Scheduling;
using MudAdmin.AI.Tools;
using MudAdmin.AI.Usage;
using MudAdmin.AI.Workflow;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Application.AI.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.AI.Middleware;

using MudAdmin.AI.Models;
using MudAdmin.AI.Quota;
namespace MudAdmin.AI;

/// <summary>
/// AI 适配器装配：模型清单/运行时、MCP 工具、Agent 会话与两个聊天端口。
/// </summary>
public static class AiServiceCollectionExtensions
{
    public static IServiceCollection AddMudAdminAi(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddMudAdminAiEmbedding(configuration);
        // 管理端连通性测试：复用同一 IChatClient 管道
        services.AddScoped<IAiModelProbe, AiModelProbe>();
        services.AddScoped<IAiToolService, AiToolService>();
        // 业务只读工具（部门树/用户搜索/字典项）：只依赖 Contracts 只读端口
        services.AddScoped<IAiBusinessToolService, AiBusinessToolService>();
        // 工具来源按优先级注册：注册顺序即裁剪/去重优先级
        services.AddScoped<IAiToolSource, BuiltinToolSource>();
        services.AddScoped<IAiToolSource, BusinessToolSource>();
        services.AddScoped<IAiToolSource, MemoryToolSource>();
        services.AddScoped<IAiToolSource, RemoteFileToolSource>();
        services.AddScoped<IAiToolSource, DocumentToolSource>();
        services.AddScoped<IAiToolSource, WorkflowToolSource>();
        services.AddScoped<IAiToolSource, SchedulingToolSource>();
        // Agentic 知识检索工具（retrieval:*）：只读、需授权；仅 agentic 模式且部署总闸开启时产出，位于业务源之后。
        // 五个工具各自持有依赖，来源只做门控与分发；注册顺序即产出顺序。
        services.AddScoped<IAiRetrievalTool, SearchKnowledgeRetrievalTool>();
        services.AddScoped<IAiRetrievalTool, ReadChunkRetrievalTool>();
        services.AddScoped<IAiRetrievalTool, ListDocumentsRetrievalTool>();
        services.AddScoped<IAiRetrievalTool, GrepChunksRetrievalTool>();
        services.AddScoped<IAiRetrievalTool, SearchMetadataRetrievalTool>();
        services.AddScoped<IAiToolSource, RetrievalToolSource>();
        // Agentic 结构/图谱导航工具（navigate_tree/graph_explore/traverse_ontology）：与检索源同口径，独立成源便于授权归类
        services.AddScoped<IAiToolSource, GraphToolSource>();
        // 联网信息工具（web_search/web_fetch）：授权页恒定登记占位，运行期仅 Enabled+Endpoint 时产出；
        // 出站策略判定与公网校验在 provider 内完成，与其余来源共用同一护栏/预算/审计链路。
        services.AddScoped<IAiToolSource, WebSearchToolSource>();
        // 只读 SQL 查询（query_sql）：授权页恒定登记占位；SELECT-only/凭证/SSRF 由服务侧强制。
        // IAiSqlQueryService 实现随 Persistence.FreeSql 的 AI 资产装配，未装配时调用返回不可用错误。
        services.AddScoped<IAiToolSource, SqlQueryToolSource>();
        // Web 搜索选项与 HTTP 通道：出站目标策略（Outbound:AiWebSearch）由 provider 运行期读取，
        // 此处只绑定搜索端点自身配置；禁用代理/自动跳转/自动 Cookie，避免内网探测与跨站携带凭据。
        services.AddOptions<AiWebSearchOptions>()
            .Bind(configuration.GetSection(AiWebSearchOptions.SectionName))
            .Validate(value => value.GetValidationError() is null,
                "Ai:WebSearch 配置无效，请检查 Enabled/Endpoint/MaxResults/TimeoutSeconds")
            .ValidateOnStart();
        services.AddScoped<IAiWebSearchProvider, HttpAiWebSearchProvider>();
        // 代码沙箱：默认关闭；local provider 仅进程隔离，生产必须切换 docker/remote。
        services.AddOptions<AiSandboxOptions>()
            .Bind(configuration.GetSection(AiSandboxOptions.SectionName))
            .Validate(value => value.GetValidationError() is null,
                "Ai:Sandbox 配置无效，请检查 Enabled/Provider/MaxConcurrent/TimeoutSeconds")
            .ValidateOnStart();
        services.TryAddSingleton<LocalCodeExecutionSandbox>();
        services.TryAddSingleton<ICodeExecutionSandbox>(
            provider => provider.GetRequiredService<LocalCodeExecutionSandbox>());
        services.AddScoped<IAiToolSource, SandboxToolSource>();
        services.AddScoped<IAiToolSource, SubAgentToolSource>();
        services.AddScoped<IAiToolSource, SkillToolSource>();
        // 技能资源读取：恒定登记（不依赖有无启用技能，保证授权页可授权），运行期按 skill:read-resource + 技能授权键双重校验
        services.AddScoped<IAiToolSource, SkillResourceToolSource>();
        services.AddScoped<IAiToolSource, McpToolSource>();
        // 工具目录：唯一合并、授权过滤与预算裁剪点（编排/运行时信息/授权页共用）
        services.AddScoped<AiToolCatalog>();
        services.AddScoped<IAiToolCatalog>(provider => provider.GetRequiredService<AiToolCatalog>());
        // 对话附件装载：读原文 + 归属校验 + 文本抽取（依赖 Documents 抽取端口）
        services.AddScoped<IAiAttachmentContentLoader, AiAttachmentContentLoader>();
        // 外部 MCP 工具：Singleton 持有逐服务缓存，每次发现时创建作用域读取数据库服务目录
        services.AddSingleton<IMcpClientToolSource, McpClientToolSource>();
        // 覆盖 UnavailableMcpServerProbe，RemoveAll 保证单一有效描述符
        services.RemoveAll<IMcpServerProbe>();
        services.AddScoped<IMcpServerProbe, McpServerProbe>();
        // 内容掩码：默认直通；Web 宿主在 AddMudAdminSensitiveTerms 中覆盖为真实实现
        services.TryAddSingleton<IAiContentMasker>(NoOpAiContentMasker.Instance);
        // 平台槽位提示词：60s 进程内缓存 + 部署熔断（Ai:PromptSlots:Enabled），4 处内部 LLM 指令取值，缺失/异常回退内置常量
        services.AddSingleton<AiPromptSlotCache>();
        services.AddScoped<IAiPromptSlotProvider, AiPromptSlotProvider>();
        // 上下文摘要器：内部调用，不走配额、不写用量
        services.AddScoped<IAiContextSummarizer, AiContextSummarizer>();
        // 记忆：向量生成/召回/工具（Ai:Memory:Enabled 开关，失败降级为空）；覆盖应用层 Null 占位
        services.RemoveAll<IAiMemoryEmbeddingProvider>();
        services.AddScoped<IAiMemoryEmbeddingProvider, AiMemoryEmbeddingProvider>();
        services.AddScoped<IAiAgentMemoryRetriever, AiAgentMemoryRetriever>();
        services.AddScoped<AiMemoryToolService>();
        // 记忆向量双通道（Ai:Memory:VectorEnabled）：写库后异步同步外部集合，未装配 IAiMemoryVectorStore 时静默跳过。
        // Scoped 占位改为 Singleton 实现：同步器经 IScopedPortResolver 按次取作用域服务，避免运行期才暴露作用域依赖
        services.Replace(ServiceDescriptor.Singleton<IAiMemoryVectorSync, AiMemoryVectorSynchronizer>());
        // 上下文用量：复用会话裁剪口径与 tokenizer
        services.RemoveAll<IAiContextUsageProvider>();
        services.AddScoped<IAiContextUsageProvider, AiContextUsageProvider>();
        // token 计数：触发判定与历史裁剪共用同一口径
        services.AddSingleton<IAiTokenCounter, AiTokenCounter>();
        // 推荐问题：独立超时，不写用量、不占配额
        services.AddScoped<IAiQuestionRecommender, AiQuestionRecommender>();
        // 远程文件解析：白名单 + IDocumentTextExtractor，不落库
        services.AddScoped<IAiRemoteFileParser, AiRemoteFileParser>();
        // 系统文档只读工具：薄封装 IAiDocumentReader，模块缺失时 Available=false 不登记；单轮预算由编排层按尝试传入
        services.AddScoped<AiDocumentToolService>();
        // 自动运行轮次预算：顶层请求初始化一次，逐尝试/子智能体共享
        services.AddScoped<AiAutoRunBudget>();
        // 工作流只读工具：薄封装 IWorkflowAiToolFacade，模块未装配时端口不可解析、不登记
        services.AddScoped<WorkflowAiToolService>();
        // 调度中心工具（A/B/C）：薄封装 ISchedulingAiToolFacade，调度适配器未装配时不登记
        services.AddScoped<SchedulingAiToolService>();
        // 多轮查询改写：内部调用，只替换检索问题不进 prompt，失败降级为原问题
        services.AddScoped<IQueryCondenser, LlmQueryCondenser>();
        // Multi-Query 扩展：默认关闭，失败降级为单查询
        services.AddScoped<IQueryExpander, LlmQueryExpander>();
        // 知识模块查询增强端口：复用上一行的指令与解析、不复制 prompt；仅 Web 端（预览）需要，执行端不注册
        services.AddScoped<IAiKnowledgeQueryExpander, KnowledgeQueryExpander>();
        // 答案 Claim Filter：默认关闭，库级门禁由知识模块注册 IAiKnowledgeClaimFilterScope
        services.AddScoped<IAiClaimFilter, AiClaimFilter>();
        // 候选相关性判定头：Web 与执行端共用同一装配（知识模块恒注册检索管线，执行端容器校验同样要求可解析）。
        services.AddMudAdminAiDecisionHead(configuration);
        // 对话编排阶段：依赖单向（引擎 → 计划器 → 准备阶段），全部 Scoped
        services.AddScoped<AiTurnRequestGuard>();
        services.AddScoped<AiAgentTurnResolver>();
        services.AddScoped<AiAttachmentTurnPreparer>();
        services.AddScoped<AiKnowledgeAugmenter>();
        services.AddScoped<AiMemoryAugmenter>();
        services.AddScoped<AiHistoryAssembler>();
        // 对话中间件与工具贡献者：顺序由各自 Order 决定（注册顺序只影响同序号稳定性），
        // 管道本身无状态，轮级可变字段全部留在每次尝试新建的 AiTurnAttemptScope。
        services.AddScoped<AiMiddlewarePipeline>();
        services.AddScoped<IAiTurnMiddleware, TelemetryMiddleware>();
        services.AddScoped<IAiTurnMiddleware, ToolGuardMiddleware>();
        services.AddScoped<IAiTurnMiddleware, ApprovalMiddleware>();
        services.AddScoped<IAiTurnMiddleware, ReductionMiddleware>();
        services.AddScoped<IAiTurnMiddleware, SkillMiddleware>();
        services.AddScoped<IAiTurnMiddleware, SubAgentMiddleware>();
        services.AddScoped<IToolContributor,
            DynamicToolSearchMiddleware>();
        services.AddScoped<IAiTurnMiddleware,
            SummarizationMiddleware>();
        // 编译证据探测数据源：取首个可用实现，避免构建器直接依赖两类实现集合（与构建器同为作用域）
        services.AddScoped<AiTurnProbeSources>(sp => new AiTurnProbeSources(
            sp.GetServices<IKnowledgeRetriever>().FirstOrDefault(),
            sp.GetServices<IAiKnowledgeClaimReader>().FirstOrDefault()));
        services.AddScoped<AiTurnToolsetBuilder>();
        services.AddScoped<AiTurnPlanner>();
        services.AddScoped<IAiTurnPlanner>(provider => provider.GetRequiredService<AiTurnPlanner>());
        services.AddScoped<AiChatTurnRecorder>();
        services.AddScoped<IAiTurnRecorder>(provider => provider.GetRequiredService<AiChatTurnRecorder>());
        services.AddScoped<AiAgentFactory>();
        services.AddScoped<AiModelTurnRunner>();
        services.AddScoped<IAiModelTurnRunner>(provider => provider.GetRequiredService<AiModelTurnRunner>());
        services.AddScoped<AiModelFallbackResolver>();
        services.AddScoped<AiQuotaLedger>();
        services.AddScoped<IAiQuotaLedger>(provider => provider.GetRequiredService<AiQuotaLedger>());
        services.AddScoped<AiChatUsageWriter>();
        services.AddScoped<IAiChatUsageWriter>(provider => provider.GetRequiredService<AiChatUsageWriter>());
        services.AddScoped<AiResponseFinalizer>();
        services.AddScoped<IAiResponseFinalizer>(provider => provider.GetRequiredService<AiResponseFinalizer>());
        // 终答编排器：掩码/引用/推荐/合成/落库/用量/回复构造的单一收口，引擎只做流程编排
        services.AddScoped<AiTurnAnswerSequencer>();
        // Push 边界协调：句柄绑定、纠偏消费、immediate 取消链接与收尾归位
        services.AddScoped<AiTurnPushCoordinator>();
        // 流式轮次泵：事件循环、分级停止、尾帧合成与落库收口
        services.AddScoped<AiTurnStreamPump>();
        services.AddScoped<AiTurnEngine>();
        // Push 运行态运行时：对话准备链按门控登记，引擎在安全边界消费信号，收尾归 idle。
        // 具体类注册 + 接口转发同处一组，避免两处生命周期不一致（Runtime 持有内存句柄字典）。
        services.AddScoped<AiPushTurnRuntime>();
        services.AddScoped<IAiPushTurnController>(provider => provider.GetRequiredService<AiPushTurnRuntime>());
        // 交互对话运行态注册表：进程内单例（纯内存、不落库；多实例演进见 docs/PRD 风险 R-1）。
        // 长任务/自动运行仍走上面的 DB 权威运行时，两者不互转；此处只服务交互 SSE 的停止/追加/查询。
        services.AddSingleton<AiPushChatRunRegistry>();
        services.AddSingleton<IAiChatRunController>(
            provider => provider.GetRequiredService<AiPushChatRunRegistry>());
        // 子智能体即工具：由引擎实现 IAiSubAgentInvoker 随请求传入，不经容器；同一会话实现同时暴露非流式与流式端口（共享历史与配额）
        services.AddScoped<AiChatTurnService>();
        services.AddScoped<IAiChatClient>(provider => provider.GetRequiredService<AiChatTurnService>());
        services.AddScoped<IAiChatStreamClient>(provider => provider.GetRequiredService<AiChatTurnService>());
        services.AddScoped<IAiRuntimeInfoProvider, AiRuntimeInfoProvider>();
        // 工作流表单生成（设计器「AI 生成」）：复用对话端口，只产出 JSON 文本
        services.RemoveAll<IFormSchemaGenerator>();
        services.AddScoped<IFormSchemaGenerator, WorkflowFormSchemaGenerator>();

        // 编排节点端口适配器：复用既有模型调用/工具目录/配额/脱敏底座，避免在模块内重建第二套围栏。
        // AiOrchestration 模块装配后用 Replace 覆盖 IAiOrchestrationRunner，占位实现仅保证端口可解析。
        services.AddScoped<AiNodeToolsetBuilder>();
        services.AddScoped<IAiNodeModelInvoker, AiNodeModelInvokerAdapter>();
        services.AddScoped<IAiNodeAgentRunner, AiNodeAgentRunnerAdapter>();
        services.AddScoped<IAiToolInvoker, AiToolInvokerAdapter>();
        services.AddScoped<IAiNodeQuotaPort, AiNodeQuotaPortAdapter>();
        services.AddScoped<IAiNodeContentMaskPort, AiNodeContentMaskPortAdapter>();
        // graph 分流装配：先解析发布快照并构造端口，模块只消费契约（非 graph 返回 null）
        services.AddScoped<IAiOrchestrationRunContextProvider, AiOrchestrationRunContextProvider>();
        services.TryAddScoped<IAiOrchestrationRunner, UnavailableAiOrchestrationRunner>();

        // 评测执行适配：必须在 AiOrchestration 模块的 TryAdd 兜底之后注册，
        // 后注册覆盖 UnavailableAiEvalExecutionPort；端口/冻结语义与对话分流共用同一套适配器。
        services.AddScoped<IAiEvalExecutionPort, AiEvalExecutionAdapter>();

        return services;
    }

    /// <summary>
    /// 执行端最小检索装配：只注册 Embedding 与 Rerank，不注册聊天、MCP 或工具目录。
    /// <para>配额预留必须在此注册：索引期抽取跑在 JobWorker，缺注册会让这些 LLM 调用逃过配额。</para>
    /// </summary>
    public static IServiceCollection AddMudAdminAiEmbedding(this IServiceCollection services, IConfiguration configuration)
    {
        // 作用域端口解析：模型清单/额度解析等单例按次取 Scoped 端口，仅装配嵌入的执行端也经此入口
        services.AddSingleton<IScopedPortResolver, ServiceScopePortResolver>();
        services.Configure<AiOptions>(configuration.GetSection(AiOptions.SectionName));
        // 模型级客户端工厂：索引期分块增强与 Embedding 共用，执行端也必须可解析
        services.AddSingleton<IAiChatClientProvider, OpenAiChatClientProvider>();
        // 模型清单：Singleton 快照跨请求复用 + 端口转发；Vision 档索引按库级模型键解析视觉模型，执行端同样需要
        services.TryAddSingleton<AiModelRegistry>();
        // 必须 Replace 而非 TryAdd：组合根先注册 NullAiModelRegistry 占位，TryAdd 会因已存在直接返回，
        // 导致 Web 仍解析空实现（/ai/config 恒 enabled=false，对话直接拒绝）。
        services.Replace(ServiceDescriptor.Singleton<IAiModelRegistry>(
            provider => provider.GetRequiredService<AiModelRegistry>()));
        services.AddScoped<IEmbeddingClient, OpenAiEmbeddingClient>();
        // 配额原子预留：次数与 token 双维 Redis Lua 预扣/归还（依赖 IAtomicScript/IAiUsageStore）
        services.AddScoped<IAiQuotaReserver, AiQuotaReserver>();
        // 额度解析（用户直配 > 组织/授权取严 > 全局默认 > 模型默认）：Singleton 快照，与模型清单同口径失效。
        // 必须 Replace 而非 TryAdd：组合根先注册 NullAiQuotaResolver 占位，TryAdd 会让真实额度解析被空实现覆盖。
        services.Replace(ServiceDescriptor.Singleton<AiQuotaResolver, AiQuotaResolver>());
        services.Replace(ServiceDescriptor.Singleton<IAiQuotaResolver>(
            provider => provider.GetRequiredService<AiQuotaResolver>()));
        // 非对话模型调用成本归因：索引/检索共用，写失败只告警
        services.AddScoped<IAiUsageRecorder, AiUsageRecorder>();
        // 索引期关键词/问题增强：只依赖默认 Chat 模型，不占对话配额，失败降级为空
        services.AddScoped<IAiKnowledgeChunkEnhancer, ChunkEnhancer>();
        // 索引期文档元数据抽取：按库级 schema 调默认 Chat 模型，失败留空并注记
        services.AddScoped<IAiMetadataExtractor, MetadataExtractor>();
        // Wiki 摘要编译端口：结构树节点摘要/关键词的唯一产出入口；必须在执行端最小装配注册，保证 JobWorker 可解析
        services.AddScoped<IAiKnowledgeWikiSummarizer, KnowledgeWikiSummarizer>();
        // 图谱实体关系抽取与本体断言抽取：同样跑在执行端编译链路，必须在此注册；未装配时 Core 按 graph_skipped 降级
        services.AddScoped<IAiKnowledgeEntityRelationExtractor, KnowledgeGraphEntityRelationExtractor>();
        services.AddScoped<IAiKnowledgeOntologyExtractor, KnowledgeOntologyExtractor>();
        // Claim 抽取与图谱语义合并裁决：跑在执行端编译链路，必须在最小装配注册
        services.AddScoped<IAiKnowledgeClaimExtractor, KnowledgeClaimExtractor>();
        services.AddScoped<IAiKnowledgeGraphMergeJudge, KnowledgeGraphMergeJudge>();
        // PDF 页面视觉转录：对话附件兜底与 Vision 档索引共用，索引跑在执行端必须在此注册
        services.AddScoped<IPdfPageVisionTranscriber, PdfPageVisionTranscriber>();
        // 索引期视觉转录：库级模型解析 + 视觉能力校验（不占对话配额），页面串流复用上面的转录器
        services.AddScoped<IAiKnowledgeVisionTranscriber, KnowledgeVisionTranscriber>();
        // 区域语义描述：纯图形/空表区域靠它才能进索引；抽取器按 Ai:Rag:RegionDescriptionEnabled 调用，
        // 必须在此注册，否则开启开关后索引链路端口解析失败
        services.AddScoped<IDocumentRegionDescriber, DocumentRegionDescriber>();
        // Embedding 缓存：索引侧与检索侧共用；读写失败按未命中/告警处理不阻断主链路，未注册 ICacheStore 时退化为无缓存
        services.AddScoped<IEmbeddingCache, DistributedEmbeddingCache>();
        // 知识检索结果重排（远程 Rerank 模型）：未配置或失败时降级为原顺序
        services.AddScoped<OpenAiRerankClient>();
        services.AddScoped<IRerankClient>(provider => provider.GetRequiredService<OpenAiRerankClient>());
        return services;
    }

    /// <summary>
    /// 候选相关性判定头装配：local/remote/off 由唯一装配点按 <c>Ai:Rag:Judge:Head</c> 选路。
    /// <para>
    /// local 复用 DecisionJudge 内部契约（intent/KeepTopN/side/批降级/熔断按模型键）；
    /// remote 经 OutboundPolicyGuard 出站、失败整批降级保留；off 零调用、零用量、全量保留。
    /// </para>
    /// <para>
    /// Web 与执行端都必须调用：知识模块恒注册检索管线，执行端构建期容器校验同样要求
    /// <see cref="IDecisionHead"/> 可解析，漏装会让宿主启动即失败。
    /// </para>
    /// </summary>
    public static IServiceCollection AddMudAdminAiDecisionHead(this IServiceCollection services,
        IConfiguration configuration)
    {
        services.TryAddSingleton<MudAdmin.AI.Retrieval.AiJudgeCircuitBreakerRegistry>();
        services.AddScoped<IDecisionJudge, DecisionJudge>();
        services.AddOptions<AiRagJudgeHeadOptions>()
            .Bind(configuration.GetSection("Ai:Rag:Judge:Head"))
            .Validate(value => value.GetValidationError() is null,
                "Ai:Rag:Judge:Head 配置无效，请检查 Mode/Endpoint/TimeoutMs/ApiKeySecretRef")
            .ValidateOnStart();
        services.AddScoped<LocalDecisionHead>();
        services.AddScoped<NullDecisionHead>();
        services.AddScoped<RemoteDecisionHead>();
        services.AddScoped<IDecisionHead>(provider =>
            DecisionHeadRouting.Resolve(provider,
                provider.GetRequiredService<IOptionsMonitor<AiRagJudgeHeadOptions>>().CurrentValue.Mode));
        return services;
    }

    /// <summary>
    /// 模型清单跨实例失效订阅（ai:model:changed，Redis 不可用时只告警并退化为快照 TTL 收敛）。仅 Web 宿主需要。
    /// </summary>
    public static IServiceCollection AddMudAdminAiModelInvalidation(this IServiceCollection services)
    {
        services.AddSingleton<AiModelInvalidationService>();
        services.AddHostedService(sp => sp.GetRequiredService<AiModelInvalidationService>());
        services.AddSingleton<IConnectionSwappedHandler>(sp => sp.GetRequiredService<AiModelInvalidationService>());
        return services;
    }

    /// <summary>
    /// 额度配置跨实例失效订阅（ai:quota:changed，Redis 不可用时只告警并退化为快照 TTL 收敛）。仅 Web 宿主需要。
    /// </summary>
    public static IServiceCollection AddMudAdminAiQuotaInvalidation(this IServiceCollection services)
    {
        services.AddSingleton<AiQuotaInvalidationService>();
        services.AddHostedService(sp => sp.GetRequiredService<AiQuotaInvalidationService>());
        services.AddSingleton<IConnectionSwappedHandler>(sp => sp.GetRequiredService<AiQuotaInvalidationService>());
        return services;
    }
}

/// <summary>
/// 判定头唯一选路（组合根内，避免服务定位令牌散落到生产代码）：
/// 按 <c>Ai:Rag:Judge:Head:Mode</c> 返回 local/remote/off 实现；未知/空值归一为 local。
/// </summary>
internal static class DecisionHeadRouting
{
    public static IDecisionHead Resolve(IServiceProvider provider, string? mode)
    {
        var normalized = AiDecisionHeadModes.NormalizeMode(mode);
        return normalized switch
        {
            AiDecisionHeadModes.Remote => provider.GetRequiredService<RemoteDecisionHead>(),
            AiDecisionHeadModes.Off => provider.GetRequiredService<NullDecisionHead>(),
            _ => provider.GetRequiredService<LocalDecisionHead>()
        };
    }
}
