# JobWorker 执行端拆分方案 v1.0

> 状态：方案已落盘；四视角评审（§6）与 **2026-12-11 实施前终审**（§6.5）、**2026-12-12 实施后复核**（§11）均已回写本文件；**实施细节见 §9（研发可直接照做）**，拆分后与实现的偏差以 §11 为准。
> 已定决策：① AI 索引任务走独立执行端；② 接受部署上多一个执行端进程；③ 模块拆分一步到位；④ **模块维持既定三拆（Core / Api / Jobs）**（§7-D3 已确认）；⑤ **接受批次 0 的 Outbox 改动**（执行端关闭中继、Api 独占中继，§7-D2 已确认）；⑥ **本地 ONNX 只保留 OCR 抽取链路，删除本地 ONNX 重排**（重排统一走远程 `/rerank`，见 §10）。
> 术语：**引用面** = csproj `ProjectReference`/包，决定发布产物；**注册面** = Mediator `options.Assemblies`，决定容器校验与运行时可发送的消息。

---

## 1. 背景与问题（拆分前基线，实测数据）

> 本节是**拆分前**的问题证据，用于回答"为什么要做"。**拆分后**的实测口径与结论见 §11.1，两者不可混用（旧 bin 目录不清理会持续显示拆分前体积，见 §11-R7）。

| 事实 | 证据 |
| --- | --- |
| JobWorker 直接引用 9 个项目，传递覆盖全部 12 个 framework 程序集 | `hosts/MudAdmin.JobWorker/MudAdmin.JobWorker.csproj:11-19` |
| 宿主显式装配 AI 与文档适配器（与 `backend/AGENTS.md`「执行端不加载 Documents/Ai」的描述已不一致） | `hosts/MudAdmin.JobWorker/Program.cs:63-64` |
| 产物实测（2026-12-11）：单 TFM `bin/Debug/net10.0` = **993 MB**，**不含 onnxruntime**（全目录 0 命中）；`bin/Debug` 因双 TFM 合计 **2,003 MB**。「1.3 GB」为 D12 删除本地 ONNX 重排前的单 TFM 口径，已废弃 | 目录实测 |
| 其中 OCR/版面模型 dll 合计 ≈ **350 MB**（ChineseV6Medium 132 + DocLayoutV4 131 + DocumentUnwarping 30 + ChineseV6Small 30 + 其余 4 个模型 ≈ 26） | 目录实测（net10.0） |
| 只跑 13 个调度项（3 个 AI 相关），却登记了 **513 个 Handler 类型**（本次终审未复测，属 D12 前快照；方向与「9 项目引用面」一致） | `MudAdmin.JobWorker.dll` 元数据实测 |
| 开启 `ValidateOnBuild + ValidateScopes` | `hosts/MudAdmin.JobWorker/Program.cs:50` |

**结论**：JobWorker 当前不是「定时任务执行引擎」，而是第二个全量应用宿主。

---

## 2. 目标与非目标

**目标**

1. JobWorker 只引用调度与轻量任务必需的工程，发布产物与运行时画像（内存/CPU/原生依赖）与之匹配。
2. AI 索引（OCR/Embedding/Vision）独占一个执行端，可独立升级与重启。
3. 拆分后**不产生静默行为回归**（事件不丢、任务不失败、运维面不误报）。

**非目标**

- 不做远程推理改造（OCR/版面/Embedding 仍本地运行；仅重排统一走远程 `/rerank`，见 §10）。
- 不把 OCR 抽成独立推理服务，也不接第三方 OCR/版面服务（内网/离线部署优先；服务化仅保留为备选，不实施）。
- 不改业务语义、不改表结构、不做兼容过渡（项目未发布）。

---

## 3. 根因（四条，缺一不可）

1. **Mediator 源生成器默认扫描所有引用程序集**（含传递引用）生成全量 Handler 注册；`ValidateOnBuild` 要求这 513 个 Handler 的依赖全部可解析 ⇒ 必须注册 Identity/Ai/Documents，并为此长期维护 Null 兜底（`framework/MudAdmin.Application/ApplicationExtensions.cs:32-34`、`framework/MudAdmin.Infrastructure/InfrastructureExtensions.cs:48-51`）。
2. **模块是单程序集纵向切片**（Domain/Application/Persistence/ReadModels/Controllers/Jobs 合一，且带 `FrameworkReference Microsoft.AspNetCore.App`）⇒ 一个 Job 拖入整个模块，执行端被迫跑在 ASP.NET Core 共享框架上。
3. **组合根无条件全量装配**（`framework/MudAdmin.Infrastructure/InfrastructureExtensions.cs:72-81` 固定装 Persistence/Caching/Identity/Platform），而 Platform 是 72 文件的单程序集（Quartz 与 MQTT/RabbitMQ/S3/短信/推送/IP2Region/翻译/加密/存储同处）。
4. **AI 索引的重依赖是真实的**：`AiKnowledgeIndexJob → AiKnowledgeIndexer` 依赖 `IDocumentTextExtractor`/`IDocumentPageRenderer`（Documents）与 `IEmbeddingClient`/`IAiKnowledgeVisionTranscriber`（Ai）。

---

## 4. 方案

### 4.1 引用面：目标项目清单

**framework**

| 程序集 | 变化 | 引用方 |
| --- | --- | --- |
| `MudAdmin.Platform.Scheduling` | 新增：Quartz 装配、执行器注册表、Semantics、`SysJobLogWriter`、5 个系统清理 Job、`RabbitMqBroadcastRouter`、`QuartzSchemaInitializer` | Api + 两执行端 |
| `MudAdmin.Platform.Storage` | 新增：OSS provider、`StoredFileReader`、`KnowledgeFileStore`、存储启动诊断 | Api + 两执行端（**真实依赖**，见 §6.1-F1） |
| `MudAdmin.Platform` | 保留其余：MQTT / IP2Region / RemoteOptions / 通知 / 翻译服务 / 健康检查 / `NullIntegrationEventTransport`（**字段加密迁往 Hosting**，见 §9.3.0-2） | 仅 Api |
| `MudAdmin.Infrastructure.Hosting` | 新增：配置加载与一致性校验、可观测、权限内核、Context/Push 空实现、端口兜底集中地、**字段加密**、执行端组合根方法、`CurrentUserAccessor`（从 Identity 下沉） | 两组合根 |
| `MudAdmin.Infrastructure` | Web 组合根：Hosting + Persistence + Caching + Identity + Platform | 仅 Api |
| Identity / Documents / Ai | 不变 | Api；Documents/Ai 另加 AiWorker |

**modules（一步到位，维持三拆）**

```
backend/modules/MudAdmin.Modules.X/
├── Core/MudAdmin.Modules.X.Core.csproj   # Domain/Application/Persistence/ReadModels/Dtos/Events/Install/Notifications + 模块装配入口；无 FrameworkReference
├── Api/MudAdmin.Modules.X.Api.csproj     # Controllers（唯一带 FrameworkReference Microsoft.AspNetCore.App）
└── Jobs/MudAdmin.Modules.X.Jobs.csproj   # Jobs/**（[JobExecutor] 执行器）；只依赖 Core
```

> 例外（实施期确定，§11-R2）：JobWorker 额外引用 `MudAdmin.Modules.AiKnowledge.Core` 的**文档中心只读适配器**（`AddMudAdminAiKnowledgeDocumentReaders()`：`IDocumentKnowledgeImportReader` / `IDocumentKnowledgeReferenceReader`），用于回收站清理判断知识库引用（§4.3）。只装配这两个只读适配器，不装配 AiKnowledge 的 Handler / Job / 实体映射，也不拖入 `MudAdmin.Ai` / `MudAdmin.Documents`。
>
> 决策：维持三拆（§7-D3）。三拆的实际收益是把「执行器程序集」变成显式装配单元 —— §4.4-6 的「按端声明执行器程序集」直接落到 `Modules.X.Jobs`，门禁也能按程序集断言「Jobs 不得引用 Controllers / AspNetCore、不得定义消息与 Handler」；代价是 4 个额外 csproj 与 4 套注册方法，已接受。目录布局与文件级迁移见 §9.1 / §9.4。

**hosts**

| 宿主 | 引用 | 产物量级（预估） |
| --- | --- | --- |
| `MudAdmin.Api` | 全量（不变）+ 4 个模块的 Core/Api/Jobs | 不变 |
| `MudAdmin.JobWorker` | Persistence + Caching + Platform.Scheduling + Platform.Storage + Infrastructure.Hosting + Workflow / DocumentLibrary 的 Core 与 Jobs（+ AiKnowledge.Core 的只读适配器，§11-R2） | **82.6 MB**（拆分后实测，干净 publish，§11.1） |
| `MudAdmin.AiWorker`（新） | 上述 + Ai + Documents + AiKnowledge 的 Core 与 Jobs | 仍 ~1.2 GB（OCR 模型） |

> AiWorker 的引用面仍会带上整份 `MudAdmin.Ai`（聊天/MCP/Agent/记忆）与整份 `MudAdmin.Documents`（Excel/PDF 导出、打印渲染、NotoSansSC 字体），虽然 `AddMudAdminAiEmbedding` 一个都不注册。注册面瘦了、引用面没瘦。若要 AiWorker 产物只剩索引链路，需再拆 `MudAdmin.Ai`（Retrieval / Chat）与 `MudAdmin.Documents`（Extraction / Office）——列为可选批次 5，不阻塞主方案。
>
> 本地 ONNX 重排删除（§10）后，`Microsoft.ML.OnnxRuntime` 从依赖树与全部产物中消失（`Sdcb.SimdPaddleOCR` 为纯 C# 手写内核，nuspec 声明不使用 ONNX Runtime），Debug 输出实测 1.3 GB → 约 1.0 GB；AiWorker 剩余体积仍由 OCR 模型（~356 MB）与 Skia 等原生资产决定，这部分拆分收益不变。

### 4.2 注册面：Mediator 白名单

```csharp
// JobWorker：只登记 Handler 所在程序集（Core）。
// 注意 Mediator 3.0.2 的 MediatorOptions.Assemblies 元素类型是 Mediator.AssemblyReference，
// 该类型只提供「System.Type -> AssemblyReference」隐式转换（取 type.Assembly），
// 因此必须写 typeof(...)，不能写 typeof(...).Assembly（Assembly[] / Type[] 都无法整体转换）；
// 数组字面量会先推断为 Type[] 再整体转换同样失败，需用集合表达式逐元素转换。
options.Assemblies =
[
    typeof(WorkflowModule),          // MudAdmin.Modules.Workflow.Core
    typeof(DocumentLibraryModule)    // MudAdmin.Modules.DocumentLibrary.Core
];
// AiWorker
options.Assemblies = [typeof(AiKnowledgeModule)];   // MudAdmin.Modules.AiKnowledge.Core
```

> 已按此修正并落地：`hosts/MudAdmin.JobWorker/Program.cs` 的 `AddMediator` 白名单即上述写法（批次 1）。

- Api 不设 `Assemblies`（保持全量）。
- **Jobs 程序集不进白名单**：执行器只发送 Core 定义的消息（已逐个核实：Workflow 3 个 Job 发 `ScanWorkflowTriggersCommand` / `ScanEventTimersCommand` / `CleanupWorkflowHistoryCommand`；DocumentLibrary 发 `PurgeExpiredDocumentsCommand` / `CleanupDocumentAccessLogsCommand`；AiKnowledge 3 个 Job 直连 `AiKnowledgeIndexer` / `AiKnowledgeVectorSynchronizer`，不经 Mediator；Demo 11 个 Job 不发消息）。配套门禁：**Jobs 程序集不得定义 `IRequest` / `INotification` / Handler**（违反即红）。
- **Demo.Core 不进白名单**：Demo 执行器是纯内存任务，不发消息（已实测）；其 Handler 不注册也就不会发 `OperLogEvent`。
- 白名单只影响注册，不影响引用——两者必须分别治理。
- 跨程序集通知（`DomainEventObserved` / `OperLogEvent` 等）不再要求「消费者必须与发布者同宿主」：由 Outbox 派发器的「本进程无消费者则整行跳过」兜底（§9.6），不会静默标记已派发。

**消息闭包实测结论**：4 个模块 Handler 的 `Send/Publish` 目标全部定义在模块自身，唯一跨程序集的是 Demo 发 `OperLogEvent`（消费者在 Platform）。白名单方案成立。

- **第二类注册面：FluentValidation**。`AddValidatorsFromAssembly` 会把校验器同时注册为自身具体类型（不仅是 `IValidator<T>`），因此仅收窄 Mediator 白名单并不够：`AiAgentPublishValidator` 等 Application 校验器仍会进入容器并拉入 AI 资产端口。执行端改为 `AddMudAdminApplication(registerValidators: false)`，跳过 Application 校验器扫描（D22）；模块自身的校验器仍由模块装配扩展注册，用例校验链路不受影响。

### 4.3 端口：真实依赖 vs Null 兜底

| 端口 | 执行端处置 | 依据 |
| --- | --- | --- |
| `IOssProviderResolver` / `IDocumentFileStore` / `ITranslationCacheInvalidator` | **真实实现**（JobWorker 也要） | 回收站清理任务链路，见 §6.1-F1 |
| `IStoredFileReader` | **两端都用真实实现**（`StoredFileReader` 只依赖 `ISysOssRepository` + `IOssProviderResolver`，随 `AddMudAdminStorage` 一起注册，不引入新依赖）；JobWorker 侧当前无调用方，保留真实实现避免为它单独造 Null |
| `ICurrentUser` | 下沉 `CurrentUserAccessor`（零依赖，只读 `CurrentUserAmbient`） | `framework/MudAdmin.Identity/Context/CurrentUserAccessor.cs` |
| `IPasswordVerifier` / `IExcelExporter` / `IDocumentDocxGenerator` / `IDocumentRenderer` / `IFormSchemaGenerator` | **Null**（调用即抛「当前宿主未启用」）；前 3 个是**新增**，后 2 个沿用现有实现 | 拆分前由 Identity / Documents 提供真实实现，执行端去掉这两个引用后 `ValidateOnBuild` 会失败。已逐个核实调用点：`DocumentLibrary/Application/DocumentCommandHandlers.cs:63,64,574,764`、`DocumentLibrary/ReadModels/DocumentQueryHandlers.cs:331`、`Workflow/ReadModels/FlowPrintTemplateQueryHandlers.cs:145,261`（**都在 Core，不在 Controllers**） |
| `IAiModelRegistry` / `IExcelImporter` / `IClientInfo` / `IPushSessionManager` | 沿用现有 Null（集中到 Hosting） | `NullHostingPorts.cs` / `NullClientInfo.cs` / `NullPushSessionManager.cs` |
| `INativePushSender` | **新增 Null**（评审 F6/A6 补记） | `IMessageService → NativePushMessageService`（`MudAdmin.Application/System/NativePushMessageService.cs:14-18`）主构造注入该端口；唯一真实实现 `NativePushSenderRouter` 在 `MudAdmin.Platform/PlatformServiceCollectionExtensions.cs:111`，执行端不引用 Platform ⇒ 不补 Null 则 `ValidateOnBuild` 必红 |
| `IEnumerable<IRemoteOptionSource>` | 不注册（解析为空集合） | 仅设计器校验使用（`WorkflowDesignerValidationService`），已核实不在触发路径 |
| `IDocumentKnowledgeImportReader` / `IDocumentKnowledgeReferenceReader` | **真实实现**（AiKnowledge 只读适配器，见 D22） | 回收站清理任务（`document-recycle-clean`）必须真实判断知识库引用，Null 会导致误删被引用文档或任务必失败；适配器只依赖 IFreeSql，不拖入 Ai/Documents 重能力 |
| `IDocumentKnowledgeImportAuthorizer` | **Null**（调用即抛） | 真实实现 `AiKnowledgeDocumentImportAuthorizer` 依赖 `IAiKnowledgeAccessGuard`（Web 用户操作链路），执行端不装配也不执行导入命令 |
| `IDocumentTextExtractor` | **Null**（调用即抛） | 执行端只读模型会引用，但任务链路不发起 AI 文档读取；真实实现在 Documents |
| `IDocumentKnowledgeImportGuard` / `IDocumentDownloadAccessReader` | JobWorker **真实实现**（DocumentLibrary.Core 在本端引用面）；AiWorker **Hosting Null**（不可加锁 / 空集） | AiWorker 不装配 DocumentLibrary，缺端口即 `ValidateOnBuild` 失败；Null 语义与真实实现在「无登录上下文」下一致。**实施后复核**：原实现是 AiWorker 宿主内联占位类，已按要求下沉 Hosting（§11-R1） |
| `IAiAgentKnowledgeStore` 等 AI 资产端口 | **空种子包真实注册**（`AddMudAdminAiAssets(AiAssetSeedBundle.Empty)`） | 两个执行端都要：JobWorker 的技能包回收任务注入 `ISysAiSkillPackageRepository`，AiWorker 的 AiKnowledge 读模型直接依赖。种子声明仍只属 Web 组合根（§11-R3） |

> 兜底实现集中到 `MudAdmin.Infrastructure.Hosting` 一处。**实施前**统计的现有 Null 共 **10 个**：Application 3（`NullAiMemoryEmbeddingProvider` / `NullAiContextUsageProvider` / `NullAiMemoryVectorSync`）、Infrastructure 6（`NullHostingPorts.cs` 4 个 + `NullClientInfo` + `NullPushSessionManager`）、Platform 1（`NullIntegrationEventTransport`）。**只迁 Infrastructure 的 6 个**；Application 的 3 个**保留原位**（`AddMudAdminApplication` 被 3 个宿主 + 8 处测试调用，模块 DI 冒烟不装 Hosting，移走会让这些测试直接红）；`NullIntegrationEventTransport` 因「集成事件传输实现必须位于基础设施层」门禁留在 Platform（§9.3.0-3）。**实施后** `NullHostingPorts.cs` 共 **12 个兜底实现**（上述 4 个 + 3 个必补 + `NullNativePushSender` + `NullDocumentKnowledgeImportAuthorizer` / `NullDocumentTextExtractor` + 复核新增的 `NullDocumentKnowledgeImportGuard` / `NullDocumentDownloadAccessReader`），由 `AddMudAdminWorkerInfrastructure` 统一 `TryAdd` 注册。
> **另需新增 4 个**（`NullPasswordVerifier` / `NullExcelExporter` / `NullDocumentDocxGenerator` / `NullNativePushSender`）：前 3 个今天没有 Null，是因为 Identity / Documents 提供了真实实现；`NullNativePushSender` 的真实实现（`NativePushSenderRouter`）在 Platform，执行端拆分后同样失去来源。执行端去掉对应引用后必须补齐，否则 `ValidateOnBuild` 直接失败。统一写进 `Hosting/Hosting/NullHostingPorts.cs`，抛 `ServiceException("当前宿主未启用…，请在 Api 宿主中执行该操作")`。
> ⚠️ **AiWorker 例外**：`AddMudAdminDocuments` 以 `AddScoped`/`AddSingleton`（非 TryAdd）注册 `IExcelExporter` / `IDocumentRenderer` / `IDocumentDocxGenerator` 的真实实现，后注册者胜出 ⇒ 这 3 个端口在 **AiWorker 是真实实现、不是 Null**（评审 A7）。JobWorker 侧仍为 Null。

