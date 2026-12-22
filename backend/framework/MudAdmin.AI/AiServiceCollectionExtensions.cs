using MudAdmin.AI.Caching;
using MudAdmin.AI.Chat;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Governance;
using MudAdmin.AI.Memory;
using MudAdmin.AI.Recommendation;
using MudAdmin.AI.Retrieval;
using MudAdmin.AI.Scheduling;
using MudAdmin.AI.Tools;
using MudAdmin.AI.Usage;
using MudAdmin.AI.Workflow;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;

namespace MudAdmin.AI;

/// <summary>
/// AI 适配器装配：模型清单/运行时、MCP 工具、Agent 会话与两个聊天端口。
/// </summary>
public static class AiServiceCollectionExtensions
{
    public static IServiceCollection AddMudAdminAi(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddMudAdminAiEmbedding(configuration);
        // 跨实例失效订阅只由 Web 宿主挂载（AddMudAdminAiModelInvalidation）：
        // 执行端不处理 AI 会话，不必为 ai:model:changed 维持无谓的 Redis 订阅
        // 管理端连通性测试（复用同一 IChatClient 管道）
        services.AddScoped<IAiModelProbe, AiModelProbe>();
        // 用量/偏好（sys_ai_usage / sys_ai_user_pref）的实现随 Persistence.FreeSql，由组合根统一注册
        services.AddScoped<IAiToolService, AiToolService>();
        // 业务只读工具（部门树/用户搜索/字典项）：只依赖 Contracts 只读端口
        services.AddScoped<IAiBusinessToolService, AiBusinessToolService>();
        // 工具来源按优先级注册：注册顺序即裁剪顺序，目录据此合并去重。
        // 内置 → 业务 → 记忆 → 远程文件 → 文档 → 工作流 → 调度 → 子智能体 → 技能 → MCP。
        services.AddScoped<IAiToolSource, BuiltinToolSource>();
        services.AddScoped<IAiToolSource, BusinessToolSource>();
        services.AddScoped<IAiToolSource, MemoryToolSource>();
        services.AddScoped<IAiToolSource, RemoteFileToolSource>();
        services.AddScoped<IAiToolSource, DocumentToolSource>();
        services.AddScoped<IAiToolSource, WorkflowToolSource>();
        services.AddScoped<IAiToolSource, SchedulingToolSource>();
        // Agentic 知识检索工具（retrieval:*）：只读、需授权；仅 agentic 模式 + 部署总闸开启时产出。
        // 注册顺序即目录去重优先级：位于业务源之后、子智能体/技能之前。
        services.AddScoped<IAiToolSource, RetrievalToolSource>();
        services.AddScoped<IAiToolSource, SubAgentToolSource>();
        services.AddScoped<IAiToolSource, SkillToolSource>();
        // 技能资源读取：恒定登记（不依赖是否存在启用技能），保证授权页可授权；
        // 运行期按 skill:read-resource + 具体技能授权键双重校验
        services.AddScoped<IAiToolSource, SkillResourceToolSource>();
        services.AddScoped<IAiToolSource, McpToolSource>();
        // 工具目录：唯一合并、授权过滤与预算裁剪点（对话编排/运行时信息/授权页共用）
        services.AddScoped<AiToolCatalog>();
        services.AddScoped<IAiToolCatalog>(provider => provider.GetRequiredService<AiToolCatalog>());
        // 对话附件装载：读原文件 + 归属校验 + 文档文本抽取；依赖 Documents 的抽取端口
        services.AddScoped<IAiAttachmentContentLoader, AiAttachmentContentLoader>();
        // 外部 MCP 工具：Singleton 持有逐服务缓存，每次发现时创建作用域读取数据库服务目录
        services.AddHttpClient(McpClientToolSource.HttpClientName,
            client => client.Timeout = TimeSpan.FromSeconds(30));
        services.AddSingleton<IMcpClientToolSource, McpClientToolSource>();
        // 覆盖 AI 资产装配的 UnavailableMcpServerProbe，RemoveAll 保证单一有效描述符
        services.RemoveAll<IMcpServerProbe>();
        services.AddScoped<IMcpServerProbe, McpServerProbe>();
        // 内容掩码：默认直通；Web 宿主在 AddMudAdminSensitiveTerms 中覆盖为真实实现
        services.TryAddSingleton<IAiContentMasker>(NoOpAiContentMasker.Instance);
        // 平台槽位提示词：60s 进程内缓存 + 部署熔断（Ai:PromptSlots:Enabled）；
        // 4 处内部 LLM 指令（改写/扩展/摘要/追问）从这里取值，缺失或异常一律回退内置常量
        services.AddSingleton<AiPromptSlotCache>();
        services.AddScoped<IAiPromptSlotProvider, AiPromptSlotProvider>();
        // 上下文摘要器（内部调用：不走配额、不写用量）
        services.AddScoped<IAiContextSummarizer, AiContextSummarizer>();
        // 记忆：向量生成、召回与工具（部署开关见 Ai:Memory:Enabled；失败一律降级为空）
        // 覆盖应用层的 Null 占位，RemoveAll 保证单一有效描述符
        services.RemoveAll<IAiMemoryEmbeddingProvider>();
        services.AddScoped<IAiMemoryEmbeddingProvider, AiMemoryEmbeddingProvider>();
        services.AddScoped<IAiAgentMemoryRetriever, AiAgentMemoryRetriever>();
        services.AddScoped<AiMemoryToolService>();
        // 记忆向量双通道（Ai:Memory:VectorEnabled）：写库成功后异步同步到外部集合；
        // 后端 IAiMemoryVectorStore 由知识模块按 Provider 装配，未装配时同步器静默跳过。
        // Scoped 占位 → Singleton 实现：同步器内部经 IServiceScopeFactory 访问作用域服务；
        // 若给同步器加构造期作用域依赖，会在运行期而非启动期失败
        services.Replace(ServiceDescriptor.Singleton<IAiMemoryVectorSync, AiMemoryVectorSynchronizer>());
        // 上下文用量（复用会话裁剪口径与 tokenizer）
        services.RemoveAll<IAiContextUsageProvider>();
        services.AddScoped<IAiContextUsageProvider, AiContextUsageProvider>();
        // token 计数：触发判定与历史裁剪共用同一口径；供会话存储注入
        services.AddSingleton<IAiTokenCounter, AiTokenCounter>();
        // 推荐问题（独立超时；不写用量、不占配额）
        services.AddScoped<IAiQuestionRecommender, AiQuestionRecommender>();
        // 远程文件解析（白名单 + IDocumentTextExtractor，不落库）
        services.AddScoped<IAiRemoteFileParser, AiRemoteFileParser>();
        // 系统文档只读工具（薄封装 IAiDocumentReader；模块缺失时 Available=false，工具不登记）。
        // 单轮预算不在此注册：每次模型尝试由编排层创建 AiTurnToolScope 后随闭包传入。
        services.AddScoped<AiDocumentToolService>();
        // 自动运行轮次预算：顶层请求初始化一次，逐尝试/子智能体调用共享同一实例
        services.AddScoped<AiAutoRunBudget>();
        // 工作流只读工具（T1-T5）：薄封装 IWorkflowAiToolFacade；模块未装配时端口不可解析，工具不登记。
        services.AddScoped<WorkflowAiToolService>();
        // 调度中心工具（A/B/C）：薄封装 ISchedulingAiToolFacade；调度适配器未装配时端口不可解析，工具不登记。
        services.AddScoped<SchedulingAiToolService>();
        // 多轮查询改写（内部调用：只替换检索问题，不进 prompt；失败一律降级为原问题）
        services.AddScoped<IQueryCondenser, LlmQueryCondenser>();
        // Multi-Query 扩展（默认关闭；失败降级为单查询）
        services.AddScoped<IQueryExpander, LlmQueryExpander>();
        // 知识模块专用查询增强端口：与上一行共用指令与解析实现，不复制 prompt。
        // 仅 Web 端需要（预览走 Web 宿主）；执行端无预览入口，不注册。
        services.AddScoped<IAiKnowledgeQueryExpander, KnowledgeQueryExpander>();
        // 答案 Claim Filter（默认关闭；库级门禁由知识模块注册 IAiKnowledgeClaimFilterScope）
        services.AddScoped<IAiClaimFilter, AiClaimFilter>();
        // 对话编排阶段：依赖方向单向（引擎 → 计划器 → 准备阶段），全部 Scoped
        services.AddScoped<AiTurnRequestGuard>();
        services.AddScoped<AiAgentTurnResolver>();
        services.AddScoped<AiAttachmentTurnPreparer>();
        services.AddScoped<AiKnowledgeAugmenter>();
        services.AddScoped<AiMemoryAugmenter>();
        services.AddScoped<AiHistoryAssembler>();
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
        services.AddScoped<AiTurnEngine>();
        // 子智能体即工具：由引擎显式实现 IAiSubAgentInvoker，经计划器随请求传入，不解析容器
        // 同一个 Agent/会话实现同时暴露非流式与流式两个端口（共享同一用户会话历史与配额）
        services.AddScoped<AiChatTurnService>();
        services.AddScoped<IAiChatClient>(provider => provider.GetRequiredService<AiChatTurnService>());
        services.AddScoped<IAiChatStreamClient>(provider => provider.GetRequiredService<AiChatTurnService>());
        // 运行时信息（/ai/config）
        services.AddScoped<IAiRuntimeInfoProvider, AiRuntimeInfoProvider>();
        // 工作流表单结构生成（设计器「AI 生成」）：复用对话端口，只产出 JSON 文本
        services.RemoveAll<IFormSchemaGenerator>();
        services.AddScoped<IFormSchemaGenerator, WorkflowFormSchemaGenerator>();

        return services;
    }