### 4.4 Quartz 双调度器

两个执行端不共用 AdoJobStore 集群（触发器会被没有该 JobType 的实例抢到 → 失败 + misfire）。

1. 新增配置 `Scheduling:SchedulerName`（沿用既有 `TablePrefix`）：JobWorker `mudadmin` / `QRTZ_`，AiWorker `mudadmin-ai` / `QRTZ_AI_`。**两端都要显式声明**（JobWorker 现有 appsettings 无 `SchedulerName`，若校验必填则启动即失败，评审 F6）。新键必须登记 `backend/config.manifest.json`（当前 `Scheduling` 条目无此二键）。
2. `AddMudAdminScheduling` 改用具名 scheduler（`services.AddQuartz(name, …)`），`QuartzJobScheduler` 经 `ISchedulerFactory.LookupScheduler(name)` 取实例（Quartz 4.7.3 无 `GetScheduler(name)` 重载）。
3. `JobSchedulerBootstrap` 只注册本端执行器；`SchedulingOptionsValidator` 增加「配置项 `Type` 必须存在于本端注册表」，否则启动即失败。
4. 管理端同时注册两个具名 scheduler，`IJobScheduler` 按「执行器名 → 所属程序集 → scheduler」路由，任务列表/暂停/手动触发跨两个 scheduler 聚合。
5. `IInstanceRegistry` 心跳增加 scheduler 维度。
6. **平台自带执行器只归属 JobWorker**：`JobExecutorRegistry` 现在无条件追加 `typeof(SchedulingExtensions).Assembly`（`SchedulingExtensions.cs:54-55`），而 `Platform.Scheduling` 内有 5 个执行器（`jobLogClean` / `operLogClean` / `loginInfoClean` / `aiChatSessionClean` / `aiAgentMemoryClean`）。两端都引用 `Platform.Scheduling` ⇒ 5 个清理任务会在两个 scheduler 各跑一遍。改为**执行器程序集全部由宿主显式传入**（删除无条件追加）：JobWorker 传 `[typeof(SchedulingExtensions).Assembly, WorkflowJobsModule.Assembly, DocumentLibraryJobsModule.Assembly]`，AiWorker 只传 `[AiKnowledgeJobsModule.Assembly]`；`SchedulingOptionsValidator` 校验「配置项 `Type` 必须在本端注册表内」，否则启动即失败。
7. **键控注册的坑（实施期补记，D22）**：Quartz 4.x 把具名 `ISchedulerFactory` / `IScheduler` 注册为**按 SchedulerName 键控**的服务，非键控构造函数注入与 `ValidateOnBuild` 均报 `Unable to resolve service for type 'Quartz.ISchedulerFactory'`。`AddMudAdminScheduling` 在 `AddQuartz` 后补一个非键控转发：`AddSingleton(sp => sp.GetRequiredKeyedService<ISchedulerFactory>(options.SchedulerName))`。

### 4.5 Outbox 归属（评审新增，阻塞级）

**问题**：`AddMudAdminPersistence` 在**所有宿主**注册 `DomainEventOutboxRelay`（`PersistenceServiceCollectionExtensions.cs:53-55`），多进程按行级租约抢占；`DomainEventOutboxDispatcher.DispatchRowAsync` 在 `publisher.Publish` 之后**无条件** `MarkPublishedAsync`。白名单收窄后，没有该事件消费者的进程会抢到行、什么都不执行、然后标记已派发 ⇒ **事件永久丢失**（例：JobWorker 写出的 `DocumentPurgedEvent` 被 AiWorker 抢走 → OSS 文件永不删除）。

**方案**

1. 执行端关闭中继：**不能靠配置**（`Outbox` 是 `ConfigConsumptionArchitectureTests.SharedOnlySections`，宿主 appsettings 不允许声明整节），改为 `AddMudAdminPersistence(..., registerOutboxRelay: false)`；提交后立即派发不受影响（`FreeSqlUnitOfWork.cs:103`），Api 独占中继，Api 拥有全量消费者，可完整兜底任何遗留行。
2. 派发器增加「本进程无消费者则不标记已派发」：**判定必须放在派发器侧、抢占/发布之前** —— Mediator 3.0.2 在零 Handler 时直接短路（发布器根本不会被调用），「由发布器抛 `MissingConsumerException`」不可行。改为派发器注入 `IServiceProvider`，用 `GetServices(typeof(INotificationHandler<>).MakeGenericType(type)).Any()` 判定（按类型缓存），无消费者则**不抢占 / 释放租约并跳过**（不计失败、不标记），留给有消费者的进程。精确改动见 §9.6。
3. 门禁：同一通知类型的全部 `INotificationHandler` 不得跨宿主分布（否则没有任何进程能完整处理）。

---

## 5. 落地批次

| 批次 | 内容 | 验收 |
| --- | --- | --- |
| 0 | Outbox 归属：执行端关中继 + 派发器「本进程无消费者则整行跳过」+ 事件归属门禁（改动点见 §9.6） | Api/Worker 并行跑，事件零丢失 |
| 1 | JobWorker 加 `Assemblies` 白名单 + 端口兜底集中化 + 删除旧 Null | `JobWorkerDiSmokeTests` 绿；JobWorker 侧 10 个任务各跑一次 |
| 2 | 拆 `Platform.Scheduling` / `Platform.Storage` / `Infrastructure.Hosting`；执行端去掉 Identity / Platform / Documents / Ai 引用（文件级见 §9.3） | 两宿主门禁绿；产物瘦身可量化 |
| 3 | 模块三拆（Core/Api/Jobs）+ 门禁同步（文件级见 §9.4 / §9.7） | ArchTests / ContractTests / 模块测试全绿 |
| 4 | 新增 `MudAdmin.AiWorker` + 双 scheduler + 管理端路由 + AppHost/publish.bat/文档（见 §9.5） | 三宿主冒烟绿；管理端可跨两个 scheduler 管理任务 |
| 独立（建议先于批次 4） | 删除本地 ONNX 重排（文件级见 §10，与拆分互不依赖） | 全量构建 + ArchTests/UnitTests/AiKnowledge 测试绿；召回测试选任意重排模型只走远程 `/rerank` |

> 批次 0 必须先于批次 1：先收注册面再修 Outbox，等于把事件丢失带上线。
>
> **实施状态（2026-12-11）**：批次 0–4 与独立 ONNX 清理均已落地（每批单独提交）。批次 4 最终形态：Api 主调度器 `mudadmin`/`QRTZ_` + 只读镜像 `AddMudAdminSchedulingMirror`（`mudadmin-ai`/`QRTZ_AI_`，`AutoStart=false`）+ `AggregatingJobScheduler` 聚合/路由；JobWorker 保持 `mudadmin`/`QRTZ_`，AiWorker 用 `mudadmin-ai`/`QRTZ_AI_`；AppHost 增补 aiworker 编排（无 HTTP 端点，以进程存活 + 心跳为准）；publish.bat 三宿主发布；新增 `ExecutionEndReferenceArchitectureTests`（含 canary）、`AiWorkerDiSmokeTests`。

---

## 6. 多维评审记录

### 6.1 运维工程师视角

| 编号 | 结论 | 说明 |
| --- | --- | --- |
| F1 | **原方案有误，必须改** | 原方案写「JobWorker 用 Null 兜底 Storage」。实测链路：`DocumentRecycleCleanupJob → PurgeExpiredDocumentsCommand → DocumentPurgedEvent → DocumentPurgedNotificationHandler → IDocumentFileStore.DeleteAsync → IOssProviderResolver + ITranslationCacheInvalidator`（`DocumentFileStore.cs:96-109`）。用 Null 会让回收站清理任务每条失败并进死信。**JobWorker 必须保留真实 `Platform.Storage` + 翻译缓存失效**（`TranslationCacheInvalidator` 只依赖 `ICacheStore`，可随 Storage 一起下沉）。 |
| F2 | **问题真实，但数字口径要改** | 1.3 GB 是 Debug 输出目录，其中 846 MB 是全平台 `runtimes/`；RID 发布只裁掉一部分。真实收益主要是 **OCR 模型 356 MB + Skia 等原生资产**（onnxruntime 已由 D12 提前移除，不再属于拆分收益），以及「升级 OCR 模型不必重启调度引擎」的解耦价值。文档与汇报须标注口径。 |
| F3 | **必要性成立** | 13 个调度项的归属已逐个核实：3 个在 `Modules.AiKnowledge`（`aiKnowledgeIndex` / `aiKnowledgeVectorSync` / `aiKnowledgeVectorDelete`）→ AiWorker；其余 10 个只需 DB/Redis/Quartz → JobWorker（其中 `aiChatSessionClean` / `aiAgentMemoryClean` 虽属 AI 域，但实现是纯 DB 清理，位于 `Platform.Scheduling`，不带 OCR/Ai）。在不引入远程推理的前提下，双执行端是当前能力下的最优解。 |
| F4 | **需求与运维面必须同步** | `docs/需求说明-01-系统基础设施.md` FR-6.2（执行端唯一所有者）、FR-6.13/6.15/6.16/6.17/6.18（`role=worker` 心跳判定、`workerOnlineCount`、启动命令文案）全部要改，否则调度中心页会误报「执行端离线」。另需：两个 `Scheduling:InstanceId` 唯一、日志文件区分（`logs/worker-.log` / `logs/aiworker-.log`）、两进程都读 `appsettings.Install.json`、升级/回滚顺序（AiWorker 可独立重启）、`publish.bat` 产物目录与 AppHost 增补。 |
| F5 | **逻辑链补全** | 批次 0（Outbox 归属）是原方案缺失的一环，且必须前置。 |

### 6.2 系统架构师视角

| 编号 | 结论 | 说明 |
| --- | --- | --- |
| A1 | **建议两拆，已决策维持三拆** | `.Jobs` 独立程序集对引用面无额外收益（执行器本就只依赖 Core + Abstractions，JobWorker 无论如何都要引 Core）。**最终决策：维持既定三拆**（Core/Api/Jobs）。保留三拆的实际理由：① §4.4-6 的「执行器程序集按端声明」需要把执行器收敛到一个可显式列举的装配单元，`Modules.X.Jobs` 正好承担；② 门禁可按程序集断言「Jobs 不得引用 Controllers/AspNetCore、不得定义消息与 Handler」，比目录约定更硬；③ 将来若出现「只跑调度、不需要读模型」的极简执行端，可只引 Jobs。代价（4 个 csproj + 4 套注册方法 + 门禁改造）已接受，落地细节见 §9.4。 |
| A2 | **组合根收敛为 2 个程序集** | 原方案提的 Hosting/Web/Worker 三个偏多：执行端组合根方法放进 `Infrastructure.Hosting` 即可（两个 worker 共用），不需要独立 `Infrastructure.Worker`。 |
| A3 | **Platform 只拆 3 个** | 按实际闭包：`Scheduling`（必须）+ `Storage`（必须，F1）+ 其余留 `Platform`。不必按目录拆成 5~6 个。 |
| A4 | **双调度器是必要复杂度** | 用「具名 scheduler + 表前缀」最小实现，不引入自研路由框架；管理端聚合用 `ISchedulerFactory` 具名实例即可。 |
| A5 | **可扩展性** | 新增业务模块 = 加 `Modules.X.Core` + `Modules.X.Api` + 在对应执行端白名单加一行；门禁保证不漏。 |

### 6.3 高级程序员视角

| 编号 | 结论 | 说明 |
| --- | --- | --- |
| C1 | **逻辑漏洞（最严重）** | Outbox 跨进程抢占丢事件，见 §4.5。 |
| C2 | **逻辑漏洞** | 事件消费者跨进程分布时永远凑不齐 → 需要「同一通知类型的消费者不跨宿主」门禁 + 派发器「无消费者不标记」。 |
| C3 | **冗余代码** | 10 个 Null 兜底散落在 Application(3) / Infrastructure(6) / Platform(1)。白名单后：Infrastructure 的 6 个集中到 `Infrastructure.Hosting` 并删除散落点；Application 的 3 个保留（`AddMudAdminApplication` 被 8 处测试调用，模块 DI 冒烟不装 Hosting）；Platform 的 1 个因门禁留下。同时补 3 个此前不存在的 Null（`IPasswordVerifier` / `IExcelExporter` / `IDocumentDocxGenerator`）。 |
| C4 | **冗余依赖** | `CurrentUserAccessor` 只读 `CurrentUserAmbient`，零依赖却把 Identity 拖进执行端 → 下沉。 |
| C5 | **文档漂移** | `backend/AGENTS.md` 写「执行端不加载 Documents/Ai」，而 `Program.cs:63-64` 实际加载 —— 拆分时顺手修正描述，避免下次误判。 |
| C6 | **语义已核实安全** | `IEnumerable<IRemoteOptionSource>` 为空不影响任务路径：该端口只被 `WorkflowDesignerValidationService`（设计器）使用，不在触发/定时路径。 |
| C7 | **注册 ≠ 引用** | `MediatorOptions.Assemblies` 只影响注册；白名单外的程序集仍会进发布产物。两者必须分别治理，避免「加了白名单就以为瘦了」。 |
| C8 | **Demo 前提需门禁守护** | 「Demo 执行器不发消息」当前成立，但将来 Demo 加一个 `Send` 就会在执行端炸；用消息闭包门禁守护。 |
| C9 | **逻辑漏洞（补记）** | `Platform.Scheduling` 的 5 个执行器会被两端同时注册（注册表无条件追加自身程序集）→ 清理任务双跑、手动触发寻址歧义。见 §4.4-6。 |
| C10 | **注册面瘦 ≠ 引用面瘦（补记）** | AiWorker 不注册聊天/Office 链路，但整份 `MudAdmin.Ai` / `MudAdmin.Documents` 仍进产物。见 §4.1 备注。 |

### 6.4 质量保障视角

**可复用**：`JobWorkerDiSmokeTests`（进程级冒烟）、ArchTests（边界/调度配置/种子/配置清单）、ContractTests、模块测试。

**必须新增**

| 门禁/测试 | 内容 |
| --- | --- |
| 执行端引用面门禁 | JobWorker 不得引用 Identity / Documents / Ai / Platform / `MudAdmin.Infrastructure`(Web) / `Modules.*.Api`；AiWorker 不得引用 Identity / Platform / 其他模块 |
| 消息闭包门禁 | 白名单程序集内 Handler 的 `Send/Publish` 目标类型必须定义在白名单内 |
| 事件归属门禁 | 同一通知类型的全部 Handler 落在同一宿主；执行端写出的事件必须有本端消费者 |
| Outbox 跨进程回归 | Api + 两执行端并行，断言事件零丢失（含「无消费者进程抢到行」场景） |
| 任务级集成测试 | 13 个调度项各至少真实执行一次（JobWorker 10 + AiWorker 3），断言副作用（DB 清理、OSS 删除、向量同步） |
| AiWorker 冒烟 | 复制 `JobWorkerDiSmokeTests` |
| 双 scheduler 路由 | 列表/暂停/手动触发跨两个 scheduler 正确路由 |
| 门禁执行方式 | **已修正**：本机具备 PowerShell 7（`pwsh` 7.5.2），交付直接跑 `./tools/gate.ps1`（默认 Fast，`-f net10.0`）；发布前 `-Profile Full`（追加 E2E + 覆盖率 + 代码生成冒烟），双 TFM 全跑用 `-AllFrameworks`。命令清单见 §9.8 |

**回归面**：`需求说明-01` FR-6 系列与前端 `workerStatus` 判定同步修订，否则概览接口与 i18n 用例会红。

### 6.5 实施前终审（2026-12-11，四视角复核）

终审方式：只读核对仓库现状（宿主/框架/模块 csproj、Program.cs、组合根、门禁源码、`config.manifest.json`、产物实测），不写代码。编号续 §6.1-6.4。

#### 运维工程师视角

| 编号 | 结论 | 说明 |
| --- | --- | --- |
| F6 | **配置必填项漏了 JobWorker 侧** | §9.5.4 原稿只给 AiWorker 写 `SchedulerName`/`TablePrefix`。若 `SchedulingOptionsValidator` 把两键列为必填，JobWorker 现有 appsettings 不含 `SchedulerName` 会启动即失败。**两端都要显式写**。另：`config.manifest.json` 的 `Scheduling` 条目当前无此二键，双向门禁要求同步登记。 |
| F7 | **产物数字口径已复测，需改写** | 实测（本机）：单 TFM `hosts/MudAdmin.JobWorker/bin/Debug/net10.0` = **993 MB**，其中 8 个 OCR/版面模型 dll 合计 **349 MB**（最大两个 132 + 131 MB）；`bin/Debug` 双 TFM 合计 **2,003 MB**；onnxruntime 文件 **0 命中**。§1 的「1.3 GB」「356 MB」为 D12 前口径，已按实测更新。 |
| F8 | **执行端无健康探针，AppHost 仅 Api 有** | 两 worker 都是 Worker SDK（无 HTTP 端点）。`MudAdmin.AppHost` 目前只对 Api 设 `WithHttpHealthCheck`；方案 §9.5.4 只写 `AddProject("aiworker")`，未提探针。建议 AppHost 为两 worker 增加存活探针，至少在升级说明中写明「worker 健康以进程存活 + 心跳日志为准」。 |
| F9 | **最优解判断维持** | 在不引入远程推理的前提下，「JobWorker 10 项 + AiWorker 3 项」是当前能力下的最优解；真正不可替代的理由是 AI 索引链路的**重依赖隔离**与**独立重启**，而非产物体积（产物收益按 F7 口径表述）。 |

#### 系统架构师视角

| 编号 | 结论 | 说明 |
| --- | --- | --- |
| A6 | **端口表漏了 `INativePushSender`（阻塞级）** | `AddMudAdminWorkerInfrastructure` 注册 `IMessageService → NativePushMessageService`（Application），其主构造注入 `SysMessageService` / `IUserDeviceStore`（Persistence ✓）/ **`INativePushSender`**。该端口唯一真实实现 `NativePushSenderRouter` 在 `MudAdmin.Platform`（`PlatformServiceCollectionExtensions.cs:111`），执行端不引用 Platform ⇒ 批次 2 一定被 `ValidateOnBuild` 拦下。必须在 Hosting 补 `NullNativePushSender`。已写入 §4.3/§9.3.3（D13）。 |
| A7 | **AiWorker 会得到「超出索引链路」的真实 Office/Excel/Docx 能力** | `AddMudAdminDocuments` 用 `AddScoped<IExcelExporter, ExcelExporter>` / `AddSingleton<IDocumentRenderer, PrintDocumentRenderer>` / `AddSingleton<IDocumentDocxGenerator, OfficeDocumentDocxGenerator>`（非 TryAdd）。Hosting 的 Null 先注册（TryAdd 生效）、Documents 真实实现后注册并胜出（DI 取最后注册）。结果正确、无冲突，但 §4.3「这三类端口在执行端用 Null」在 **AiWorker 不成立**（JobWorker 成立）。评审倾向接受（与 D11 同类取舍），已在 §4.3 注明。 |
| A8 | **双 scheduler 与管理端计数语义需要取舍** | AiWorker 心跳 `role` 若取 `ai-worker`，`JobOverviewQueryHandler` 现有 `role == "worker"` 过滤不会计入 → AiWorker 停机时管理端仍显示「执行端在线」（漏报）；若取 `worker`，一个进程挂掉仍显示 online=1，语义混淆。项目未发布，需求文档改动成本低：FR-6.15 增列「AI 执行端」状态位为可选优化（D15 候选），不阻塞实施。 |

#### 高级程序员视角

| 编号 | 结论 | 说明 |
| --- | --- | --- |
| C11 | **白名单「事实来源」有三处，存在漂移风险** | Mediator 白名单（Program.cs）、执行端引用面（csproj）、门禁断言（`ExecutionEndReferenceArchitectureTests` / `EventOwnershipArchitectureTests`）各写一份。门禁若硬编码清单，改 Program.cs 不改用例仍绿。建议门禁**从 csproj/Program.cs 文本提取**，或抽共享常量；至少在门禁内注明以 Program.cs 为准的解析逻辑。 |
| C12 | **12 份 GlobalUsings/csproj 模板会漂移** | 三拆产生 12 个模块 csproj + 12 份 `GlobalUsings.cs`。逐份复制会导致 §9.4.3 的 `Microsoft.Extensions.*` 补齐项漏改一处即编译红。建议用 `Directory.Build.props` 按路径通配（`modules/**/{Core,Jobs}/*.csproj`）注入公共 `<Using>`/`<PackageReference>`，把「补齐清单」收成一处。 |
| C13 | **`Infrastructure.Hosting` 职责过宽，需在 AGENTS.md 定位** | 它同时承载配置加载、可观测、权限内核、Context/Push Null、字段加密、执行端组合根、`CurrentUserAccessor`——名为 Hosting，实为「宿主共享内核 + 半个 Infrastructure」。`backend/AGENTS.md` 现行分层表没有这一层，实施时须同步补一行说明（人工检查项，无门禁）。 |

#### 质量保障视角

| 编号 | 结论 | 说明 |
| --- | --- | --- |
| Q1 | **`JobWorkerDiSmokeTests` 的双 TFM 脆弱性** | 现实现硬编码 `bin/Debug/net10.0/MudAdmin.JobWorker.dll`。`gate.ps1` 默认 `-f net10.0`，Fast 档位不受影响；但 `-AllFrameworks`（Nightly/发布）下测试进程跑在 net11.0，硬编码路径虽仍存在却只验证 net10 产物。建议改为相对 `AppContext.BaseDirectory` 定位。另 `if (!File.Exists(...)) return;` 违反 §8「禁止假绿」，必须改 `Skip.If(...)`。 |
| Q2 | **AiWorkerDiSmokeTests 放同一工程** | 不要新建测试工程（`TestSuiteManifestArchitectureTests` 要求 `tests/**/*.csproj` 与 slnx 一致）。直接复制到 `MudAdmin.IntegrationTests`，复用 Trait 分层。 |
| Q3 | **事件零丢失验收用例的档位** | 「Api + Worker 并行，无消费者进程抢到行」需 Redis/DB 双进程环境，属 E2E；`gate.ps1 -Profile Full` 才跑 `Category=E2E`，缺依赖必须 `Skip.If`。方案未标 Trait，建议明确 `Trait("Category","E2E")`。 |
| Q4 | **产物瘦身验收口径** | §9.8「批次 2/3 记录体积」应固定为**单 TFM + `dotnet publish`**，避免 Debug 双 TFM 叠加造成「没瘦」的误判（见 F7）。 |
| Q5 | **新增门禁要有 canary** | `EventOwnershipArchitectureTests` / `ExecutionEndReferenceArchitectureTests` 必须各自带一条「故意违规样本」自证会红（与现有 ArchTests 惯例一致），否则可能出现永远为真的空转门禁。 |

---

## 7. 评审结论与方案修订（差异清单）

| 编号 | 修订 | 状态 |
| --- | --- | --- |
| D1 | JobWorker 保留真实 `Platform.Storage` + 翻译缓存失效；仅 Documents/Ai 端口用 Null | 已写入 §4.1/§4.3 |
| D2 | 新增 Outbox 归属策略（执行端关中继 + 派发器「无消费者不标记」+ 事件归属门禁），并前置为批次 0 | **已确认接受**；改动点见 §9.6 |
| D3 | 模块维持既定三拆（Core/Api/Jobs） | **已确认**（不采纳 A1 的两拆建议，理由见 §6.2-A1）；落地见 §9.4 |
| D4 | 组合根收敛为 2 个程序集（`Infrastructure.Hosting` + 现有 Web 组合根） | 已写入 §4.1 |
| D5 | Platform 拆 3 个（Scheduling / Storage / 其余） | 已写入 §4.1 |
| D6 | `需求说明-01` FR-6.2/6.13/6.15/6.16/6.17/6.18 与前端 workerStatus 同步修订 | **已落地（批次 4）**（FR-6.2 双执行端职责、FR-6.15 实例角色口径、FR-6.17 启动引导与产物、FR-6.18 日志；前端 roleAiWorker 与 workerStatus 文案双语同步） |
| D7 | 端口兜底集中化（Infrastructure 的 6 个 Null 进 `Infrastructure.Hosting`，另新增 3 个必补项；Application 3 个与 Platform 1 个保留原位）+ 下沉 `CurrentUserAccessor` + 字段加密下沉 Hosting | 已写入 §4.3 / §9.3 |
| D8 | 产物数字标注口径（Debug 全平台 runtimes vs RID 发布） | 已写入 §6.1-F2 |
| D9 | `IRemoteOptionSource` 空集合语义已核实安全（仅设计器使用） | 已关闭 |
| D10 | 平台自带 5 个执行器只归属 JobWorker，执行器程序集改为按端声明 | 已写入 §4.4-6（评审后补记） |
| D11 | AiWorker 引用面仍含聊天/Office 代码，拆 `MudAdmin.Ai` / `MudAdmin.Documents` 列为可选批次 5 | 已写入 §4.1 备注（评审后补记） |
| D12 | 本地 ONNX 只保留 OCR 抽取链路；删除本地 ONNX 重排（`OnnxRerankClient` + 路由 + 7 个配置键 + 校验块），重排统一走远程 `/rerank`；不接第三方 OCR | **已确认**（2026-12-11）；终审核对：代码层已全部落地，仅剩文案收尾，见 §10.6 |
| D13 | Hosting 端口兜底新增第 4 个 Null：`NullNativePushSender`（`IMessageService → NativePushMessageService` 的构造闭包需要，真实实现 `NativePushSenderRouter` 留在 Platform） | **已写入 §4.3 / §9.3.3**（评审 F6/A6） |
| D14 | 产物与 OCR 模型数字更新为 2026-12-11 实测口径（单 TFM 993 MB / 模型 ≈350 MB / Debug 双 TFM 2,003 MB / onnxruntime 0） | 已写入 §1（F7） |
| D15 | AiWorker 心跳 `role=ai-worker` 时管理端计数语义：接受「不计入 `workerOnlineCount`」为已知偏差；FR-6.15 增列 AI 执行端状态位为可选优化 | **已决定并落地（批次 4，A8）**：采用 `role=ai-worker`，`workerOnlineCount` 仍只统计 `role=worker`；FR-6.13/6.15 已注明该口径，AI 执行端状态位列为可选优化（本批未做） |
| D16 | JobWorker appsettings 显式声明 `SchedulerName=mudadmin`（`TablePrefix` 保持 `QRTZ_`），`config.manifest.json` 登记 `Scheduling:SchedulerName`/`TablePrefix` | **已落地（批次 4，F6）**：JobWorker / AiWorker appsettings 均显式声明 SchedulerName / TablePrefix / InstanceRole，Api 主调度器同名同前缀；manifest 三宿主条目已登记 |
| D17 | AppHost 增补两 worker 存活探针（或升级说明写明以进程存活 + 心跳为准） | **已落地（批次 4，F8）**：AppHost 编排 Api / JobWorker / AiWorker 三个项目并注入依赖；两个执行端无 HTTP 端点，不加就绪探针，以进程存活 + 心跳为准（`backend/README.md` §执行端部署与配置分发） |
| D18 | 白名单事实来源门禁化：执行端引用面/事件归属门禁从 csproj 与 Program.cs 提取，禁止硬编码清单 | 已写入 §9.7 备注（C11） |
| D19 | 模块三拆的 GlobalUsings / 包补齐项收敛到 `Directory.Build.props` 通配 | **已落地（批次 3 收尾）**：新增 `backend/modules/Directory.Build.props`（公共 5 项 global using + `*.Core` 条件注入 8 个公共包）+ Demo/Workflow 模块级 props 承载差异项；删除 6 份重复 `GlobalUsings.cs`，四个 Core csproj 只保留模块特有包 |
| D20 | `backend/AGENTS.md` 增补 `MudAdmin.Infrastructure.Hosting` 分层定位 | **已落地（批次 2）**（目录树/分层图/分层表已补行，见 `backend/AGENTS.md`） |
| D21 | §10 由「代码删除」降级为「纯文档/i18n 清理」（3 处 i18n + 需求 FR-3.8 + README 一行），不再单列为实施批次 | 已写入 §10.6 |
| D22 | 实施期三类「注册面」修正：① 具名 Quartz 调度器需补非键控 `ISchedulerFactory` 转发（§4.4-7）；② 执行端跳过 Application 校验器扫描（`AddMudAdminApplication(registerValidators: false)`，§4.2）；③ 文档中心两个知识库只读端口在 JobWorker 用 AiKnowledge 真实适配器、导入授权器与文本抽取用 Null（§4.3）。另 `DiSmokeTests.核心组合不应注册模块服务` 的缺失判定改为「解析抛异常同义于未注册」 | **已落地（批次 2）** |
| D23 | 测试组合同步（拆分副作用）：① 模拟 Web/执行端的测试宿主显式调用 `AddMudAdminStorage`；② 调度冒烟显式传入 `typeof(SchedulingExtensions).Assembly`（平台 5 个执行器不再由装配隐式追加，§4.4-6/C9）；③ `JobWorkerDiSmokeTests` 改 `[SkippableFact]` + `Skip.If`，TFM 从 `AppContext.BaseDirectory` 输出目录段推导（testhost 的 `TargetFrameworkName` 不代表被测程序集，评审 Q1） | **已落地（批次 2）** |

---

## 8. 已确认决策与剩余待办

| 事项 | 结论 |
| --- | --- |
| 模块拆分粒度 | **维持既定三拆（Core / Api / Jobs）**，不采纳 A1 的两拆建议（理由见 §6.2-A1，落地见 §9.4） |
| 批次 0 的 Outbox 改动 | **接受**。执行端关闭中继、Api 独占中继；Api 停机期间执行端写出的事件**积压但不丢**（行保持 `Pending`，Api 恢复后由中继补派）。改动点见 §9.6 |
| 本地 ONNX 运行范围 | **只保留 OCR 抽取链路**（OCR/版面/表格/印章/方向/展平，进程内、模型随包内置）；**删除本地 ONNX 重排**，重排统一走远程 OpenAI 兼容 `/rerank`；不接第三方 OCR。落地见 §10 |
| `docs/需求说明-01` FR-6 修订稿 | **已完成**（D6，批次 4 同批）：FR-6.2 双执行端职责、FR-6.13/6.15 实例角色与 `workerOnlineCount` 口径、FR-6.17 启动引导与产物、FR-6.18 日志；前端 `roleAiWorker` 与 `workerStatus` 文案双语同步（复核见 §11.1） |

---

## 9. 实施细节（研发可直接照做）

### 9.0 总原则（先读这段）

1. **命名空间一律不改，只改程序集名**（程序集名 = csproj 文件名）。所有 `namespace MudAdmin.*` 保持原样。理由与例外见 §9.2。
2. **模块目录名不变**，一个模块目录内放三个 csproj（`Core/` `Api/` `Jobs/`）。
3. **迁移用 `git mv`** 保留历史；每个批次单独提交，批次内不混入功能改动。
4. **门禁必须与代码同批改完**（清单见 §9.7），否则 `gate.ps1` 必红；本机无 pwsh，按 §9.8 的命令清单手工分步执行。
5. 任何一步出现「编译期找不到类型」，先怀疑**引用面**（csproj），不要改命名空间。

### 9.1 项目清单与目录布局

#### 9.1.1 新建项目（16 个）

| 类别 | 路径 | 说明 |
| --- | --- | --- |
| framework | `backend/framework/MudAdmin.Platform.Scheduling/MudAdmin.Platform.Scheduling.csproj` | Quartz 装配 + 执行器 + 语义组件 + 平台 5 个清理 Job |
| framework | `backend/framework/MudAdmin.Platform.Storage/MudAdmin.Platform.Storage.csproj` | OSS provider / `KnowledgeFileStore` / `StoredFileReader` / 翻译缓存失效 |
| framework | `backend/framework/MudAdmin.Infrastructure.Hosting/MudAdmin.Infrastructure.Hosting.csproj` | 配置加载与一致性校验、可观测、权限内核、端口兜底、执行端组合根 |
| modules | `backend/modules/MudAdmin.Modules.{Demo,Workflow,DocumentLibrary,AiKnowledge}/Core/MudAdmin.Modules.X.Core.csproj` | 4 个 |
| modules | `backend/modules/MudAdmin.Modules.{Demo,Workflow,DocumentLibrary,AiKnowledge}/Api/MudAdmin.Modules.X.Api.csproj` | 4 个 |
| modules | `backend/modules/MudAdmin.Modules.{Demo,Workflow,DocumentLibrary,AiKnowledge}/Jobs/MudAdmin.Modules.X.Jobs.csproj` | 4 个 |
| hosts | `backend/hosts/MudAdmin.AiWorker/MudAdmin.AiWorker.csproj` | AI 索引执行端 |

#### 9.1.2 删除项目（4 个）

`backend/modules/MudAdmin.Modules.{Demo,Workflow,DocumentLibrary,AiKnowledge}/MudAdmin.Modules.X.csproj`（模块目录本身保留，作为三个子项目的容器）。

#### 9.1.3 为什么用嵌套目录而不是平铺

`tests/MudAdmin.ArchTests/TestSuiteManifestArchitectureTests.cs:46-64`（`每个业务模块必须有配套测试工程`）枚举 `backend/modules` 的**顶层目录**并要求存在 `tests/<目录名>.Tests.csproj`。平铺 12 个目录会强制补 12 个测试工程；嵌套布局保持 4 个顶层目录，测试工程数量与名称不变（`tests/MudAdmin.Modules.X.Tests`）。

#### 9.1.4 `backend/MudAdmin.slnx` 目标内容

```xml
<Solution>
  <Folder Name="/hosts/">
    <Project Path="hosts/MudAdmin.AiWorker/MudAdmin.AiWorker.csproj" />
    <Project Path="hosts/MudAdmin.Api/MudAdmin.Api.csproj" />
    <Project Path="hosts/MudAdmin.AppHost/MudAdmin.AppHost.csproj" />
    <Project Path="hosts/MudAdmin.JobWorker/MudAdmin.JobWorker.csproj" />
  </Folder>
  <Folder Name="/modules/">
    <Project Path="modules/MudAdmin.Modules.AiKnowledge/Api/MudAdmin.Modules.AiKnowledge.Api.csproj" />
    <Project Path="modules/MudAdmin.Modules.AiKnowledge/Core/MudAdmin.Modules.AiKnowledge.Core.csproj" />
    <Project Path="modules/MudAdmin.Modules.AiKnowledge/Jobs/MudAdmin.Modules.AiKnowledge.Jobs.csproj" />
    <!-- Demo / DocumentLibrary / Workflow 同构，共 12 条 -->
  </Folder>
  <Folder Name="/framework/">
    <!-- 现有 12 个 + 以下 3 个 -->
    <Project Path="framework/MudAdmin.Infrastructure.Hosting/MudAdmin.Infrastructure.Hosting.csproj" />
    <Project Path="framework/MudAdmin.Platform.Scheduling/MudAdmin.Platform.Scheduling.csproj" />
    <Project Path="framework/MudAdmin.Platform.Storage/MudAdmin.Platform.Storage.csproj" />
  </Folder>
  <Folder Name="/solution/"> … 不变 … </Folder>
  <Folder Name="/tests/"> … 不变（若新增测试工程必须同步登记） … </Folder>
</Solution>
```