    /// <summary>
    /// 执行端最小检索装配：只注册 Embedding 与 Rerank（知识模块在该宿主也会注册仓储/检索器，
    /// 保持端口可解析）；不注册聊天、MCP 或工具目录。
    /// <para>配额预留必须在此注册：索引期关键词/问题/元数据抽取跑在 JobWorker，缺注册会让这些 LLM 调用逃过配额。</para>
    /// </summary>
    public static IServiceCollection AddMudAdminAiEmbedding(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<AiOptions>(configuration.GetSection(AiOptions.SectionName));
        // 模型级客户端工厂：索引期分块增强与 Embedding 共用；执行端也必须可解析（JobWorker）。
        services.AddSingleton<IAiChatClientProvider, OpenAiChatClientProvider>();
        // 模型清单：Singleton（快照跨请求复用）+ 端口转发，便于失效服务/命令共用同一实例。
        // Vision 档索引按库级模型键解析视觉模型，执行端同样需要本注册。
        services.TryAddSingleton<AiModelRegistry>();
        // 必须用 Replace 而非 TryAdd：组合根先注册了 NullAiModelRegistry 占位（非 Web 宿主兜底），
        // TryAdd 会因「该服务类型已存在」直接返回，导致 Web 宿主仍解析到空实现——
        // /ai/config 恒为 enabled=false（对话页显示「当前没有可用的 AI 模型」），对话也直接拒绝。
        services.Replace(ServiceDescriptor.Singleton<IAiModelRegistry>(
            provider => provider.GetRequiredService<AiModelRegistry>()));
        services.AddScoped<IEmbeddingClient, OpenAiEmbeddingClient>();
        // 配额原子预留：次数与 token 双维度 Redis Lua 预扣/归还（依赖 IAtomicScript/IAiUsageStore）
        services.AddScoped<IAiQuotaReserver, AiQuotaReserver>();
        // 额度解析（用户直配 > 组织/授权取严 > 全局默认 > 模型默认）：Singleton 快照，与模型清单同口径失效。
        // 必须用 Replace 而非 TryAdd：组合根先注册了 NullAiQuotaResolver 占位（未装配 AI 的宿主兜底），
        // TryAdd 会因「该服务类型已存在」直接返回，导致真实额度解析被空实现覆盖。
        services.Replace(ServiceDescriptor.Singleton<AiQuotaResolver, AiQuotaResolver>());
        services.Replace(ServiceDescriptor.Singleton<IAiQuotaResolver>(
            provider => provider.GetRequiredService<AiQuotaResolver>()));
        // 非对话模型调用的成本归因：索引/检索侧共用，写失败只告警
        services.AddScoped<IAiUsageRecorder, AiUsageRecorder>();
        // 索引期关键词/问题增强：只依赖默认 Chat 模型；不占对话配额，失败一律降级为空。
        services.AddScoped<IAiKnowledgeChunkEnhancer, ChunkEnhancer>();
        // 索引期文档元数据抽取：按库级 schema 调用默认 Chat 模型；失败只留空并注记。
        services.AddScoped<IAiMetadataExtractor, MetadataExtractor>();
        // PDF 页面视觉转录：对话附件兜底与 Vision 档索引共用；索引跑在执行端，必须在此注册。
        services.AddScoped<IPdfPageVisionTranscriber, PdfPageVisionTranscriber>();
        // 索引期视觉转录：库级模型解析 + 视觉能力校验（不占对话配额），页面串流复用上面的转录器。
        services.AddScoped<IAiKnowledgeVisionTranscriber, KnowledgeVisionTranscriber>();
        // 区域语义描述：纯图形/空表区域靠它才能在索引中存在；抽取器按 Ai:Rag:RegionDescriptionEnabled 调用。
        // 必须在此注册（执行端最小装配），否则开启开关后索引链路解析端口失败。
        services.AddScoped<IDocumentRegionDescriber, DocumentRegionDescriber>();
        // Embedding 缓存：索引侧（执行端）与检索侧（Web 端）共用一份；
        // 读失败按未命中、写失败仅告警，都不阻断主链路。未注册 ICacheStore 的宿主自动退化为无缓存。
        services.AddScoped<IEmbeddingCache, DistributedEmbeddingCache>();
        // 知识检索结果重排（远程 Rerank 类型模型）；未配置或调用失败时由检索器降级为原顺序
        services.AddHttpClient(OpenAiRerankClient.HttpClientName);
        services.AddScoped<OpenAiRerankClient>();
        services.AddScoped<IRerankClient>(provider => provider.GetRequiredService<OpenAiRerankClient>());
        return services;
    }

    /// <summary>
    /// 模型清单跨实例失效订阅（订阅 <c>ai:model:changed</c>，Redis 不可用时只告警并退化为快照 TTL 收敛）。
    /// 仅 Web 宿主需要：执行端不处理 AI 会话，注册后只会多一个无用的订阅。
    /// </summary>
    public static IServiceCollection AddMudAdminAiModelInvalidation(this IServiceCollection services)
    {
        services.AddSingleton<AiModelInvalidationService>();
        services.AddHostedService(sp => sp.GetRequiredService<AiModelInvalidationService>());
        services.AddSingleton<IConnectionSwappedHandler>(sp => sp.GetRequiredService<AiModelInvalidationService>());
        return services;
    }

    /// <summary>
    /// 额度配置跨实例失效订阅（订阅 <c>ai:quota:changed</c>，Redis 不可用时只告警并退化为快照 TTL 收敛）。
    /// 仅 Web 宿主需要：执行端不处理额度解析请求，注册后只会多一个无用的订阅。
    /// </summary>
    public static IServiceCollection AddMudAdminAiQuotaInvalidation(this IServiceCollection services)
    {
        services.AddSingleton<AiQuotaInvalidationService>();
        services.AddHostedService(sp => sp.GetRequiredService<AiQuotaInvalidationService>());
        services.AddSingleton<IConnectionSwappedHandler>(sp => sp.GetRequiredService<AiQuotaInvalidationService>());
        return services;
    }
}