### 9.2 命名空间与程序集名处理

#### 9.2.1 规则

1. **命名空间一个都不改。** 包括：Workflow 里 79 个「命名空间 ≠ 目录」的文件（扁平 `MudAdmin.Modules.Workflow.Application`）、DocumentLibrary 的 `MudAdmin.Modules.DocumentLibrary.EventHandlers`、Jobs 的 `MudAdmin.Modules.X.Jobs`、Controllers 的 `MudAdmin.Modules.X.Controllers`。
   理由：① 门禁按命名空间前缀判定（`DependencyTests` 的 `root + ".Application"` / `root + ".Domain"`、`ControllerTypes()` 的 `.Controllers`、`WorkflowStructureArchitectureTests.cs:113` 精确匹配 `MudAdmin.Modules.Workflow.Application`）；② 类型全名会进 Outbox 序列化、OpenAPI schema、日志与前端契约，改名等于全链路改名。
2. **只改程序集名**（csproj 文件名），`RootNamespace` 保持 `MudAdmin.Modules.X`（避免日后新文件默认命名空间漂移）。
3. **不新增/不删除 `global using`**（已被 D19 演进）：批次 3 实施时 `GlobalUsings.cs` 按程序集复制；收尾时按 C12/D19 收敛为 `modules/Directory.Build.props` 通配注入公共项 + 模块级差异，6 份重复文件已删除（见 D19）。
4. **`InternalsVisibleTo` 跟着类型走**：Workflow.Core 保留 `MudAdmin.Modules.Workflow.Tests`；AiKnowledge.Core 保留 `MudAdmin.Modules.AiKnowledge.Tests`；Platform 的三条（`MudAdmin.UnitTests` / `MudAdmin.Modules.Demo.Tests` / `MudAdmin.ArchTests`）按类型落点迁到 Scheduling / Storage / Platform；Infrastructure 的四条（UnitTests / ContractTests / IntegrationTests / `MudAdmin.Modules.Workflow.Tests`）迁到 Hosting。
5. **「命名空间 ≠ 程序集名」是本次拆分的既定结果**，不视为违规（现有 Workflow 已有 79 个先例）。

#### 9.2.2 命名空间 → 程序集对照（示例）

| 类型（命名空间不变） | 拆分前程序集 | 拆分后程序集 |
| --- | --- | --- |
| `MudAdmin.Modules.Workflow.Application.*` / `.Domain.*` / `.Persistence.*` / `.ReadModels.*` / `.Dtos.*` / `.Install.*` | `MudAdmin.Modules.Workflow` | `MudAdmin.Modules.Workflow.Core` |
| `MudAdmin.Modules.Workflow.Controllers.*` | 同上 | `MudAdmin.Modules.Workflow.Api` |
| `MudAdmin.Modules.Workflow.Jobs.*` | 同上 | `MudAdmin.Modules.Workflow.Jobs` |
| `MudAdmin.Platform.Scheduling.*` / `MudAdmin.Platform.Scheduling.Semantics.*` / `MudAdmin.Platform.Health`（`RabbitMqHealthCheck`） | `MudAdmin.Platform` | `MudAdmin.Platform.Scheduling` |
| `MudAdmin.Platform.Storage.*` / `MudAdmin.Platform.Serialization.Translation`（仅 `TranslationCacheInvalidator`） | `MudAdmin.Platform` | `MudAdmin.Platform.Storage` |
| `MudAdmin.Infrastructure.Configuration.*` / `.Observability.*` / `.Context.*` / `.Hosting.*` / `.Push.*` / `.Permissions.*` | `MudAdmin.Infrastructure` | `MudAdmin.Infrastructure.Hosting` |
| `MudAdmin.Infrastructure.Install.*` | `MudAdmin.Infrastructure` | 不变（仅 Web 组合根） |

#### 9.2.3 程序集名变化必须同步的 8 处

| # | 位置 | 现状 | 改成 |
| --- | --- | --- | --- |
| 1 | `framework/MudAdmin.Infrastructure/Install/InstallSeedCatalog.cs:47-52` | `IsModuleEnabled` 精确匹配 `MudAdmin.Modules.{ModuleName}` | 接受 `MudAdmin.Modules.{ModuleName}` **或** `MudAdmin.Modules.{ModuleName}.Core`；`IInstallSeedContributor.cs:10-11` 注释同步 |
| 2 | `tests/MudAdmin.ArchTests/MenuI18nSeedArchitectureTests.cs:48-53` | `typeof(DocumentLibraryModule).Assembly` + `Assembly.Load("MudAdmin.Modules.Workflow")` | `MudAdmin.Modules.DocumentLibrary.Core` / `Assembly.Load("MudAdmin.Modules.Workflow.Core")` |
| 3 | `tests/MudAdmin.ArchTests/WorkflowStructureArchitectureTests.cs:160` | `ModuleAssemblies.FirstOrDefault(a => a.GetName().Name == ModuleName)` | 匹配 `ModuleName + ".Core"` |
| 4 | `tests/MudAdmin.ArchTests/SchedulingConfigArchitectureTests.cs` | `AllKnownExecutors()` 用 `typeof(WorkflowModule).Assembly` 等；`数据库方言驱动必须在FreeSql与Quartz之间统一` 用 `ReadCsproj(root, "MudAdmin.Platform")` | 执行器改用各模块 `.Jobs` 程序集 + `MudAdmin.Platform.Scheduling`；csproj 断言改读 `MudAdmin.Platform.Scheduling`；`HostConfigFiles()` 增 `hosts/MudAdmin.AiWorker/appsettings.json` |
| 5 | `tests/MudAdmin.ArchTests/AuthorizationArchitectureTests.cs:17-23` | 控制器程序集 = `DemoModule.Assembly` / `DocumentLibraryModule.Assembly` / `WorkflowModule.Assembly` | 改 `.Api` 程序集（`XxxApiModule.Assembly`） |
| 6 | `tests/MudAdmin.ArchTests/OperLogDeclarationArchitectureTests.cs:209-217` | `typeof(AiKnowledgeModule).Assembly` / `DocumentLibraryModule.Assembly` | 改 `.Api` 程序集 |
| 7 | `tests/MudAdmin.ArchTests/TranslationArchitectureTests.cs:20-28` | `DemoModule.Assembly` / `WorkflowModule.Assembly` | 改 `.Core` 程序集 |
| 8 | 三个宿主 `Program.cs` | `moduleAssemblies` 清单 / `AddApplicationPart(XxxModule.Assembly)` / `AddMudAdminScheduling(..., moduleAssemblies)` | 见 §9.5 |

`DependencyTests` / `InfrastructureBoundaryTests` 的模块发现逻辑改造见 §9.7。

### 9.3 framework 拆分（文件级）

#### 9.3.0 三个新工程的公共事项

1. **`GlobalUsings.cs` 必须复制**：`framework/MudAdmin.Platform/GlobalUsings.cs`（`FreeSql` / `Mediator` / `Microsoft.Extensions.{Configuration,DependencyInjection,DependencyInjection.Extensions,Logging,Options}` / `MudAdmin.Api.Contracts.{Integration,Scheduling}` / `MudAdmin.Infrastructure.Abstractions.{Scheduling,Translation}` / `MudAdmin.SharedKernel.{Attributes,Domain,Exceptions,Options}` / `IUnitOfWork` 别名）是隐式依赖，迁走的文件靠它编译；`MudAdmin.Infrastructure` 若有同类文件同理复制到 Hosting。
2. **字段加密必须下沉**（否则执行端会被迫引用 `MudAdmin.Platform` 其余部分）：`Serialization/Encryption/**`（`EncryptorManager` / `EncryptFieldAop` / `EncryptContext` / `CryptoCodec` / `IEncryptor` / `Encryptors/*`）迁到 `MudAdmin.Infrastructure.Hosting`（命名空间保持 `MudAdmin.Platform.Serialization.Encryption`），包需求 `FreeSql`（`FreeSql.Aop`）+ `BouncyCastle.Cryptography`（SM2/SM4/RSA）。
   原因：`InfrastructureExtensions.cs:70-77` 在 `Encryption:Enabled=true` 时把 `EncryptFieldAop.Register(fsql, EncryptorManager)` 挂到 FreeSql，**三个宿主都要**（`JobWorkerDiSmokeTests` 就注入了 `Encryption__Password`）。`AddMudAdminPlatform` 的 `:113-121`（选项绑定 + `Validate()` + `AddSingleton<EncryptorManager>()`）随之迁到 Hosting 的组合根方法。
   受影响测试：`UnitTests/EncryptFieldTests.cs`、`UnitTests/AiModelEncryptionTests.cs`、`Modules.AiKnowledge.Tests/AiMcpServerSqliteTests.cs`、`Modules.Workflow.Tests/Install/WorkflowSeedDatabase.cs`（引用了加密类型，命名空间不变，只需保证测试工程引用到 Hosting）；`Modules.Demo.Tests/TransactionEventDispatchTests.cs:48-51` 只写 `Encryption:Enabled/Password` 配置、走 `AddMudAdminInfrastructure`，不引用类型，无需改动（前提是 Web 组合根仍然注册 AOP）。
   `MudAdmin.Platform` 侧只剩 `PlatformServiceCollectionExtensions.cs:113-121` 需要删（已 grep 核实：Platform 内除加密目录外只有这一处引用加密类型）。
3. **`NullIntegrationEventTransport` 留在 `MudAdmin.Platform`**：`DependencyTests.集成事件传输实现必须位于基础设施层` 断言「实现必须在 Platform 程序集且命名空间为 `MudAdmin.Platform.Messaging`」，迁到 Hosting 会直接红。执行端**不注册**它，靠 `DomainEventOutboxDispatcher` 构造函数的 `IIntegrationEventTransport? integrationTransport = null` 可选参数（现状即可解析）。

#### 9.3.1 `MudAdmin.Platform.Scheduling`

**迁入文件**（`git mv`，命名空间不变）

```
framework/MudAdmin.Platform/Scheduling/**                      → Platform.Scheduling/Scheduling/**
  BroadcastRouterBase.cs  BroadcastSubscriptionService.cs  JobAuditTriggerListener.cs
  JobExecutorRegistry.cs  JobLogCleanJob.cs  JobSchedulerBootstrap.cs  OperLogCleanJob.cs
  AiChatSessionCleanJob.cs  AiAgentMemoryCleanJob.cs  LoginInfoCleanJob.cs
  QuartzSchemaInitializer.cs  QuartzScripts.cs  RabbitMqBroadcastRouter.cs
  SchedulingExtensions.cs  SchedulingOptionsValidator.cs  SysJobLogWriter.cs
  Semantics/{ExponentialBackoffJobRetryPolicy, InProcessBroadcastRouter, InProcessMapReduceExecutor,
             RedisInstanceRegistry, SingleInstanceRegistry}.cs
framework/MudAdmin.Platform/Health/RabbitMqHealthCheck.cs       → Platform.Scheduling/Health/RabbitMqHealthCheck.cs
```

**csproj 要点**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <RootNamespace>MudAdmin.Platform.Scheduling</RootNamespace>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\MudAdmin.SharedKernel\MudAdmin.SharedKernel.csproj" />
    <ProjectReference Include="..\MudAdmin.Api.Contracts\MudAdmin.Api.Contracts.csproj" />
    <ProjectReference Include="..\MudAdmin.Domain\MudAdmin.Domain.csproj" />
    <ProjectReference Include="..\MudAdmin.Application\MudAdmin.Application.csproj" />
    <ProjectReference Include="..\MudAdmin.Infrastructure.Abstractions\MudAdmin.Infrastructure.Abstractions.csproj" />
  </ItemGroup>
  <ItemGroup>
    <PackageReference Include="Quartz" />
    <PackageReference Include="Quartz.Extensions.Hosting" />
    <PackageReference Include="Quartz.Serialization.Json" />
    <PackageReference Include="Microsoft.Data.Sqlite" />
    <PackageReference Include="MySqlConnector" />
    <PackageReference Include="RabbitMQ.Client" />
    <PackageReference Include="Microsoft.Extensions.Diagnostics.HealthChecks" />
    <PackageReference Include="Microsoft.Extensions.Configuration" />
    <PackageReference Include="Microsoft.Extensions.Options.ConfigurationExtensions" />
    <PackageReference Include="FreeSql" />          <!-- QuartzSchemaInitializer 建表自愈 -->
    <PackageReference Include="Mediator.Abstractions" />
  </ItemGroup>
  <!-- LogicalName 必须保持不变：InstallService.Quartz.cs 按该名字读取内嵌脚本 -->
  <ItemGroup>
    <EmbeddedResource Include="..\..\..\db\quartz\*.sql"
                      LogicalName="MudAdmin.Infrastructure.Install.Quartz.%(Filename)%(Extension)" />
  </ItemGroup>
  <ItemGroup>
    <InternalsVisibleTo Include="MudAdmin.UnitTests" />
    <InternalsVisibleTo Include="MudAdmin.Modules.Demo.Tests" />
    <InternalsVisibleTo Include="MudAdmin.ArchTests" />
  </ItemGroup>
</Project>
```

**注册方法改造**（`SchedulingExtensions.cs`）

| 改动 | 说明 |
| --- | --- |
| 删除 `:54-55` 的 `executorAssemblies.Append(typeof(SchedulingExtensions).Assembly)` | 执行器程序集**全部由宿主显式传入**（§4.4-6）；JobWorker 传平台程序集，AiWorker 不传 |
| 新增 `IJobLogWriter → SysJobLogWriter` 注册 | 从 `PlatformServiceCollectionExtensions.cs:135` 迁入（执行器基类依赖该端口） |
| `services.AddQuartz(q => …)`（`:100`）改为具名 scheduler | `services.AddQuartz(schedulerName, q => …)`；`QuartzJobScheduler`（`:192`）改为注入 `ISchedulerFactory` 后 `GetScheduler(name)`；`AddQuartzHostedService` 同步具名 |
| `SchedulingOptionsValidator` | 增加「`Scheduling:Jobs[].Type` 必须存在于本端 `IJobExecutorRegistry`」与「`SchedulerName`/`TablePrefix` 必填且两端不得同名」校验 |
| `IInstanceRegistry` 心跳 | 增 scheduler 维度（§4.4-5） |

**`MudAdmin.Platform` 侧删除**：`Scheduling/**`、`Health/RabbitMqHealthCheck.cs`、`PlatformServiceCollectionExtensions.cs:135`、内嵌 `db/quartz/*.sql` 的 `EmbeddedResource`（迁到新 csproj）；同步从 `MudAdmin.Platform.csproj` 移除 `Quartz` / `Quartz.Extensions.Hosting` / `Quartz.Serialization.Json` / `Microsoft.Data.Sqlite` / `MySqlConnector` / `RabbitMQ.Client` / `Microsoft.Extensions.Diagnostics.HealthChecks`（`RabbitMqHealthCheck` 已迁走）与 `AWSSDK.S3`（Storage 迁走）。`FreeSql` 与 `BouncyCastle.Cryptography` 随加密下沉到 Hosting 一并移除（若剩余代码仍有引用，以编译结果为准再删）。**包删掉后必须同步 `InfrastructureBoundaryTests.PackageFamilies` 的 Owners**（§9.7）。

#### 9.3.2 `MudAdmin.Platform.Storage`

**迁入文件**

```
framework/MudAdmin.Platform/Storage/**                                  → Platform.Storage/Storage/**
  KnowledgeFileStore.cs  LocalOssStorageProvider.cs  OssProviderResolver.cs
  OssStorageStartupDiagnostics.cs  S3OssStorageProvider.cs  StoredFileReader.cs
framework/MudAdmin.Platform/Serialization/Translation/TranslationCacheInvalidator.cs
                                                                        → Platform.Storage/Serialization/Translation/TranslationCacheInvalidator.cs
```

**新注册方法 `AddMudAdminStorage`**（从 `PlatformServiceCollectionExtensions.cs:56-81` 与 `:126` 整段迁出，逻辑一字不改）

```csharp
public static IServiceCollection AddMudAdminStorage(this IServiceCollection services, IConfiguration configuration)
{
    services.Configure<OssOptions>(configuration.GetSection("Oss"));
    services.AddOptions<OssOptions>().PostConfigure<IHostEnvironment>((oss, env) => { /* 原样 */ });
    services.AddHostedService<OssStorageStartupDiagnostics>();
    services.AddSingleton<LocalOssStorageProvider>();
    services.AddSingleton<IOssStorageProvider>(sp => sp.GetRequiredService<LocalOssStorageProvider>());
    services.AddScoped<IKnowledgeFileStore, KnowledgeFileStore>();
    services.AddScoped<IOssProviderResolver, OssProviderResolver>();
    services.AddScoped<IStoredFileReader, StoredFileReader>();
    services.AddSingleton<ITranslationCacheInvalidator, TranslationCacheInvalidator>();
    return services;
}
```

**依赖方向（已核实）**：`OssUrlTranslationProvider` 只依赖 Contracts 的 `ITranslationLookupStore` / `ICacheStore`，**不依赖 Storage 类型** ⇒ `MudAdmin.Platform`（其余）不需要引用 `MudAdmin.Platform.Storage`，两者互不引用。三个宿主各自显式调用 `AddMudAdminStorage`。

**包**：`AWSSDK.S3`、`Microsoft.Extensions.Configuration`、`Microsoft.Extensions.Options.ConfigurationExtensions`、`Microsoft.Extensions.Hosting.Abstractions`（`IHostEnvironment`）、`Mediator.Abstractions`（按编译收敛）。**不要**引入 `FreeSql`（`OssProviderResolver` 走 Application 端口 `ISysOssRepository`）。

#### 9.3.3 `MudAdmin.Infrastructure.Hosting`

**迁入文件**

```
framework/MudAdmin.Infrastructure/Configuration/**   → Hosting/Configuration/**   （配置加载 + ConfigConsistencyValidator）
framework/MudAdmin.Infrastructure/Observability/**   → Hosting/Observability/**
framework/MudAdmin.Infrastructure/Context/**         → Hosting/Context/**          （NullClientInfo 等）
framework/MudAdmin.Infrastructure/Hosting/**         → Hosting/Hosting/**          （NullHostingPorts.cs：4 个 Null 端口，另新增 3 个，见 §4.3）
framework/MudAdmin.Infrastructure/Push/**            → Hosting/Push/**             （NullPushSessionManager）
framework/MudAdmin.Infrastructure/Permissions/**     → Hosting/Permissions/**      （资源级授权内核）
framework/MudAdmin.Identity/Context/CurrentUserAccessor.cs → Hosting/Context/CurrentUserAccessor.cs
framework/MudAdmin.Platform/Serialization/Encryption/**    → Hosting/Serialization/Encryption/**   （见 §9.3.0-2）
```

> `Permissions/**` 必须下沉：模块 Core 直接依赖 `IResourceAccessContextFactory`（`DocumentLibrary/Persistence/DocumentAccessChecker.cs:27`、`Workflow/Persistence/WorkflowStartAuthorizer.cs:19`、`AiKnowledge/Application/AccessControl/AiKnowledgeAccessGuard.cs:57`），执行端白名单里的 Handler 需要它可解析。
> `CurrentUserAccessor` 命名空间保持 `MudAdmin.Identity` 不变（只读 `CurrentUserAmbient`，零依赖）；`AddMudAdminIdentity` 删除 `ICurrentUser` 注册，改由 `AddMudAdminInfrastructure` 与 `AddMudAdminWorkerInfrastructure` 各自 `TryAddSingleton<ICurrentUser, CurrentUserAccessor>()`。

**新增执行端组合根**

```csharp
public static IServiceCollection AddMudAdminWorkerInfrastructure(this IServiceCollection services,
    IConfiguration configuration, Assembly[]? moduleAssemblies = null)
{
    services.TryAddSingleton(TimeProvider.System);
    services.Configure<DisplayOptions>(configuration.GetSection(DisplayOptions.SectionName));
    services.Configure<OperLogOptions>(configuration.GetSection(OperLogOptions.SectionName));
    // 权限内核（原 InfrastructureExtensions.cs:64-66）
    services.AddSingleton<IResourceAccessCatalog, ResourceAccessCatalog>();
    services.AddScoped<IResourceAccessContextFactory, ResourceAccessContextFactory>();
    services.AddHostedService<ResourceAccessValidationHostedService>();
    // 字段加密（原 AddMudAdminPlatform:113-121 + InfrastructureExtensions:70-77）：三宿主共用
    services.Configure<EncryptionOptions>(configuration.GetSection("Encryption"));
    var encryption = configuration.GetSection("Encryption").Get<EncryptionOptions>() ?? new EncryptionOptions();
    if (encryption.Enabled)
    {
        encryption.Validate();
    }

    services.AddSingleton<EncryptorManager>();
    // 持久化 + 缓存（Identity / Platform 其余 / Documents / Ai 一律不装）
    services.AddMudAdminPersistence(configuration, moduleAssemblies,
        postBuild: encryption.Enabled
            ? (fsql, sp) => EncryptFieldAop.Register(fsql, sp.GetRequiredService<EncryptorManager>())
            : null,
        registerOutboxRelay: false);                    // §9.6.3
    services.AddMudAdminRedis(configuration);
    // 存储能力由各宿主显式调用 AddMudAdminStorage（Hosting 不引用 Platform.Storage，见下）
    // 端口兜底（集中地，替代散落 Null）
    services.TryAddSingleton<ICurrentUser, CurrentUserAccessor>();
    services.TryAddSingleton<IClientInfo, NullClientInfo>();
    services.TryAddSingleton<IPushSessionManager, NullPushSessionManager>();
    services.TryAddSingleton<IAiModelRegistry, NullAiModelRegistry>();
    services.TryAddSingleton<IExcelImporter, NullExcelImporter>();
    services.TryAddSingleton<IDocumentRenderer, NullDocumentRenderer>();
    services.TryAddScoped<IFormSchemaGenerator, NullFormSchemaGenerator>();
    // 新增 4 个：原先由 Identity / Documents / Platform 提供真实实现（§4.3，评审 F6/A6）
    services.TryAddSingleton<IPasswordVerifier, NullPasswordVerifier>();
    services.TryAddSingleton<IExcelExporter, NullExcelExporter>();
    services.TryAddSingleton<IDocumentDocxGenerator, NullDocumentDocxGenerator>();
    services.TryAddSingleton<INativePushSender, NullNativePushSender>();   // NativePushMessageService 构造闭包需要；真实实现留在 Platform
    // 跨模块消息与取号（原 InfrastructureExtensions.cs:90-94，实现都在 MudAdmin.Application，无需迁文件）：
    // Workflow / DocumentLibrary / AiKnowledge 的 Core Handler 直接注入这两个端口
    services.AddScoped<SysMessageService>();
    services.AddScoped<IMessageService, NativePushMessageService>();
    services.AddScoped<IBillCodeGenerator, BillCodeGenerator>();
    return services;
}
```

> **为什么必须带上消息与取号**：`Workflow/Application/Forms/FlowFormCommands.cs:308`、`Workflow/Application/Engine/WorkflowNotifier.cs:20`、`Workflow/Application/Engine/CcNodeHandler.cs:23`、`Workflow/Application/Engine/WorkflowTimeoutPolicy.cs:22`、`Workflow/Application/Configuration/WorkflowAutomationExecutor.cs:21`、`DocumentLibrary/Application/DocumentCommandHandlers.cs:28`、`AiKnowledge/Application/Commands/AiKnowledgeCommands.cs:67` 等**都在 Core**（不在 Controllers），执行端白名单里的 Handler 会直接注入 `IBillCodeGenerator` / `IMessageService`。三个实现类都在 `MudAdmin.Application/System/`，只需注册、不需迁文件。
> `AddMudAdminAiAssets(...)`（注册 AI 资产持久化端口）**原方案判定不进 worker 组合根，实施后被推翻**（§11-R3）：JobWorker 的技能包回收任务 `SkillPackageRecycleJob`（位于宿主程序集）必须解析 `ISysAiSkillPackageRepository`，AiWorker 的 AiKnowledge 读模型也直接依赖该端口。落地方式：两个执行端各调 `AddMudAdminAiAssets(AiAssetSeedBundle.Empty)`——只注册端口，不带任何安装期种子；种子声明（`AiAssetInstallSeeds.Assets`，位于 Web 组合根的 `Install/InstallSeedData.cs`）仍只在 Api 装配。执行端不参与安装，无需迁移种子类。

**csproj 要点**（照 `MudAdmin.Infrastructure.csproj` 裁剪）

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <RootNamespace>MudAdmin.Infrastructure</RootNamespace>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\MudAdmin.SharedKernel\MudAdmin.SharedKernel.csproj" />
    <ProjectReference Include="..\MudAdmin.Api.Contracts\MudAdmin.Api.Contracts.csproj" />
    <ProjectReference Include="..\MudAdmin.Domain\MudAdmin.Domain.csproj" />
    <ProjectReference Include="..\MudAdmin.Application\MudAdmin.Application.csproj" />
    <ProjectReference Include="..\MudAdmin.Infrastructure.Abstractions\MudAdmin.Infrastructure.Abstractions.csproj" />
    <ProjectReference Include="..\MudAdmin.Persistence.FreeSql\MudAdmin.Persistence.FreeSql.csproj" />
    <ProjectReference Include="..\MudAdmin.Caching.Redis\MudAdmin.Caching.Redis.csproj" />
    <!-- 不得引用 Identity / Platform / Platform.Storage / Documents / Ai -->
  </ItemGroup>
  <ItemGroup>
    <PackageReference Include="FreeSql" />                       <!-- EncryptFieldAop -->
    <PackageReference Include="BouncyCastle.Cryptography" />     <!-- 字段加密 SM2/SM4/RSA -->
    <PackageReference Include="Microsoft.Extensions.Configuration" />
    <PackageReference Include="Microsoft.Extensions.Configuration.Json" />
    <PackageReference Include="Microsoft.Extensions.Options.ConfigurationExtensions" />
    <PackageReference Include="OpenTelemetry" />                 <!-- 可观测：与原 Infrastructure 同一组 -->
    <PackageReference Include="OpenTelemetry.Extensions.Hosting" />
    <PackageReference Include="OpenTelemetry.Instrumentation.Http" />
    <PackageReference Include="OpenTelemetry.Instrumentation.Runtime" />
    <PackageReference Include="OpenTelemetry.Exporter.Console" />
    <PackageReference Include="OpenTelemetry.Exporter.OpenTelemetryProtocol" />
    <PackageReference Include="Serilog" />
  </ItemGroup>
  <ItemGroup>
    <InternalsVisibleTo Include="MudAdmin.UnitTests" />
    <InternalsVisibleTo Include="MudAdmin.ContractTests" />
    <InternalsVisibleTo Include="MudAdmin.IntegrationTests" />
    <InternalsVisibleTo Include="MudAdmin.Modules.Workflow.Tests" />
  </ItemGroup>
</Project>
```

> `AddMudAdminStorage` **不**放进 Hosting：存储是平台能力（Api 与两执行端都要），由三个宿主各自显式调用，避免 Hosting 反向依赖 `MudAdmin.Platform.Storage`。`AddMudAdminWorkerInfrastructure` 里的 `AddMudAdminPersistence` / `AddMudAdminRedis` 则通过上表的两个 ProjectReference 直接可用。

`MudAdmin.Infrastructure`（Web 组合根）改为：`AddMudAdminInfrastructure` = `AddMudAdminWorkerInfrastructure` 的超集（多装 Identity、Platform 其余、Install、消息服务、取号），并**引用** `MudAdmin.Infrastructure.Hosting`；`InfrastructureExtensions.cs:48-51` 的 4 个 Null 与 `:84-87` 的两个兜底从 Web 组合根删除（已集中在 Hosting）。

### 9.4 模块三拆（文件级）

#### 9.4.1 文件迁移表

| 模块 | Core | Api | Jobs |
| --- | --- | --- | --- |
| Demo | `Domain/`(2) `Application/`(3) `Persistence/`(2) `ReadModels/`(1) `Notifications/`(1) `Dtos/`(1) + `DemoModule.cs`（公共 using 由 `modules/Directory.Build.props` 注入） | `Controllers/`(4) + 新 `DemoApiModule.cs` | `Jobs/`(11，含 `BillDto.cs`) |
| Workflow | `Application/`(140) `ReadModels/`(52) `Domain/`(45) `Dtos/`(22) `Persistence/`(21) `Install/`(7) + `WorkflowModule.cs`（同上） | `Controllers/`(16) + 新 `WorkflowApiModule.cs` | `Jobs/`(3：`WorkflowTriggerJob` / `WorkflowEventTimerJob` / `WorkflowRetentionCleanJob`) |
| DocumentLibrary | `Application/`(10) `Domain/`(5) `Persistence/`(4) `ReadModels/`(3) `Events/`(2) `Install/`(1) `Dtos/`(1) + `DocumentLibraryModule.cs` | `Controllers/`(2) + 新 `DocumentLibraryApiModule.cs` | `Jobs/`(1：`DocumentCleanupJobs.cs`) |
| AiKnowledge | `Application/`(54) `Persistence/`(14) `Domain/`(10) `ReadModels/`(3) `Dtos/`(3) `Events/`(1) + `AiKnowledgeModule.cs` + `AiVectorStoreHealthCheck.cs` | `Controllers/`(3) + 新 `AiKnowledgeApiModule.cs` | `Jobs/`(3：`AiKnowledgeIndexJob` / `AiKnowledgeVectorSyncJob` / `AiKnowledgeVectorDeleteJob`) |

**已核实的前置事实**：`Microsoft.AspNetCore` 在模块里**只出现在 `Controllers/`**（25 个文件，其余 0 命中），因此 Core/Jobs 去掉 `FrameworkReference` 是安全的；`AiVectorStoreHealthCheck.cs` 只用 `Microsoft.Extensions.Diagnostics.HealthChecks`，随 Core 走。

#### 9.4.2 注册入口拆分

```csharp
// Core：现有 XxxModule 原样保留（全部 DI 注册不动），语义变为「Core 程序集」
public static class WorkflowModule
{
    public static Assembly Assembly => typeof(WorkflowModule).Assembly;   // = MudAdmin.Modules.Workflow.Core
    public static IServiceCollection AddMudAdminWorkflowModule(this IServiceCollection services, IConfiguration configuration) { /* 不变 */ }
}

// Api：新增，仅提供 ApplicationPart 入口
namespace MudAdmin.Modules.Workflow;
public static class WorkflowApiModule
{
    public static Assembly Assembly => typeof(WorkflowApiModule).Assembly;  // Controllers 所在程序集
}

// Jobs：新增，仅提供执行器程序集入口
namespace MudAdmin.Modules.Workflow.Jobs;
public static class WorkflowJobsModule
{
    public static Assembly Assembly => typeof(WorkflowJobsModule).Assembly;
}
```

宿主接线随之变成三段：`moduleAssemblies`（Core：实体映射 / 种子 / Mediator 白名单）、`AddApplicationPart(XxxApiModule.Assembly)`（仅 Api）、`AddMudAdminScheduling(..., XxxJobsModule.Assembly)`（执行器）。

#### 9.4.3 csproj 模板

**Core（以 Workflow 为例，路径深度 `modules/X/Core/` → `..\..\..\framework\`）**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <RootNamespace>MudAdmin.Modules.Workflow</RootNamespace>
  </PropertyGroup>
  <ItemGroup>
    <InternalsVisibleTo Include="MudAdmin.Modules.Workflow.Tests" />
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="..\..\..\framework\MudAdmin.SharedKernel\MudAdmin.SharedKernel.csproj" />
    <ProjectReference Include="..\..\..\framework\MudAdmin.Api.Contracts\MudAdmin.Api.Contracts.csproj" />
    <ProjectReference Include="..\..\..\framework\MudAdmin.Infrastructure.Abstractions\MudAdmin.Infrastructure.Abstractions.csproj" />
  </ItemGroup>
  <ItemGroup>
    <PackageReference Include="Mediator.Abstractions" />
    <PackageReference Include="FluentValidation" />
    <PackageReference Include="FluentValidation.DependencyInjectionExtensions" />
    <!-- 去掉 FrameworkReference 后必须显式补齐（原先靠 ASP.NET Core 共享框架传递） -->
    <PackageReference Include="Microsoft.Extensions.Logging.Abstractions" />
    <PackageReference Include="Microsoft.Extensions.Options" />
    <PackageReference Include="Microsoft.Extensions.Options.ConfigurationExtensions" />
    <PackageReference Include="Microsoft.Extensions.Configuration" />
    <PackageReference Include="Microsoft.Extensions.Configuration.Binder" />
    <PackageReference Include="Microsoft.Extensions.DependencyInjection.Abstractions" />
    <PackageReference Include="Microsoft.Extensions.Http" />                        <!-- 仅 Workflow / AiKnowledge -->
    <PackageReference Include="Microsoft.Extensions.Diagnostics.HealthChecks" />     <!-- 仅 AiKnowledge -->
    <PackageReference Include="Npgsql" />                                            <!-- 仅 AiKnowledge -->
    <PackageReference Include="Microsoft.ML.Tokenizers" />                           <!-- 仅 AiKnowledge -->
    <PackageReference Include="Microsoft.ML.Tokenizers.Data.Cl100kBase" />           <!-- 仅 AiKnowledge -->
  </ItemGroup>
</Project>
```

> 依据：模块非 Controllers 代码实际用到的 `Microsoft.Extensions.*` 命名空间只有 `Logging`(56) / `Options`(48) / `DependencyInjection`(11) / `Configuration`(4) / `Diagnostics.HealthChecks`(2)；`AddHttpClient` 需要 `Microsoft.Extensions.Http`。
> **禁止**在 Core/Jobs 里直接 `PackageReference` `Quartz`（`IJob` 经 `MudAdmin.Infrastructure.Abstractions` 传递）与 `FreeSql`（`global using FreeSql` 经 Abstractions 传递）——否则 `InfrastructureBoundaryTests.厂商包只能出现在唯一宿主` 直接红。

**Api**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <RootNamespace>MudAdmin.Modules.Workflow</RootNamespace>
  </PropertyGroup>
  <ItemGroup>
    <FrameworkReference Include="Microsoft.AspNetCore.App" />
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="..\Core\MudAdmin.Modules.Workflow.Core.csproj" />
  </ItemGroup>
</Project>
```

**Jobs**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <RootNamespace>MudAdmin.Modules.Workflow</RootNamespace>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\Core\MudAdmin.Modules.Workflow.Core.csproj" />
  </ItemGroup>
  <!-- 不加 Quartz 包：IJob / IJobExecutionContext 由 Abstractions 传递 -->
</Project>
```

**`backend/Directory.Packages.props` 必须新增的 `PackageVersion`**（`net10.0` 段 `10.0.15`、`net11.0` 段 `11.0.0`，两个 `ItemGroup` 都要加，否则 NU1008）：

```xml
<PackageVersion Include="Microsoft.Extensions.Configuration.Binder" Version="10.0.15" />
<PackageVersion Include="Microsoft.Extensions.DependencyInjection.Abstractions" Version="10.0.15" />
```

#### 9.4.4 引用路径同步

| 工程 | 改动 |
| --- | --- |
| `tests/MudAdmin.ArchTests/MudAdmin.ArchTests.csproj` | 显式引用 4 个模块的 Core / Api / Jobs（12 条），不再依赖 `hosts/MudAdmin.JobWorker` 的传递引用（JobWorker 拆分后不再引用全部模块） |
| `tests/MudAdmin.ContractTests/MudAdmin.ContractTests.csproj` | `modules/…DocumentLibrary/…csproj` → `Core` + `Api` |
| `tests/MudAdmin.IntegrationTests/MudAdmin.IntegrationTests.csproj` | `modules/…Workflow/…csproj` → `Core`（+ `Jobs` 若测执行器）；`ClientIdCheckMiddlewareTests.cs:25-26` 用的 `MudAdmin.Modules.*.Controllers` 命名空间需 `Api` 引用 |
| `tests/MudAdmin.Modules.X.Tests/*.csproj` | 引用改 `Core`（+ `Jobs` / `Api` 按需）；`AddMediator` 显式设 `options.Assemblies = [typeof(XxxModule)]`（Core，元素只接受 Type），否则源生成器扫不到/扫多 |
| `tools/AiVectorProviderSmoke/AiVectorProviderSmoke.csproj:16` | `modules/…AiKnowledge/…csproj` → `Core` |

### 9.5 宿主改造

#### 9.5.1 `MudAdmin.JobWorker`（改造后 `Program.cs` 关键段）

```csharp
// 删除：using MudAdmin.Ai; using MudAdmin.Documents; using MudAdmin.Modules.Demo;
using MudAdmin.Application;
using MudAdmin.Infrastructure.Hosting;           // 配置/可观测/执行端组合根
using MudAdmin.Modules.AiKnowledge;               // 仅文档中心只读适配器（§11-R2）
using MudAdmin.Modules.DocumentLibrary;           // Core 装配入口（命名空间不变）
using MudAdmin.Modules.DocumentLibrary.Jobs;
using MudAdmin.Modules.Workflow;
using MudAdmin.Modules.Workflow.Jobs;
using MudAdmin.Platform.Scheduling;
using MudAdmin.Platform.Storage;                  // AddMudAdminStorage

// …配置加载 / Serilog / ConfigureContainer / ConfigConsistencyValidator 保持不变…

builder.Services.AddMudAdminApplication(registerValidators: false);   // 跳过 Application 校验器（D22）
builder.Services.AddMediator(options =>
{
    // 元素类型是 Mediator.AssemblyReference，只接受 System.Type（隐式取 type.Assembly），见 §4.2
    options.Assemblies = [typeof(WorkflowModule), typeof(DocumentLibraryModule)];   // 注册面白名单
    options.ServiceLifetime = ServiceLifetime.Scoped;
    options.GenerateTypesAsInternal = false;
    options.NotificationPublisherType = typeof(IdempotentNotificationPublisher);
});

builder.Services.AddMudAdminDocumentLibraryModule(builder.Configuration);
builder.Services.AddMudAdminWorkflowModule(builder.Configuration);

// 文档中心跨模块只读适配器：回收站清理必须真实判断知识库引用（§4.3），只注册 Reader，不装配 AiKnowledge 的 Handler/Job
builder.Services.AddMudAdminAiKnowledgeDocumentReaders();

builder.Services.AddMudAdminWorkerInfrastructure(builder.Configuration,
    moduleAssemblies: [DocumentLibraryModule.Assembly, WorkflowModule.Assembly]);
builder.Services.AddMudAdminStorage(builder.Configuration);          // 回收站清理任务真实依赖（§6.1-F1）
builder.Services.AddMudAdminAiAssets(AiAssetSeedBundle.Empty);       // 技能包回收任务需要资产仓储端口（§11-R3）
builder.Services.AddMudAdminObservability(builder.Configuration, "mudadmin-jobworker");

// 执行器程序集显式传入：平台 5 个清理 Job 只属本端；宿主程序集自带 SkillPackageRecycleJob
builder.Services.AddMudAdminScheduling(builder.Configuration,
    typeof(SchedulingExtensions).Assembly,
    typeof(Program).Assembly,
    DocumentLibraryJobsModule.Assembly,
    WorkflowJobsModule.Assembly);

// 启动自检保留；启动完成日志文案保持 "JobWorker 宿主启动完成"（JobWorkerDiSmokeTests 判据）
```

csproj：删除 `MudAdmin.Ai` / `MudAdmin.Documents` / `MudAdmin.Infrastructure` / 4 个模块旧引用；保留 `MudAdmin.Application` / `MudAdmin.SharedKernel`；新增 `MudAdmin.Infrastructure.Hosting` / `MudAdmin.Platform.Scheduling` / `MudAdmin.Platform.Storage` / `MudAdmin.Modules.Workflow.Core` + `.Jobs` / `MudAdmin.Modules.DocumentLibrary.Core` + `.Jobs` / **`MudAdmin.Modules.AiKnowledge.Core`（只读适配器，§11-R2）**。`MudAdmin.Persistence.FreeSql` 与 `MudAdmin.Caching.Redis` 由 Hosting 传递引入，无需直接引用。


#### 9.5.2 `MudAdmin.AiWorker`（新建）

csproj = 现 `MudAdmin.JobWorker.csproj` 复制后改引用：`Application` / `Ai` / `Documents` / `Infrastructure.Hosting` / `Platform.Scheduling` / `Platform.Storage` / `SharedKernel` / `MudAdmin.Modules.AiKnowledge.Core` / `.Jobs`；保留 `MediatorEnableSourceGenerator=true`、`NoWarn MSG0005`、Quartz×3、`Mediator.SourceGenerator`、Serilog×2、`Content appsettings.Shared.json`。

`Program.cs` 与 JobWorker 同构，差异只有五处：

```csharp
builder.Services.AddMudAdminAiEmbedding(builder.Configuration);   // 索引期 LLM/Embedding/视觉转录 + 配额
builder.Services.AddMudAdminDocuments(builder.Configuration);     // OCR / 版面 / 页面渲染 / 文本抽取
builder.Services.AddMudAdminApplication(registerValidators: false);
builder.Services.AddMediator(options =>
{
    options.Assemblies = [typeof(AiKnowledgeModule)];            // 只有 AiKnowledge.Core（同上，元素只接受 Type）
    options.ServiceLifetime = ServiceLifetime.Scoped;
    options.GenerateTypesAsInternal = false;
    options.NotificationPublisherType = typeof(IdempotentNotificationPublisher);
});
builder.Services.AddMudAdminAiKnowledgeModule(builder.Configuration);
builder.Services.AddMudAdminWorkerInfrastructure(builder.Configuration,
    moduleAssemblies: [AiKnowledgeModule.Assembly]);
builder.Services.AddMudAdminAiAssets(AiAssetSeedBundle.Empty);    // 读模型依赖 AI 资产端口（§11-R3）
builder.Services.AddMudAdminStorage(builder.Configuration);       // 索引读原文件（IStoredFileReader 真实实现）
builder.Services.AddMudAdminObservability(builder.Configuration, "mudadmin-aiworker");
builder.Services.AddMudAdminScheduling(builder.Configuration, AiKnowledgeJobsModule.Assembly);  // 不传平台程序集
```

> 第 5 处差异：本端**不再自带端口占位实现**。`IDocumentKnowledgeImportGuard` / `IDocumentDownloadAccessReader` 的真实实现在 DocumentLibrary.Core（本端不装配），由 `AddMudAdminWorkerInfrastructure` 统一注册 Hosting 的 Null 兜底（§11-R1）。

日志文件改 `logs/aiworker-.log` / `logs/aiworker-error-.log`；启动完成文案 `"AiWorker 宿主启动完成"`（新冒烟测试判据）。

#### 9.5.3 `MudAdmin.Api`（改动点）

1. `moduleAssemblies` 清单改为 4 个 `XxxModule.Assembly`（Core）。
2. `AddControllers(...).AddApplicationPart(XxxApiModule.Assembly)` ×4（原来用 `XxxModule.Assembly`）。
3. `AddMudAdminScheduling(config, [typeof(Program).Assembly, .. jobsAssemblies])`（原来传 `moduleAssemblies`）。
4. 显式新增 `AddMudAdminStorage(configuration)`（从 `AddMudAdminPlatform` 中迁出后不再自动注册）。
5. 双 scheduler：`AddMudAdminScheduling` 增 `schedulerName` 参数，Api 同时注册 `mudadmin` 与 `mudadmin-ai` 两个具名 scheduler；`IJobScheduler` 实现改为按「执行器名 → 所属程序集 → scheduler」路由，列表/暂停/手动触发跨两个 scheduler 聚合。

#### 9.5.4 配置、清单与发布

| 项 | 改动 |
| --- | --- |
| `hosts/MudAdmin.AiWorker/appsettings.json`（+ `Development` / `Local`） | 新建；`Scheduling:InstanceId` 唯一、`ManageOnly=false`、`UseAdoStore` 与 JobWorker 一致、`SchedulerName=mudadmin-ai`、`TablePrefix=QRTZ_AI_`、`Scheduling:Jobs` 只列 3 个 AI 索引任务 |
| `hosts/MudAdmin.JobWorker/appsettings.json` | 补 `Scheduling:SchedulerName=mudadmin`（`TablePrefix` 若当前靠类默认，也一并显式写出 `QRTZ_`）（评审 F6） |
| `backend/config.manifest.json` | `files[]` 增 3 条 AiWorker 配置文件；`Scheduling` 条目增 `SchedulerName` / `TablePrefix` 键（**双向门禁**：文件里出现的每个叶子键必须登记，登记的键必须真实存在） |
| `Outbox` | **不要**在宿主 appsettings 里写 `Outbox` 节——`ConfigConsumptionArchitectureTests.SharedOnlySections = ["Outbox","Display"]` 禁止宿主声明整节；执行端关中继走代码（§9.6.3） |
| `hosts/MudAdmin.AppHost/Program.cs` | 增 `AddProject<Projects.MudAdmin_AiWorker>("aiworker")` |
| `backend/publish.bat` | 新增 `:publish_host aiworker hosts\MudAdmin.AiWorker\MudAdmin.AiWorker.csproj` 调用 + 头部注释与末尾汇总补一行。**文件为 GBK/936 编码，禁止转 UTF-8** |
| 文档 | `backend/AGENTS.md`「执行端不加载 Documents/Ai」改为「JobWorker 不加载；AiWorker 加载」；`docs/需求说明-01` FR-6.2/6.13/6.15/6.16/6.17/6.18 与前端 `workerStatus` 判定同步（D6） |

### 9.6 批次 0：Outbox 精确改动

#### 9.6.1 为什么不能靠「发布器抛异常」

Mediator 3.0.2 生成代码的两条事实（已从 `Mediator.SourceGenerator.dll` 模板与 `Mediator.xml` 核实）：

- Handler 以 `INotificationHandler<T>` 注册进 DI；包装器用 `mediator.Services.GetServices<INotificationHandler<T>>()` 解析。
- **零 Handler 直接短路**：`if (handlers.Length == 0) { return default; }` —— 发布器根本不会被调用，所以「无消费者时抛异常」的设计不成立。
- **缺包装器会抛**：`NotificationHandlerWrappers.TryGetValue(notification.GetType(), out var handler)` 未命中时 `ThrowMissingHandler` —— 白名单外的消息类型一旦被 `Publish` 就直接异常。

⇒ 判定必须放在**派发器侧、抢占/发布之前**。

#### 9.6.2 改动 1：派发器前置判定（`Persistence/Outbox/DomainEventOutboxDispatcher.cs`）

```csharp
// 构造函数（:20-25）新增可选 IServiceProvider（置末位，保持既有位置参数顺序；DI 总能注入）
public sealed partial class DomainEventOutboxDispatcher(
    IFreeSql fsql,
    IPublisher publisher,
    IOptions<DomainEventOutboxOptions> options,
    ILogger<DomainEventOutboxDispatcher> logger,
    IIntegrationEventTransport? integrationTransport = null,
    IServiceProvider? services = null)                        // 新增；null（仅测试直构）退回原语义
{
    private readonly ConcurrentDictionary<Type, bool> _consumerCache = new();

    /// <summary>本进程是否注册了该通知类型的消费者（注册表构建后不变，按类型缓存）。
    /// 未注入 IServiceProvider 时返回 true，保持旧有「总是发布」行为（不影响 DI 路径）。</summary>
    private bool HasConsumers(Type notificationType)
    {
        if (_services is null)
        {
            return true;
        }

        return _consumerCache.GetOrAdd(notificationType, static (type, provider) =>
            provider.GetServices(typeof(INotificationHandler<>).MakeGenericType(type)).Any(), _services);
    }
```

> 解析 Handler 实例与 `Publish` 内部做的是同一件事（同一作用域、同一批 Scoped 实例），不会引入额外副作用；`IdempotentNotificationPublisher` 那种「构造期不解析数据库依赖」的顾虑不适用。

| 位置 | 改动 |
| --- | --- |
| `DispatchPendingAsync`（`:69-115`） | 抢占前按 `row.EventType` 解析类型（把 `DomainEventOutboxSerializer` 的类型解析拆出 `ResolveType(string)`），`HasConsumers` 为 false 则**跳过该行**（不抢占、不计失败），避免租约抖动 |
| `DispatchRowAsync`（`:217-267`） | 反序列化成功后、`publisher.Publish` 之前再判一次（立即派发路径只有 id，必须在此兜底）；无消费者 ⇒ `ReleaseAsync(id)` 后 `return` |
| `PublishObservedAsync`（`:290-292`） | 仅当 `HasConsumers(typeof(DomainEventObserved))` 时才发布观察通知 |
| 新增 `ReleaseAsync(long id, CancellationToken)` | `Set(LockOwner, null).Set(LockedUntilUnixMs, null).Where(Id == id && LockOwner == _owner)`；**Status 保持 Pending、RetryCount 与 NextAttemptAt 都不动**（不把「本进程无消费者」当失败） |
| 日志 | 新增一条 `[LoggerMessage]`：`"发件箱行跳过（本进程无消费者，留待其他实例）：{EventName} #{Id}"` |

#### 9.6.3 改动 2：执行端关闭中继

`Outbox` 整节只允许在 `appsettings.Shared.json`（`SharedOnlySections`），宿主**不能**用配置文件关闭 ⇒ 走代码：

```csharp
// PersistenceServiceCollectionExtensions.AddMudAdminPersistence（:43-46）签名增可选参数
public static IServiceCollection AddMudAdminPersistence(this IServiceCollection services,
    IConfiguration configuration, Assembly[]? moduleAssemblies = null,
    Action<IFreeSql, IServiceProvider>? postBuild = null,
    bool registerOutboxRelay = true)          // 新增
{
    …
    services.Configure<DomainEventOutboxOptions>(configuration.GetSection("Outbox"));
    if (registerOutboxRelay)                  // 原来是 :55 无条件注册
    {
        services.AddHostedService<DomainEventOutboxRelay>();
    }
}
```

`AddMudAdminWorkerInfrastructure` 传 `registerOutboxRelay: false`（JobWorker 与 AiWorker 都不注册中继，Api 保持注册）。提交后立即派发（`FreeSqlUnitOfWork.cs:103`）不受影响：执行端写出的事件若本端有消费者则当场派发，没有则留 `Pending` 由 Api 中继兜底。

#### 9.6.4 改动 3：门禁与测试

新增 `tests/MudAdmin.ArchTests/EventOwnershipArchitectureTests.cs`（**待批次 1/3 白名单与模块拆分落地后再建**，否则断言无事实来源、会空转）：

1. 同一通知类型的 `INotificationHandler<>` 实现**不得同时出现在两个执行端白名单**（JobWorker = Workflow.Core + DocumentLibrary.Core；AiWorker = AiKnowledge.Core）——跨执行端分布意味着任何进程都凑不齐消费者。
2. 执行端白名单程序集内定义的领域事件，**Api 侧必须存在 Handler**（防「事件只在执行端有消费者、Api 中继抢到行却无人处理」）。
3. Jobs 程序集不得定义 `IRequest` / `INotification` / Handler（§4.2）。

> **批次 0 实际落地（已提交）**：① 派发器「无消费者跳过/释放租约」；② 执行端 `registerOutboxRelay:false`；③ `DomainEventOutboxTests` 新增 3 个行为用例（中继跳过、立即派发释放租约且不记失败、观察者缺失不发观察通知）。白名单维度的归属门禁依赖批次 1 的 `Assemblies` 白名单与批次 3 的 Core 程序集，随批次 3 一并补齐。

### 9.7 门禁与测试改造清单

| 文件 | 必改点 |
| --- | --- |
| `tests/MudAdmin.ArchTests/DependencyTests.cs` | `DiscoverModules()`（`:49-79`）改为按 `backend/modules/*/*/*.csproj` 递归发现并加载 `<csprojName>.dll`（排除 `bin/ref`）；`宿主引用的模块必须被门禁发现`（`:78`）随之成立；`模块不得依赖核心业务层与宿主或其他模块`（`:484`）的 forbidden 改为「**其他模块**」而非「其他程序集」（同模块 Core/Api/Jobs 互引合法）；`模块仓储端口必须定义在模块应用层并有同模块实现`（`:217-240`）与 `DomainEntitiesAndEvents()`（`:586-592`）的 `root` 改为**模块根名**（`MudAdmin.Modules.X`，去掉 `.Core/.Api/.Jobs` 后缀）；`BuildMappedFreeSql()`（`:604-610`）传全部模块程序集；`每个领域事件必须有消费者` 的 handled 集合补新程序集 |
| `tests/MudAdmin.ArchTests/InfrastructureBoundaryTests.cs` | `ModuleProjectFiles()`（`:298-300`）改 `SearchOption.AllDirectories`（排除 `bin`/`obj`）；`模块只能引用批准的程序集`（白名单 = SharedKernel / Api.Contracts / Abstractions + **同模块 `.Core`**）；`PackageFamilies` 增补 Owners：`Quartz`/`Microsoft.Data.Sqlite`/`RabbitMQ.Client` → `MudAdmin.Platform.Scheduling`；`AWSSDK.S3` → `MudAdmin.Platform.Storage`；`FreeSql` → 增 `MudAdmin.Platform.Scheduling`、`MudAdmin.Infrastructure.Hosting`；`BouncyCastle` → 增 `MudAdmin.Infrastructure.Hosting`；`OpenTelemetry`/`Serilog` → 增 `MudAdmin.Infrastructure.Hosting`、`MudAdmin.AiWorker`；`Microsoft.Extensions.Http` → 增 `MudAdmin.Modules.Workflow.Core`、`MudAdmin.Modules.AiKnowledge.Core`；`Microsoft.Extensions.Diagnostics.HealthChecks` → 增 `MudAdmin.Modules.AiKnowledge.Core`、`MudAdmin.Platform.Scheduling`；`Quartz` → 增 `MudAdmin.AiWorker`。其余包按「谁引用谁登记」在编译期收敛后补齐 |
| `tests/MudAdmin.ArchTests/SchedulingConfigArchitectureTests.cs` | `AllKnownExecutors()` 用 `.Jobs` 程序集；`ReadCsproj(root, "MudAdmin.Platform")` 改 `MudAdmin.Platform.Scheduling`；`HostConfigFiles()` 增 `hosts/MudAdmin.AiWorker/appsettings.json`；新增断言「同一执行器名不得出现在两个宿主的 `Scheduling:Jobs`」 |
| `tests/MudAdmin.ArchTests/ConfigConsumptionArchitectureTests.cs` | `sourceDirectories`（`:65-71`）与 `hosts`（`:120-124`）增 `hosts/MudAdmin.AiWorker` |
| `tests/MudAdmin.ArchTests/JsonSerializationArchitectureTests.cs` / `DateTimeArchitectureTests.cs` | 宿主目录硬编码列表增 `hosts/MudAdmin.AiWorker` |
| `tests/MudAdmin.ArchTests/MenuI18nSeedArchitectureTests.cs` / `WorkflowStructureArchitectureTests.cs` / `AuthorizationArchitectureTests.cs` / `OperLogDeclarationArchitectureTests.cs` / `TranslationArchitectureTests.cs` | 见 §9.2.3 |
| `tests/MudAdmin.ArchTests/TransactionArchitectureTests.cs`（`:26-36`） | `Assembly.Load("MudAdmin.JobWorker")` 旁增 `Assembly.Load("MudAdmin.AiWorker")` |
| 新增 `EventOwnershipArchitectureTests.cs` | §9.6.4 |
| 新增 `ExecutionEndReferenceArchitectureTests.cs` | JobWorker 不得引用 Identity / Documents / Ai / `MudAdmin.Platform` / `MudAdmin.Infrastructure` / `Modules.*.Api`；AiWorker 不得引用 Identity / `MudAdmin.Platform` / 其他模块 |
| `tests/MudAdmin.IntegrationTests/JobWorkerDiSmokeTests.cs` | 复制为 `AiWorkerDiSmokeTests.cs`（同一工程，不新建 tests 工程，见评审 Q2）；判据 `"AiWorker 宿主启动完成"`；`if (!File.Exists(workerDll)) return;` 改 `Skip.If(...)`（§8 通用约定：禁止假绿）；dll 路径改为相对 `AppContext.BaseDirectory` 定位，避免硬编码 `net10.0` 在 `-AllFrameworks` 下失真（评审 Q1） |
| `tests/MudAdmin.ContractTests/ApiHostFactory.cs` | 仍用 `Outbox:RelayEnabled=false`（Api 侧），无需改；但 `PermissionCatalogTests.cs:98-101` 等引用模块程序集处同步 |
| `tests/MudAdmin.IntegrationTests/DiSmokeTests.cs` | 模块清单改 Core（+Api 若测控制器） |
| `tests/MudAdmin.UnitTests/OnnxRerankClientTests.cs` | **已删除**（§10 代码层已全部落地，见 §10.6）；本行仅存档 |
| 新增门禁的事实来源 | 所有「白名单/引用面」类门禁（`EventOwnershipArchitectureTests` / `ExecutionEndReferenceArchitectureTests` / `DependencyTests` 模块发现）必须从 csproj 与 Program.cs **提取**，不得硬编码清单（评审 C11/D18）；各门禁需带一条 canary 自证会红（Q5） |

### 9.8 每批次验证命令（交付直接用 gate.ps1；2026-12-12 复核环境无 pwsh，见 §11.7-B6）

```powershell
cd backend
./tools/gate.ps1                 # Fast：构建 + 全部测试工程 + 离线 Component 集成（默认 -f net10.0）
./tools/gate.ps1 -Profile Full   # 发布前：追加 E2E + 覆盖率阈值 + 代码生成冒烟
# 单批排障用手工分步（等价于 gate.ps1 内部步骤）：
```

```bash
cd backend
dotnet build MudAdmin.slnx                                             # 批次 0~4 每批必跑
dotnet test tests/MudAdmin.ArchTests --nologo -- --xUnit.ParallelizeTestCollections=false
dotnet test tests/MudAdmin.ContractTests --nologo
dotnet test tests/MudAdmin.UnitTests --nologo -- --xUnit.ParallelizeTestCollections=false
dotnet test tests/MudAdmin.Modules.Workflow.Tests --nologo -- --xUnit.ParallelizeTestCollections=false
dotnet test tests/MudAdmin.Modules.DocumentLibrary.Tests --nologo -- --xUnit.ParallelizeTestCollections=false
dotnet test tests/MudAdmin.Modules.AiKnowledge.Tests --nologo -- --xUnit.ParallelizeTestCollections=false
dotnet test tests/MudAdmin.Modules.Demo.Tests --nologo -- --xUnit.ParallelizeTestCollections=false
dotnet test tests/MudAdmin.IntegrationTests --nologo --filter Category=Component -- --xUnit.ParallelizeTestCollections=false
# 发布前追加：dotnet test … --filter "Category=Component|Category=E2E"；dotnet run --project tools/GenCompileSmoke -f net10.0
```

批次专属验收：

- 批次 0：Api + JobWorker 同时跑，触发一次 `DocumentPurgedEvent`，断言行最终 `Published` 且 OSS 文件被删；再人为让 JobWorker 抢到一条「本端无消费者」的行，断言其保持 `Pending` 且 `RetryCount` 未增长。
- 批次 1：`JobWorkerDiSmokeTests` 绿 + JobWorker 侧 10 个任务各真实执行一次。
- 批次 2/3：体积对比固定用 **干净的单 TFM `dotnet publish`**（避免 Debug 双 TFM 叠加与"旧 bin 残留"双重误判，评审 Q4/§11-R7）：`dotnet publish hosts/MudAdmin.JobWorker -f net10.0 -c Release -o <空目录>` 后统计产物体积与 dll 清单，确认不含 `MudAdmin.Identity.dll` / `MudAdmin.Documents.dll` / `MudAdmin.Ai.dll` / OCR 模型 / onnxruntime。**2026-12-12 复测（Release/net10.0，全新输出目录）：82.6 MB / 162 个文件，禁止项 0 命中**（含 Platform.Storage 与 AiKnowledge 只读适配器，符合 D22）。⚠️ 同一时刻 `hosts/MudAdmin.JobWorker/bin/Debug/net10.0` 仍显示 **969.5 MB**，其中 `MudAdmin.Documents.dll`(17.2 MB) / `MudAdmin.Ai.dll` / `MudAdmin.Identity.dll` / 旧 `MudAdmin.Modules.Workflow.dll` 的写入时间都在拆分提交之前——**MSBuild 不删除已移除的引用产物**，禁止用增量 bin 目录验收体积。
- 批次 4：三宿主冒烟绿；管理端任务列表能同时看到两个 scheduler 的任务，手动触发分别落到正确执行端。

### 9.9 顺序约束与风险

1. **批次 0 必须先于批次 1**：先收注册面再修 Outbox，等于把事件丢失带上线。
2. **批次 2 与批次 3 可并行但不要交叉提交**：框架拆分改的是宿主引用面，模块拆分改的是模块内部结构，两者都会动 `ArchTests`，交叉提交会让门禁失败原因难以定位。
3. **门禁改造与代码同批提交**：§9.7 的每一条都是「不改就红」，且多数是「改了才不空转」（例如 `DiscoverModules` 失效会让模块门禁静默退化为只守核心）。
4. **最大的落地风险是端口兜底遗漏**：批次 1 收窄白名单后，`ValidateOnBuild` 会把白名单内 Handler 的构造依赖全部校验一遍，缺一个端口就启动失败。已知的 3 个必补项见 §4.3（`IPasswordVerifier` / `IExcelExporter` / `IDocumentDocxGenerator`）；其余按「先跑 `JobWorkerDiSmokeTests` 拿失败清单 → 逐个在 `Infrastructure.Hosting` 补 Null（调用即抛「当前宿主未启用」）」处理，**禁止**在模块或 Application 里新增散落 Null。
5. **AiWorker 引用面仍然偏胖**（整份 `MudAdmin.Ai` + `MudAdmin.Documents`），属已知取舍（D11），需要时按可选批次 5 再拆。

---

## 10. 本地 ONNX 能力收敛（2026-12-11 已确认）

### 10.1 决策

| 能力 | 结论 |
| --- | --- |
| OCR 抽取链路（SimdPaddleOCR，进程内推理） | **保留**：文本检测/识别（`ChineseV6Tiny/Small/Medium`，按 `Ai:Rag:OcrModelSize` 选择）、版面 `DocLayoutV4`、表格 `TableStructure` + `TableClassification`、印章 `SealDetection`、方向 `DocumentOrientation`、展平 `DocumentUnwarping`。模型随 NuGet 包内置、懒加载；推理是**纯 C# 手写内核**（nuspec 明确 no ONNX Runtime / Paddle Inference / OpenCV），无外部服务与原生推理库依赖，满足内网/离线部署 |
| 本地 ONNX 交叉编码器重排 | **删除**：`OnnxRerankClient` 与路由全部移除；重排统一走远程 OpenAI 兼容 `/rerank`（`OpenAiRerankClient`） |
| 第三方 OCR/版面服务 | **不采用**（离线优先）；「OCR 抽成独立推理服务」仅保留为备选方案，不实施 |
| PDF/Vision 页面转录 | 不变（远程 LLM，本就不是本地 ONNX） |

重排行为中不变的部分：`Ai:Rag:RerankEnabled`、候选数与字符预算（`RerankCandidateLimit` / `RerankMaxCharsPerDocument` / `RerankMaxTotalChars`）、未配置或调用失败降级为融合原序，全部保留；变的只是**不再存在 `onnx-local` 这个本地模型标识**。

### 10.2 删除清单（文件级；2026-12-11 终审已核对：全部落地）

| 文件 | 改动 |
| --- | --- |
| `backend/framework/MudAdmin.Ai/Reranking/OnnxRerankClient.cs` | 删除整个文件 |
| `backend/framework/MudAdmin.Ai/Reranking/RerankClientRouter.cs` | 删除整个文件（本地/远程二选一已不存在） |
| `backend/framework/MudAdmin.Ai/AiServiceCollectionExtensions.cs:126-130` | 删 `AddSingleton<OnnxRerankClient>()` 与 `AddScoped<IRerankClient, RerankClientRouter>()`；保留 `AddHttpClient(OpenAiRerankClient.HttpClientName)` 与 `AddScoped<OpenAiRerankClient>()`，改为 `services.AddScoped<IRerankClient>(provider => provider.GetRequiredService<OpenAiRerankClient>());`（转发注册，同一作用域只建一个实例，与 `MafAiChatClient` 同型） |
| `backend/framework/MudAdmin.SharedKernel/Options/AiOptions.cs:633-655` | 删除 7 个属性：`OnnxRerankEnabled` / `OnnxRerankModelKey` / `OnnxRerankModelPath` / `OnnxRerankTokenizerPath` / `OnnxRerankMaxLength` / `OnnxRerankBatchSize` / `OnnxRerankIntraOpThreads` |
| `backend/framework/MudAdmin.Infrastructure/Configuration/ConfigConsistencyValidator.cs:537-571` | 删除整段 `OnnxRerank*` 校验（`if (rag.GetValue("OnnxRerankEnabled", …)) { … }`） |
| `backend/framework/MudAdmin.Ai/MudAdmin.Ai.csproj:23` | 删除 `Microsoft.ML.OnnxRuntime` 直接 `PackageReference`；`Microsoft.ML.Tokenizers` 保留（`AiTokenEstimator` 仍在用） |
| `backend/tests/MudAdmin.UnitTests/OnnxRerankClientTests.cs` | 删除整个测试文件（`ShouldUseLocal` 路由用例 + 未启用/模型缺失抛错用例 + 真实模型推理用例） |
| `backend/Directory.Packages.props:68` | **删除** `Microsoft.ML.OnnxRuntime` 版本声明：`Sdcb.SimdPaddleOCR` 3.0 为纯 C# 实现（nuspec 声明 no ONNX Runtime，唯一依赖为 `ModelProvider`），删除后 `dotnet list --include-transitive` 全图无该包 |

### 10.3 配置与文档同步

- `backend/config.manifest.json`：**无需改**。`Ai:Rag:OnnxRerank*` 从未登记，其余 `Ai:Rag` 键不变，`ConfigManifestArchitectureTests` 双向校验不受影响。
- 部署侧若配置过 `Ai:Rag:OnnxRerank*`：删除后成为孤儿键，不会导致启动失败但不再生效；升级说明中提示清理并重启（三宿主共读 `appsettings.Install.json`，见 D6）。
- `docs/需求说明-06-AI知识库.md` FR-3.8 与验收：删除「本地 ONNX 重排不消耗配额」例外，统一为「重排调用按所选模型计用量与配额」。
- `docs/TESTS/系统测试完善方案-v1.0.md`：该节是某次全量运行的快照，本次只加注不改写历史数字；`OnnxRerankClientTests` 删除后「ONNX 重排模型未提供」跳过项与 UnitTests 用例数会变化，下次全量门禁后刷新。
- `backend/AGENTS.md` / `backend/README.md`：未提及 ONNX 重排，无需改。

### 10.4 门禁与回归

| 项 | 判据 |
| --- | --- |
| 构建 | `dotnet build MudAdmin.slnx` 0 error；`dotnet list --include-transitive` 全图无 `Microsoft.ML.OnnxRuntime`（直接与传递均无），产物无 onnxruntime dll 与原生资产 |
| 架构门禁 | `MudAdmin.ArchTests` 全绿（配置清单 / JSON / 时间 / 包边界 / 模块边界）；`PackageFamilies` 当前无 `Microsoft.ML` 家族项，无需登记 |
| 配置校验 | 不配置任何 `OnnxRerank*` 键时 Api/JobWorker 正常启动（证明校验块删净）；配置残留旧键不报错（孤儿键忽略） |
| 召回链路 | `MudAdmin.Modules.AiKnowledge.Tests` 全绿；召回测试/对话选择 Rerank 模型后请求落到远程 `/rerank`；端点不可用/超时 → 降级为融合原序，不抛业务异常 |
| 产物 | onnxruntime dll 与 8 平台原生资产从全部产物消失（Debug 输出实测 1.3 GB → 约 1.0 GB）；剩余大头为 OCR 模型（~356 MB）与 Skia/sqlite 原生资产；JobWorker 不受 D12 影响（仍要等拆分后才瘦身） |

### 10.5 对拆分方案的影响

1. **不改变批次 0–4 的任何步骤**：AiWorker 仍依赖 Documents + Ai + OCR 模型，D11 的可选批次 5（再拆 Ai/Documents 程序集）范围不变。
2. **与拆分互不依赖**，可独立提交；建议先于批次 4 落地，避免 `AddMudAdminAiEmbedding` 的注册在 AiWorker 冒烟后再改。
3. **OCR 模型仍双份**：Api 与 AiWorker 各自进程内加载一份（服务化不实施），这是「离线可用」换来的成本，已接受；推理走 SimdPaddleOCR 自带纯 C# 内核，ONNX Runtime 已不在任何产物中。
4. **§2 非目标不变**：OCR/版面/Embedding 仍本地运行；变化仅是重排不再有本地实现。

### 10.6 终审核对结论（2026-12-11 / 2026-12-12 复核）

§10.2 的删除清单**已全部落地**（逐项 grep 核对）：`OnnxRerankClient.cs` / `RerankClientRouter.cs` 不存在；`AiServiceCollectionExtensions.cs` 已是 `AddHttpClient(OpenAiRerankClient.HttpClientName)` + `AddScoped<OpenAiRerankClient>` + 转发注册 `IRerankClient`；`AiOptions` 无 `OnnxRerank*`；`ConfigConsistencyValidator` 无对应校验段；`MudAdmin.Ai.csproj` 无 `Microsoft.ML.OnnxRuntime`；`Directory.Packages.props` 无该版本；`UnitTests` 无 Onnx 用例；全仓产物无 onnxruntime dll。

2026-12-12 复核后的文案收尾状态（原表三行有两行在实施时已顺带完成，复核时只剩 README/Dockerfile 注释）：

| 位置 | 收尾动作 | 状态 |
| --- | --- | --- |
| 前端 `pages/ai/knowledge.json`（zh-CN / en-US） | 删除「本地 ONNX 重排不计配额」例外 | **已完成**（全仓 `frontend/` 已无 ONNX 字样，复核 grep 0 命中） |
| `docs/需求说明-06-AI知识库.md` FR-3.8 | 统一为「重排调用按所选模型计用量与配额」 | **已完成**（FR-9 章节仅保留 OCR/版面模型说明，且明确"随 NuGet 包内置、无外部 ONNX 资产"） |
| `README.md` 技术栈「向量/重排」行 | 移除 `ONNX Runtime 1.32.0`（依赖已不存在） | **已修正（2026-12-12）** |
| `hosts/MudAdmin.Api/Dockerfile` / `hosts/MudAdmin.JobWorker/Dockerfile` 注释 | 「PaddleOCR 的 ONNX Runtime 需要 libgomp1」与实际不符 | **已修正（2026-12-12）**：注释改为「OCR/版面为纯 C# 内核，ONNX Runtime 已移除」，`libgomp1` 保留为其它原生依赖兜底（不擅自减包） |

⇒ 「独立批次」由「代码删除」降级为「纯文档注释清理」（D21），已随 2026-12-12 复核提交完成。

---

## 11. 实施后复核（2026-12-12，四视角）

方法：只读核对仓库现状（宿主/框架/模块 csproj、`Program.cs`、组合根、门禁源码、`config.manifest.json`、三宿主 appsettings），并执行 `dotnet build MudAdmin.slnx -f net10.0`、`dotnet test tests/MudAdmin.ArchTests -f net10.0`、干净 `dotnet publish`（Release/net10.0）。**本节是拆分后的唯一事实来源**；与 §1/§4/§9 冲突时以本节为准。

### 11.1 事实基线（实测）

| 项 | 实测值 | 证据 |
| --- | --- | --- |
| 全量构建 | **0 error**（net10.0；复核前有 1 个 CA1859 warning，位于新门禁 `EventOwnershipArchitectureTests`，已顺手修正） | `dotnet build MudAdmin.slnx -f net10.0` |
| 架构门禁 | `MudAdmin.ArchTests` **104 通过 / 0 失败**（含 2 条新增执行端门禁、新增「宿主不得自带端口兜底」用例及其 canary） | `dotnet test tests/MudAdmin.ArchTests -f net10.0` |
| 交付门禁（等价步骤） | 本机无 `pwsh`（只有 Windows PowerShell 5.1，`gate.ps1` 解析失败，见 B6），按 `gate.ps1` Fast 档位逐套件执行：ArchTests 104、ContractTests 148、UnitTests 1924 通过 + **1 条既有失败（B7，与本方案无关）**、Demo 27、Workflow 989、DocumentLibrary 128、AiKnowledge 609（+3 Skip）、Integration Component 450（+1 Skip） | 逐套件 `dotnet test --no-build -f net10.0`；UnitTests 失败项经 `git stash` 回到 HEAD 重建后**同样复现** |
| JobWorker 干净产物 | **82.6 MB / 162 个文件**；`MudAdmin.Identity/Documents/Ai`、OCR 模型、`onnxruntime` **全部 0 命中** | `dotnet publish hosts/MudAdmin.JobWorker -f net10.0 -c Release -o <空目录>` |
| JobWorker 增量 bin | **969.5 MB**（`bin/Debug/net10.0`），含拆分提交前写入的 `MudAdmin.Documents.dll`(17.2 MB)/`MudAdmin.Ai.dll`/`MudAdmin.Identity.dll`/旧 `MudAdmin.Modules.Workflow.dll` | 目录实测 + 文件时间戳（2026-12-09） |
| JobWorker 引用面 | 10 个 `ProjectReference`：Application / SharedKernel / Hosting / Platform.Scheduling / Platform.Storage / Workflow.Core+Jobs / DocumentLibrary.Core+Jobs / **AiKnowledge.Core（只读适配器）** | `hosts/MudAdmin.JobWorker/MudAdmin.JobWorker.csproj` |
| 执行端装配 | JobWorker：白名单 2 个模块 + `AddMudAdminAiKnowledgeDocumentReaders()` + `AddMudAdminAiAssets(Empty)` + `AddMudAdminStorage()`；执行器 4 个程序集（平台 + 宿主 `Program` + 两模块 Jobs） | 两宿主 `Program.cs` |
| 调度清单 | JobWorker **10 项**、AiWorker **3 项**、Api 无 `Jobs`；三宿主 `SchedulerName`/`TablePrefix` 显式且互不相同 | 三份 `appsettings.json` + `config.manifest.json` |
| 门禁存在性 | `EventOwnershipArchitectureTests`（归属/Jobs 无消息/白名单从 Program.cs 提取）、`ExecutionEndReferenceArchitectureTests`（引用面 + 新增宿主兜底检查）、`SchedulingConfigArchitectureTests.同一执行器不得同时出现在两个宿主的默认调度清单` | `tests/MudAdmin.ArchTests/**` |
| 前端与需求口径 | `role=ai-worker` 文案（zh-CN/en-US）与「三档启动命令 + `workerOnlineCount` 只统计 `role=worker`」已落地 | `frontend/**/scheduler.json`、`instance-table.vue`、`需求说明-01` FR-6.2/6.13/6.15/6.17/6.18 |

### 11.2 产品经理视角

| 编号 | 结论 | 说明 |
| --- | --- | --- |
| R1 | **原问题真实存在，且已解决** | 拆分前 JobWorker 是"第二个全量宿主"（§1）；拆分后干净产物 82.6 MB、重依赖 dll 0 命中。注意：**产物体积不是主要收益**——主要收益是 AI 索引重依赖（OCR/Skia/Ai）与调度引擎的隔离、独立升级/重启。对外汇报请用 §11.1 的干净 publish 数字，不要引用旧 bin 目录。 |
| R2 | **业务链条完整，13 个任务归属闭环** | 10（JobWorker）+ 3（AiWorker）= 13，分配与 §6.1-F3 一致；平台 5 个清理任务只属 JobWorker，`SkillPackageRecycleJob` 属 JobWorker 宿主程序集；AiWorker 只跑 `aiKnowledgeIndex` / `VectorSync` / `VectorDelete`。 |
| R3 | **"是否最优"仍成立，但有一个形态限制必须说清** | 不引入远程推理时，双执行端是当前能力下的最优解。限制：管理端镜像调度器读的是 `QRTZ_AI_` 表集，**开发默认 `UseAdoStore=false`（RAMJobStore）时管理端看不到 AiWorker 任务**（两个进程各有内存 JobStore）。这是形态限制而非缺陷，已在 §11.7 列为文档待补项（生产 `UseAdoStore=true` 无此问题）。 |
| R4 | **原始方案的一个产品判断被推翻** | §9.3.3 原判"执行端不需要 `AddMudAdminAiAssets`"，实施后 JobWorker 的技能包回收与 AiWorker 的 AiKnowledge 读模型都依赖 AI 资产端口，改为两端注册 `AiAssetSeedBundle.Empty`（只装端口、不带种子），已回写 §4.3/§9.3.3/§9.5.1-2。 |

### 11.3 系统架构师视角

| 编号 | 结论 | 说明 |
| --- | --- | --- |
| R5 | **端口兜底集中化未彻底（已修）** | AiWorker `Program.cs` 曾自带 `UnavailableDocumentKnowledgeImportGuard` / `UnavailableDocumentDownloadAccessReader` 两个内联占位类（与 §4.3 集中到 Hosting 的规则冲突，也违反了 §9.9-4 的"禁止散落 Null"）。现已下沉为 `Hosting/Hosting/NullHostingPorts.cs` 的 `NullDocumentKnowledgeImportGuard` / `NullDocumentDownloadAccessReader`，由 `AddMudAdminWorkerInfrastructure` 统一 `TryAddScoped`；JobWorker 因装配 DocumentLibrary.Core 仍取真实实现（`TryAdd` 不覆盖）。 |
| R6 | **白名单/引用面已分别治理，且门禁事实来源正确** | Mediator 白名单从 `Program.cs` 正则提取（含 canary），引用面从 csproj `ProjectReference` 提取（含 canary）；Api 侧 `ManageOnly + AdoStore` 时 `JobSchedulerBootstrap` 不写拓扑，避免管理端覆盖执行端 JobDetail。 |
| R7 | **体积验收口径踩坑（已纠正）** | `bin/` 目录残留拆分前产物会让"拆分无效"误判（969.5 MB）。验收固定为"全新输出目录的 Release publish"，已写回 §9.8。 |
| R8 | **双调度器 + 镜像的取舍成立** | 具名 scheduler + 独立表前缀 + 管理端只读镜像（`AutoStart=false`）+ 聚合器按执行器名路由，没有引入自研路由框架；`ISchedulerFactory` 非键控转发已补齐（Quartz 4.x 键控注册坑）。 |

### 11.4 高级程序员视角

| 编号 | 结论 | 说明 |
| --- | --- | --- |
| R9 | **重复实现已消除** | AiWorker 的两个占位类与 DocumentLibrary.Core 真实实现（`DocumentKnowledgeImportGuard` / `DocumentDownloadAccessReader`）在"无登录上下文"下语义重复，下沉 Hosting 后只有一份兜底定义。 |
| R10 | **门禁存在失效项（已修）** | `ExecutionEndReferenceArchitectureTests` 的禁用清单原写 `MudAdmin.Caching` / `MudAdmin.Persistence`，而真实程序集名是 `MudAdmin.Caching.Redis` / `MudAdmin.Persistence.FreeSql`，两条规则永远不会命中。已改为全称，并把这两条加入 canary；同时新增「执行端宿主不得自带端口兜底实现」用例（含正反 canary），防止 R5 回归。 |
| R11 | **注释与文档漂移已清理** | JobWorker csproj / `Program.cs` 的"批次 2/3 再瘦身""引用面不变"等已过时注释已改；`README.md` 技术栈的 `ONNX Runtime 1.32.0`、两个 Dockerfile 的"PaddleOCR 需要 ONNX Runtime"注释已改正（§10.6）。 |

### 11.5 质量保障视角

| 编号 | 结论 | 说明 |
| --- | --- | --- |
| R12 | **核心风险面已有测试** | Outbox「本进程无消费者不抢占/不标记」有 3 条单测（`DomainEventOutboxTests`）；执行端引用面/事件归属/Jobs 无消息有 ArchTests 门禁（带 canary）；两执行端各有进程级 DI 冒烟（`JobWorkerDiSmokeTests` / `AiWorkerDiSmokeTests`，`Skip.If` + 按输出目录推导 TFM）；跨宿主重复执行器有 ArchTests 断言。 |
| R13 | **仍缺两类测试（未做，见 §11.7）** | ① 13 个调度项"各真实执行一次并断言副作用"的任务级集成测试；② "Api + 两执行端并行、无消费者进程抢到行"的跨进程事件零丢失 E2E（需 DB/Redis，属 `Category=E2E`）。二者是 §6.4 的原始要求，本批复核未新增代码。 |
| R14 | **验收命令** | Fast：`./tools/gate.ps1`（须 pwsh 7，见 B6）；发布前 `./tools/gate.ps1 -Profile Full`。当前门禁除 B7 一条既有失败外全绿；体积/产物验收单独用 §9.8 的干净 publish 命令，不并入 gate。 |

### 11.6 本次复核的改动清单

| 文件 | 改动 |
| --- | --- |
| `framework/MudAdmin.Infrastructure.Hosting/Hosting/NullHostingPorts.cs` | 新增 `NullDocumentKnowledgeImportGuard` / `NullDocumentDownloadAccessReader` |
| `framework/MudAdmin.Infrastructure.Hosting/WorkerInfrastructureExtensions.cs` | `TryAddScoped` 注册上述两个兜底端口 |
| `hosts/MudAdmin.AiWorker/Program.cs` | 删除两个宿主内联占位类与对应注册，改由 Hosting 兜底；清理未用 using |
| `hosts/MudAdmin.JobWorker/Program.cs`、`MudAdmin.JobWorker.csproj` | 修正过时注释（批次 2/3 / 引用面） |
| `tests/MudAdmin.ArchTests/ExecutionEndReferenceArchitectureTests.cs` | 修正失效禁用项为真实程序集名、扩充 canary、新增"宿主不得自带端口兜底"用例 |
| `tests/MudAdmin.ArchTests/EventOwnershipArchitectureTests.cs` | 返回类型改 `List<>`（消除 CA1859） |
| `README.md`、`hosts/MudAdmin.Api/Dockerfile`、`hosts/MudAdmin.JobWorker/Dockerfile` | 移除/修正已不存在的 ONNX Runtime 表述 |
| 本文档 | §1 标注为拆分前基线；§4.1/§4.3/§8/§9.3.3/§9.5.1/§9.5.2/§9.8/§10.6 与实现对齐；新增 §11 |

### 11.7 剩余待办（明确未做）

| 编号 | 事项 | 原因 / 最小落地方式 |
| --- | --- | --- |
| B1 | 13 个调度项的任务级集成测试 | 现有仅覆盖 3 个（`AiKnowledgeIndexJobTests` / `OperLogCleanJobTests` / `JobLogQueryTests` 相关）。建议在 `MudAdmin.IntegrationTests` 用 SQLite + RAMJobStore 逐项执行并断言副作用，`Requires=MySQL` 的用例用 `Skip.If`。 |
| B2 | 跨进程事件零丢失 E2E | 需 Api + 两执行端同时连同一 DB/Redis；建议 `Trait("Category","E2E")` + `Skip.If`，断言"无消费者进程抢到的行保持 Pending 且 RetryCount 不变，Api 中继最终置 Published"。 |
| B3 | RAM 模式（`UseAdoStore=false`）管理端看不到 AiWorker 任务的说明 | 属开发形态限制。建议在 `backend/README.md` §执行端部署与配置分发 补一句，并在调度中心页 `useAdoStore=false` 时给出提示文案（前端改动，未做）。 |
| B4 | AiWorker 容器镜像 | 仓库仅提供 Api / JobWorker 两个 Dockerfile；AiWorker 目前靠 `publish.bat` 产出目录部署。若需容器化，需复制 JobWorker Dockerfile（注意 OCR 需要 fontconfig/freetype + libgomp1），未做。 |
| B5 | 可选批次 5：再拆 `MudAdmin.Ai` / `MudAdmin.Documents` | D11 既有取舍，AiWorker 产物仍含聊天/Office 代码，不阻塞主方案。 |
| B6 | `gate.ps1` 在只有 Windows PowerShell 5.1 的机器上无法解析（UTF-8 无 BOM + 中文注释 → 乱码报 `ParserError`） | 本次复核环境即如此，改用「§11.1 等价步骤」逐套件执行。建议二选一：给 `gate.ps1`（及 `coverage-report.ps1`）加 UTF-8 BOM，或在 README 明确"必须用 pwsh 7"。本次未改脚本（避免与拆分无关的编码变更）。 |
| B7 | `UnitTests.PdfPageRendererTests.多页请求应按页号升序返回` 既有失败 | **与拆分无关**：`git stash` 回 HEAD 重建后同样失败（`dpi=72` 时 `PdfPageRenderer.RenderPage` → `GetPageAsPng(scale=1f)` 未产出字节，`RenderAsync` 返回空集合；同文件 150 DPI 用例通过）。修复点在 `MudAdmin.Documents/Extraction/PdfPageRenderer.cs` 的 DPI/缩放边界，需单独排查，不在本次范围。 |

### 11.8 本地三端联调（SQLite + 本地 Redis，2026-12-12）

联调方式（三进程 = Api + JobWorker + AiWorker，同一 SQLite 文件 + 同一 Redis；配置全走环境变量，不改仓库文件）：

```powershell
# 三个宿主共用
$env:ASPNETCORE_ENVIRONMENT='Development'; $env:DOTNET_ENVIRONMENT='Development'
$env:FreeSql__Provider='sqlite'; $env:FreeSql__ConnectionString='Data Source=D:\MudAdminData\mudadmin-pt.db'
$env:Redis__Configuration='127.0.0.1:6379,password=<本地密码>,defaultDatabase=0'
$env:Scheduling__UseAdoStore='true'; $env:Scheduling__InstanceRegistry='Redis'
dotnet run --project hosts/MudAdmin.Api --framework net10.0 --urls http://localhost:5000
dotnet run --project hosts/MudAdmin.JobWorker --framework net10.0
dotnet run --project hosts/MudAdmin.AiWorker --framework net10.0
```

> 建连即幂等执行 `PRAGMA journal_mode=WAL`（`FreeSqlHandle` → `SqlitePragmas.EnsureWriteAheadLog`）：WAL 是库文件属性，三个进程共享同一文件时读写不再互相阻塞，日志可见「SQLite 已启用 WAL」。

**联调中发现并修复的 4 个问题（均为拆分引入、只有真正跑三进程才会暴露）**：

| 编号 | 现象 | 根因 | 处置 |
| --- | --- | --- | --- |
| R15 | 全新库上 Api 启动即崩：`Failed to obtain DB connection` / `no such table: QRTZ_AI_JOB_DETAILS` | `QuartzSchemaInitializer` 原样执行嵌入式脚本，脚本里的表名写死 `QRTZ_`，从不按 `Scheduling:TablePrefix` 重写；镜像前缀 `QRTZ_AI_` 永远建不出来 | `QuartzScripts.RewriteTablePrefix`（默认前缀不改写）+ 初始化器按前缀重写后再执行；新增 2 条单测 |
| R16 | 镜像自愈"补了表"但调度器仍报缺表 | Quartz 的 `QuartzHostedService` 启动时一次性创建**全部**已注册调度器，而镜像另注册的 `IHostedService` 排在它之后执行 | 删除镜像独立自愈，改为主初始化器在启动时枚举 `SchedulerMirror`，在一处补齐主/镜像全部前缀 |
| R17 | **Api 与 JobWorker 重复执行同一任务**（实测两者同时每 15s 跑 `workflowTrigger`，`sys_job_log` 每秒新增两条） | Quartz 4.7.3 具名注册下 `AddQuartzHostedService(..., AutoStart=false)` 不生效，管理端调度器被启动并消费触发器 | 管理端改走 `ManageOnlySchedulerLifecycle`：`GetScheduler` 创建+校验表结构但**不启动**；新增回归测试「管理端与镜像调度器都不启动且镜像表集自愈」 |
| R18 | 在线实例把 Api 记成 `worker`，`workerOnlineCount` 口径失真 | `SchedulingOptions.InstanceRole` 默认 `worker`，管理端把该值一并传给了 `SingleInstanceRegistry`，覆盖了计算出的 `api` | 管理端不再传 `InstanceRole`（固定 `api`）；JobWorker=`worker`、AiWorker=`ai-worker` 不变 |

**联调通过项（实测）**：

| 用例 | 结果 |
| --- | --- |
| 在线实例 | 3 个：`api-manager / api`、`job-worker-1 / worker`、`ai-worker-1 / ai-worker`（Redis 心跳） |
| 任务可见性 | `/monitor/job/list` 共 24 个执行器元数据，其中 **13 个已注册**（JobWorker 10 + AiWorker 3），跨 `mudadmin` 与 `mudadmin-ai` 两个调度器聚合 |
| Api 不执行任务 | Api 日志 `任务开始` 计数 **0**；同周期 JobWorker 正常执行 `workflowTrigger`/`workflowEventTimer` |
| 手动触发（JobWorker） | `POST /monitor/job/trigger {name:"operLogClean"}` → 25~35s 内在 JobWorker 执行成功（"清理超期操作日志 0 条"），写入 `sys_job_log` |
| 手动触发（AiWorker） | `POST /monitor/job/trigger {name:"aiKnowledgeVectorDelete"}` → 25s 内在 AiWorker 执行，日志可见 |
| 暂停/恢复 | `POST /monitor/job/operLogClean/pause` → `paused=true`；`resume` → `paused=false`，`nextFireTime` 保持 |
| 概览 | `/monitor/job/overview`：`executions=56`、`success=56`、`onlineInstances=3`、`workerOnlineCount=1`、`useAdoStore=true` |
| Redis 缓存 | `/monitor/cache/getNames` 返回 9 个缓存域（登录令牌、字典、参数、验证码等） |

> 遗留提醒：非集群 AdoJobStore 下，Api 手动触发写入的 `MT_` 触发器由执行端按 Quartz 空闲轮询（约 30s）拾取，**不是"立即"执行**；若要求秒级，需要开启 `EnableClustering` 或改用广播投递（`Scheduling:Broadcast`）。
