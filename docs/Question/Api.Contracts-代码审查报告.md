# Api.Contracts 代码审查报告

> 审查日期：2026-12-17
> 审查范围：`backend/framework/MudAdmin.Api.Contracts`（187 个 `.cs` 文件，约 12,373 行，630 个类型声明，不含 `bin/`、`obj/`）
> 审查维度：上帝类 / 模块化幻象 / 无架构意识 / 代码膨胀 / 架构腐化
> 审查方式：静态阅读 + 结合 `backend/AGENTS.md`、`DependencyTests`、`JsonSerializationArchitectureTests`、`CommentHygieneArchitectureTests`、`GodClassArchitectureTests` 交叉核对。**本次只读审查，未修改任何代码，未执行构建/测试。**

---

## 一、总体结论

`MudAdmin.Api.Contracts` 是分层底座上的契约程序集，职责上以「端口 + DTO + 常量 + 少量共享语义」为主。整体质量在五个维度上**明显优于业务模块层**：

- 工程依赖面干净：`MudAdmin.Api.Contracts.csproj` 仅引用 `MudAdmin.SharedKernel` 与 `Mediator.Abstractions`，零 ORM/Redis/ASP.NET Core/领域层依赖，与 `backend/AGENTS.md` 分层表一致。
- 时间与 JSON 合规：全目录 **0 处** `DateTime.Now/Today`/`DateTimeOffset.Now`，**0 处** `new JsonSerializerOptions(...)`，所有序列化出入口均走 `JsonDefaults.Web/Storage`。
- 无重复类型名（630 个类型全局唯一命名空间内不重名），注释卫生静态符合 G-1~G-5 的量测形态（`docs/` 引用均 ≤2 处、无装饰线、无超长行首注释、SCREAMING_SNAKE 常量为 0）。
- 多数端口窄且语义清晰（`IDocumentLayoutAnalyzer`、`IDocumentPageNormalizer`、`IDocumentOcrEngine`、`IDocumentDraftWriter`、`IResourceGrantService` 等），契约上写清了失败语义（不抛、返回分类/注记）。

但仍有四类**结构性隐患**，集中出现在「**契约层承载了本属应用/适配层的可执行逻辑**」与「**跨模块端口过宽导致职责重叠**」：

1. **宽接口 / 数据边界上帝端口**：`ISystemDirectory`（27 个方法，横跨用户/角色/岗位/部门四类数据 + 工作流办理人解析语义）、`ISchedulingAiToolFacade`（17 个方法，混只读诊断/目录/配置快照/预检/参数校验五类职责）、`ITokenService`（13 个方法，混 JWT 签发/会话存储/refresh 存储/设备撤销四类职责，且与 `IUserSessionManager` 的「撤销统一入口」语义重叠）。
2. **契约层内出现真实算法与策略实现，且无门禁约束**：`JobParameterSchemaValidator`（231 行手写 JSON Schema 子集校验器，含无超时 `Regex.IsMatch`）、`ClientPolicyRules`（169 行路径通配 + CIDR 匹配算法）、`DocumentExtractionLimitsFactory`（配置→运行时 limits 映射），以及 6 份重复的提案载荷 JSON 编解码器。`GodClassArchitectureTests` 的扫描目录只覆盖 Install / Documents / Hosting / AIKnowledge / Persistence，不包含 Api.Contracts；契约层没有「仅允许声明式内容」或「接口成员上限」门禁。
3. **语义重复与碎片化**：同一概念存在两套并行 DTO（`RoleDto`/`LoginRole`、`PostDto`/`LoginPost`、`CacheCommandStat`/`CacheCommandStatVo`），并在 Identity 里逐字段拷贝转换；提案载荷编解码的 `try/catch + JsonDefaults` 样板在 6 个文件各写一份，且损坏数据的兜底语义不一致（空集合 vs null）。
4. **新增代码留下的结构/文档漂移**：`SysAiModelDtos.cs` 中 `FallbackChain` 保留了两段互相冲突的 `<summary>`；`AiAgentContracts.cs:90` 把 `///` 文档注释贴在了上一行 record 声明尾部（161 字符，G-5 判据因只认行首 `//` 而漏检）；`IPushSessionManager` 注释仍写「按 (userId, token) 登记」、`IWorkflowAiToolFacade` 注释仍写「提案写能力在后续阶段并入」，均与现行架构/实际契约不符；`JobExecutorRegistryPort.cs` 首两行重复 `using`。

| 维度 | 风险等级 | 概况 |
| --- | --- | --- |
| 上帝类 | 🟠 中高 | `ISystemDirectory` 27 方法跨四类数据；`ISchedulingAiToolFacade` 17 方法五职责；`ITokenService` 13 方法四职责且与 `IUserSessionManager` 重叠；文件级大杂烩（27/20/19 类型单文件） |
| 模块化幻象 | 🟡 中 | 编解码职责散落 6 处且异常语义不一；登录/缓存投影 DTO 两套并行；同一「调度目标寻址」有 Payload 与裸参数两套表示 |
| 无架构意识 | 🟠 中高 | 16→18 字段位置记录与 14 字段 `BuildDigest` 手工同步；`GetJobLogsAsync` 9 参、Directory 分页 7 参；`OcrExecutionProfile` 等用长参数构造 |
| 代码膨胀 | 🟡 中 | `JobParameterSchemaValidator` 串行 if 链、`ClientPolicyRules.MatchPath` 多分支；`AiQuotaSources` 三份平行 switch；`PageQuery.BuildOrderItems` 循环+switch |
| 架构腐化 | 🟡 中 | 契约层承载校验器/匹配算法/配置映射但无纯度门禁；陈旧注释与文档漂移；无跨层依赖冲突（依赖面本身干净） |

---

## 二、逐项问题清单

### 1. 上帝类（职责过载 / 方法过多 / 分支过密 / 同时操作多类数据）

#### 1.1 【高】`ISystemDirectory` —— 27 个方法的「系统目录 + 工作流办理人」混合端口

`Directory/ISystemDirectory.cs:23-139` 在一个接口里塞入了五组能力：

- 部门树：`GetDeptsAsync` / `GetScopedDeptsAsync`（26、34）
- 四类主体的分页列表：`ListUsersInScopeAsync` / `ListUsersAsync` / `ListWorkflowUserOptionsAsync` / `ListRolesAsync` / `ListPostsAsync`（41-58）
- 批量回填与存在性校验：`GetUserNamesAsync` / `GetUserCodesAsync` / `GetUserDeptIdMapAsync` / `GetEnabledUserIdsAsync` / `GetEnabledRoleIdsAsync` / `GetRoleNamesAsync` / `GetPostNamesAsync` / `GetEnabledDeptIdsAsync` / `GetDeptNamesAsync`（61-94）
- 统计计数：`CountEnabledUsersByDeptIdsAsync` / `CountUsersByRoleIdsAsync`（108-113）
- **工作流办理人解析语义**：`GetUserIdsByRoleIdsAsync` / `GetUserIdsByDeptIdsAsync` / `GetUserIdsByPostIdsAsync` / `GetUserRoleIdsAsync` / `GetUserDeptIdAsync` / `GetUserManagerIdAsync` / `GetDeptChainAsync` / `GetDeptLeaderIdsAsync` / `GetDeptLeaderId`（96-139），注释里直接出现 `role:`/`dept:`/`post:`/`manager`/`level:dept` 等流程定义语法与 SpEL Bean 名。

它同时读取用户、角色、岗位、部门四类聚合数据，并把「工作流办理人解析规则」的查询需求固化进跨模块只读目录端口。任何人查「工作流的人员怎么解析」都必须在 27 个方法里翻找；新增一种办理人来源就要继续扩这个接口，且所有实现（`Persistence.FreeSql/Directories/SystemDirectory.cs` 与测试 `FakeDirectory`）被迫同改。

**建议**：拆为 `IOrgDirectoryCatalog`（部门树/分页/名称映射/批量校验，纯目录读）与 `IWorkflowAssigneeDirectory`（角色/岗位/部门→用户、manager、部门链、负责人），后者可由 Workflow 模块自己声明端口并由目录实现适配；同步方法 `GetDeptLeaderId`（139）与其余异步方法不一致，应评估是否仅保留异步。

#### 1.2 【高】`ISchedulingAiToolFacade` —— 17 个方法的「AI 调度只读/预检/校验」总门面

`Scheduling/SchedulingAiToolFacade.cs:35-100` 同时承担五类职责：

- 只读诊断：`GetOverviewAsync` / `GetJobListAsync` / `GetJobLogsAsync` / `GetJobDiagnosisAsync` / `GetJobExecutionDetailAsync` / `GetJobInstancesAsync` / `GetMisfireRecordsAsync`（38-62）
- 执行器/定义目录：`GetExecutorDirectoryAsync` / `GetCustomJobDefinitionAsync`（65-70）
- 计划解释与配置快照：`ExplainTriggerPlanAsync` / `GetSchedulerConfigAsync`（73-77）
- 写前预检：`PrecheckTriggerAsync` / `PrecheckPauseAsync` / `PrecheckResumeAsync` / `PrecheckAddJobAsync` / `PrecheckUpdateJobAsync`（80-96）
- 参数契约校验：`ValidateJobParameters`（99）

同一文件还混放了 `ISchedulePlanExplainer` 端口与 13 个 DTO/常量类型。`PrecheckPauseAsync` 与 `PrecheckResumeAsync`（84-89）签名与 XML 注释逐字相同（复制粘贴痕迹）。

**建议**：按 A/B/C 三类工具切分为 `ISchedulingInsightFacade`（概览/日志/诊断/实例/misfire）、`ISchedulingJobAdminFacade`（执行器目录/定义/计划解释/配置快照/预检）、`ISchedulingParameterValidator`（或直接复用 `JobParameterSchemaValidator`）；DTO 按子域拆文件。

#### 1.3 【中】`ITokenService` —— 13 个方法，签发/会话/refresh/设备撤销四职责混装，且与 `IUserSessionManager` 重叠

`Auth/ITokenService.cs:10-53`：

- JWT 签发：`CreateAccessTokenAsync`、`CreateRefreshToken`、`SessionKey`
- 会话存储：`SaveSessionAsync`、`LoadSessionAsync`、`RemoveSessionAsync`、`RevokeAsync`
- refresh 存储：`StoreRefreshTokenAsync`、`RedeemRefreshTokenAsync`、`RevokeRefreshTokenAsync`
- 设备撤销：`RevokeByDeviceAsync`、`IsDeviceRevokedAsync`、`ClearDeviceRevocationAsync`

同时 `Auth/IUserSessionManager.cs:10-35` 又声明了 `RevokeByTokenAsync`（注释「会话 + refresh 清理 + session-revoked 广播一次完成」）、`RevokeByDeviceAsync`、`RevokeByUserAsync`，两侧都自称「撤销统一入口」（`ITokenService.cs:28-29` 与 `IUserSessionManager.cs:16-18`）。这是典型的职责边界模糊：撤销到底由谁编排，从契约上无法判断。

**建议**：`ITokenService` 收敛为纯签发/校验；会话与 refresh 的存取归 `ISessionStore`/`IRefreshTokenStore`；对外只保留 `IUserSessionManager` 作为撤销/刷新唯一编排入口。

#### 1.4 【中】文件级「契约大杂烩」（按行数聚合，而非按子域拆分）

单文件类型数最多的几份：

| 文件 | 类型数 | 行数 | 混放内容 |
| --- | --- | --- | --- |
| `Ai/AiAgentContracts.cs` | 27 | 278 | 草稿/快照配置、MCP/技能/子智能体引用、运行时读取端口 `IAiAgentRuntimeReader`、JSON 哈希编解码 `AiAgentConfigJson`、**安装种子 DTO**（`AiPromptSeed`/`AiAgentSeed`/`AiProviderModelPresetSeed`） |
| `Ai/AiQuotaDtos.cs` | 20 | 368 | 三组枚举/映射、策略 Bo/Vo、绑定 Bo/Vo、试算候选、读投影 `AiQuotaEntry` |
| `Dtos/System/AiAssetDtos.cs` | 19 | 231 | 提示词/智能体/版本/发布/回滚/归档/草稿丢弃/配置 Diff 等 19 个 DTO |
| `Scheduling/SchedulingAiToolFacade.cs` | 13 | 183 | AI 门面 + 计划解释端口 + 诊断/预检/快照 DTO |
| `Ai/AiKnowledgeIndexingContracts.cs` | 13 | 169 | 分块/增强/元数据抽取/过滤操作符 + 别名表 + 索引租约 |
| `Workflow/IWorkflowAiToolFacade.cs` | 13 | 141 | 7 个方法端口 + 12 个 DTO |

其中 `AiAgentContracts.cs` 把「运行时读取端口」「配置 JSON 编解码」「安装种子声明」三类不同生命周期的类型塞在同一文件，读者很难意识到 `AiAssetSeedBundle` 属于安装期模型；`SchedulingAiToolFacade.cs` 把端口名当作文件名，但实际同时承载了另一端口与全部 DTO。

**建议**：`AiAgentContracts.cs` 按「草稿/快照配置 | 运行时读取端口与目录 | 安装种子」拆 3 个文件；`AiQuotaDtos.cs` 按「策略 | 绑定 | 试算/读投影」拆；`SchedulingAiToolFacade.cs` 将 DTO 与 `ISchedulePlanExplainer` 移出，文件名与主类型保持一一对应。

#### 1.5 【低-中】`JobParameterSchemaValidator` —— 契约层里的手写 Schema 引擎

`Scheduling/JobParameterSchemaValidator.cs`（231 行）在契约层实现了完整的 JSON 解析、schema 关键词判定与问题收集：`ValidateObject`（101-161）串行处理 `additionalProperties`/`required`/`properties`，`ValidateValue`（163-219）逐关键词判定。它被注册期自检、应用层命令、AI 预检、测试 4 条路径共用（这点合理），但**放在契约层且无专门门禁与测试归属说明**；同时它只校验 `properties` 顶层，遇到 `array` 类型只做 `ValueKind == Array` 判断，不校验 `items`——而 `AiAgentRunContracts.cs:146-168` 的 `AiAgentRunTaskSchema` 声明了 `"items": {"type": "string"}` 与 `"items": {"type": "integer"}`，注释却说「只使用 JobParameterSchemaValidator 支持的子集」，实际是**声明了但被静默忽略**。

**建议**：要么把校验器移到 `MudAdmin.Infrastructure.Abstractions` / `Platform.Scheduling`（契约层只留 DTO 与问题记录类型），要么在契约层保留但明确标注「可执行逻辑例外」并补齐能力矩阵；`array.items` 要么实现校验，要么从 `AiAgentRunTaskSchema` 与文档中移除并注明由应用层校验。

#### 1.6 【低】`Models/LoginUser.cs` —— 27 个可变字段的会话快照

`Models/LoginUser.cs:16-123` 有 27 个可写属性，并混入 `IsSuperAdmin`（109-112）与 `GetLoginId`（115-123）两段判定/拼接逻辑；作为跨进程缓存序列化对象可理解，但它同时被 `CurrentUserAmbient` 作为环境值消费，是所有横切能力的公共载体。没有明显可拆的独立子对象，此处仅提醒新增字段会持续放大该类型，建议新增会话维度优先考虑独立小对象而不是继续平铺。

---

### 2. 模块化幻象（拆分是否真实 / 语义是否内聚）

#### 2.1 【中】同一「提案载荷编解码」职责被复制成 6 份，且异常兜底语义不一致

以下六处都在做同一件事——「用 `JsonDefaults.Web` 序列化/反序列化一个持久化载荷，损坏时返回哨兵」：

- `Ai/AiChatContracts.cs:99-122` `AiAttachmentJson`（损坏→空集合 `[]`）
- `Ai/AiChatContracts.cs:188-209` `AiCitationJson`（损坏→空集合 `[]`）
- `Ai/AiAgentContracts.cs:234-245` `AiAgentConfigJson`（损坏→抛 `JsonException`，与前两者相反）
- `Ai/AiAgentRunContracts.cs:104-120` `AiAgentRunTaskOptions.Parse`（空白/损坏→`null`，且用 `JsonDefaults.Storage`）
- `Workflow/WorkflowProposalPayloads.cs:38-64` `WorkflowStartPayload` + `132-158` `WorkflowCompletePayload`（两份结构完全相同）
- `Scheduling/SchedulingToolPayloads.cs:35-80` `SchedulingActionPayload`（三组 Serialize/Deserialize + 私有 `TryDeserialize<T>`）
- `Documents/IDocumentDraftWriter.cs:32-58` `DocumentDraftPayload`

每份都各自重复 `SerializerOptions = JsonDefaults.Web` + `if (IsNullOrWhiteSpace) return...` + `try/catch (JsonException)`。这不是职责拆分，而是**同一职责被碎片化散落到 6 个文件**：新增一种载荷要再抄一份，且「损坏数据是静默吞掉还是报错」在三处已有三种不同答案（`[]` / `null` / 抛异常）。

**建议**：在 Contracts 内建一个 `PayloadJson` 通用编解码工具（`Serialize<T>` + `TryDeserialize<T>`，并显式区分「空文本」「格式损坏」两种返回，调用方按语义决定降级还是报错），各载荷类只保留一次 `JsonDefaults` 引用或直接复用；损坏语义在一处定义后调用方对齐。

#### 2.2 【中】同一投影存在两套 DTO：登录角色/岗位 vs 系统角色/岗位；缓存统计 vs 监控命令统计

- `Models/LoginUser.cs:6,11` 的 `RoleDto(RoleId, RoleName, RoleKey, DataScope, Status)`、`PostDto(PostId, PostCode, PostName)`，与 `Auth/ILoginUserStore.cs:17,20` 的 `LoginRole(...)`、`LoginPost(...)` **字段完全一致**。
- `MudAdmin.Identity/Authentication/LoginUserBuilder.cs:110-111` 因此要逐字段 `new RoleDto(r.RoleId, ...)` 转换，`Persistence.FreeSql/Directories/LoginUserStore.cs:74-75` 做反向转换——两个同构模型之间的搬运是纯噪声，任何新增字段都要两处同步。
- `Caching/ICacheAdmin.cs:4` 的 `CacheCommandStat(string Name, string Value)` 与 `Dtos/Monitor/MonitorDtos.cs:109-116` 的 `CacheCommandStatVo { Name, Value }` 同样是一份数据的两个投影。

**建议**：登录投影与 `LoginUser` 共用同一组 DTO（将 `LoginRole`/`LoginPost` 改为 `RoleDto`/`PostDto` 或反之），删除转换代码；缓存监控 DTO 二选一，或在映射处说明缘由此处已有 `CacheListInfoVo` 直接消费 `CacheCommandStat`，无需再定义 `CacheCommandStatVo`。

#### 2.3 【中】同一「调度目标寻址」概念存在两套表示

`scheduling/SchedulingToolPayloads.cs:11-25` 定义了 `SchedulingTriggerActionPayload(ExecutorName, JobKey, Group, JobParams, WfContext)` 与 `SchedulingTargetActionPayload(ExecutorName, JobKey, Group, Action)`，而 `Scheduling/SchedulingAiToolFacade.cs` 的预检方法 `PrecheckTriggerAsync(executorName, jobKey, group, jobParams)`、`PrecheckPauseAsync(executorName, jobKey, group)`、`PrecheckAddJobAsync(CustomJobBo body)` 又各自展开成裸参数；`Dtos/Monitor/JobManagementDtos.cs:129` 的 `TriggerJobRequest(Name, JobKey, Group, JobParams, WfContext)` 是第三份同构表达（只是 Name 命名不同）。同一寻址规则的校验（二选一、group 默认值）分散在三处。

**建议**：抽 `JobAddress`（或复用 `SchedulingTargetActionPayload` 的地址部分）作为预检入参与载荷的共用结构，避免「预检一遍、提案一遍、触发再一遍」各写各的。

#### 2.4 【正面】端口拆分真实且内聚的部分

- `Documents/` 的版面/归一化/OCR/渲染端口（`IDocumentLayoutAnalyzer`、`IDocumentPageNormalizer`、`IDocumentOcrEngine`、`IDocumentRenderer`）每个只有 1 个核心动作 + 可用性标志，失败语义（返回 `null`/带 `FailureKind` 的结果、不抛）写在契约上，编排留在适配器。
- `Security/ResourceAuthorization/ResourceAccessDescriptor.cs` 把「模块声明的资源语义」与「内核求值」分离，描述符本身是纯数据，`AllActionBits` 是唯一派生计算，没有把判定逻辑塞进契约。
- `Documents/DocumentTextContracts.cs:129-136` 的 `DocumentTextResult.Ok/Fail` 工厂与 `Documents/DocumentTextContracts.cs:111-112` 的 `OcrApplied` 派生属性，把「单一事实源」内聚在记录自身，是契约层允许的少量行为。

---

### 3. 无架构意识（方法签名冗长 / 跨模块数据靠长参数传递，而非合理对象或接口）

#### 3.1 【高】位置参数记录过长，且派生字段靠手工重复列字段

- `Documents/DocumentExtractionLimits.cs:10-32`：16 个位置参数 + 2 个 `init` 属性，构造调用散落各处且全靠位置对应。
- `Documents/DocumentExtractionLimits.cs:56-86`：`OcrExecutionProfile` 14 个位置参数；`DigestKey`（75-77）把 14 个字段**再手写一遍**传给 `BuildDigest(14 参数)`（79-82）。只要新增一个字段忘记同步 `DigestKey`，索引摘要与缓存键就会静默沿用旧口径——正好踩中文件头注释强调的「必须进入索引 digest 与抽取缓存键」的硬约束。`DocumentLayoutProfile.DigestKey`（96-97）同理。
- `Ai/AiKnowledgeIndexingContracts.cs:5-26`：`AiKnowledgeIndexChunk` 18 个位置参数。
- `Ai/AiAgentRunContracts.cs:55-72,186-210,227-244`：`AiAgentRunListItem` 16 字段、`AiAgentRunDetails` 24 字段、`AiAgentRunTrailResult` 16 字段，三者前缀字段大量重复。
- `Dtos/Install/InstallDtos.cs:132-152`：`InstallStatusVo` 20 字段，其中还包含 `CurrentConfig` 这样的嵌套对象与 4 个并列布尔（`ConfigWritable/TokenRequired/TokenVerified/Locked`）。

**建议**：`OcrExecutionProfile`/`DocumentLayoutProfile` 的 `DigestKey` 改为对属性清单的单一驱动（如反射排序字段或集中字段元组常量）并加「字段数=摘要项数」单测；`DocumentExtractionLimits` 改为分组对象（`OcrLimits`/`RegionDescribeLimits`）或使用 `with` + 命名初始化；`AiAgentRun*` 抽取共享前缀基类/组合对象（如 `AiAgentRunHeader`）避免列表/详情/轨迹三份漂移；`InstallStatusVo` 拆为「状态 + 配置 + 预检结果」组合。

#### 3.2 【中】跨模块端口用裸参数平铺，未用已有的过滤/分页对象

- `Scheduling/SchedulingAiToolFacade.cs:45-47`：`GetJobLogsAsync(jobName, executorName, status, logType, beginTime, endTime, keyword, page, pageSize, ct)` 9 个业务参数 + 取消令牌；同类文件里已有 `AiAgentRunListFilter`（`AiAgentRunContracts.cs:174-181`）与 `AiQuotaQueryFilter`（`AiQuotaDtos.cs:128-135`）这种过滤对象模式，此处却退化为平铺。
- `Directory/ISystemDirectory.cs:41-58`：`ListUsersInScopeAsync(code, name, deptId, pageNum, pageSize, permissionKey, ct)`、`ListUsersAsync`、`ListWorkflowUserOptionsAsync`、`ListRolesAsync`、`ListPostsAsync` 全部以裸参传筛选条件，而程序集自带 `Querying/PageQuery`、`PageRequest`。
- `Documents/DocumentExtractionLimitsFactory.cs:31-34`：`ForIndex(rag, maxOcrPages, ocrBudgetSeconds, renderDpi)` 把三个同源限值作为孤立参数传入，调用方必须知道四个字段的配对关系。

**建议**：新增 `JobLogQuery`、`DirectoryListQuery`（或复用 `PageQuery`）过滤对象；`ForIndex` 改为接收一个 `DocumentIndexLimitsOverride` 或直接从解析档位枚举推导，避免同源数值在调用链上拆散。

#### 3.3 【中】共享规则「唯一来源」的契约收口是好做法，但位置不统一

`Ai/AiToolKeys.cs`、`Ai/AiSchedulingToolNames.cs`、`Ai/AiWorkflowToolNames.cs`、`Ai/AiPendingActionKinds.cs`、`Workflow/WorkflowProposalPayloads.cs:83-102`（`WorkflowProposalCodes`）、`Scheduling/CustomJobContracts.cs:9-32`、`Dtos/Monitor/JobManagementDtos.cs:200-213` 都把跨程序集字面量收口为常量类，避免了多处拼写漂移，这是正面实践。但同类常量散落在 `Ai/`、`Dtos/Monitor/`、`Scheduling/`、`Workflow/` 四个目录，且存在 `JobWorkerStatus` 放在 `Dtos/Monitor/JobManagementDtos.cs`（一个 DTO 文件里夹常量类）、`AiChatErrorCodes` 夹在 `AiChatContracts.cs` 的情况，查找成本高。

**建议**：为跨程序集「协议码/工具键/权限码」建立一致位置约定（如 `Ai/` 下 `*Codes.cs` 或 `Protocol/` 子目录），至少把常量类从 DTO 聚合文件中独立成文件。

---

### 4. 代码膨胀（冗长 if-else 链 / 深层嵌套 / 可用策略或表驱动简化）

#### 4.1 【中】`JobParameterSchemaValidator`：串行 if 链 + 逐关键词扩展的膨胀点

`Scheduling/JobParameterSchemaValidator.cs`：

- `ValidateObject`（101-161）把「additionalProperties 白名单 → required 缺失 → properties 逐项」三段逻辑挤在同一方法，其中还嵌了两次 `schema.TryGetProperty(...)` 与一次三元表达式取 `allowed`（113-116），最深层嵌套 4 层（`if` → 内层 `if` → `foreach` → `if`）。
- `ValidateValue`（163-219）按 `type` → `string/pattern` → `number/minimum/maximum` → `enum` 串行 `if` 产出 `yield return`；每加一个 schema 关键词就再加一段 `if`，方法线性膨胀。`pattern` 判定（183-189）把 `JsonElement.String` 拆成两行条件后调用 `Regex.IsMatch`，**未传超时**也未缓存正则（每次调用重新解析模式），对不可信/长文本存在 ReDoS 与性能风险。
- `MatchesType`（221-230）已是 switch，是正面写法，但只覆盖顶层值类型，与方法内“关键词判定”职责未统一。

**建议**：把关键词判定抽成「关键词 → 校验委托」的规则表（`IReadOnlyDictionary<string, Func<...>>`）或每个关键词一个私有方法，`ValidateValue` 只做类型分发与枚举规则；`Regex` 使用 `RegexOptions.NonBacktracking` 或带 `matchTimeout` 并缓存编译结果；顺带补齐 `array.items` 或明确不支持。

#### 4.2 【中】`ClientPolicyRules.MatchPath` / `MatchAnyIp`：多分支 + 内联算法，契约层不易读也难被门禁看护

`Directory/ClientPolicyRules.cs`:

- `MatchPath`（17-43）用「空规则 → 通配 `*`/`/**` → 无 `*` 精确 → `/**` 前缀 → `/*` 前缀 → 兜底通配」六段提前返回，`/**` 分支里还内联了 `path.AsSpan().StartsWith(...) && (path.Length == prefixLength || path[prefixLength] == '/')`（34-35）；判断顺序隐式决定语义（例如 `/*` 条件还额外要求 `IndexOf('*') == Length - 1`，38），读起来需要自行推演规则优先级。
- `MatchAnyIp`（45-92）在 48 行里完成 CIDR 解析、通配后缀、精确比较三层判定，循环内嵌三层 `if`（`slash>0 && addressBytes is not null && TryParse && TryParse` 多条件行 68-71），再下钻 `InNetwork`（97-128）做位掩码计算。
- 两个 `MatchPath`/`MatchWildcard`（130-168）其实是两种独立规则语法，被堆在同一个静态类里。

**建议**：把「路径规则」与「IP/CIDR 规则」拆成两个类型（`PathPolicyRule`、`IpPolicyRule`），各自用「规则种类枚举 + 编译后的谓词」替代 `if` 链（`MatchPath` 可按 `/**`、`/*`、含 `*` 通配、精确四条策略分派），并为每条策略补独立单测；`Regex`/Span 手工算法保留在可测的独立文件而非靠近 DTO 的目录。

#### 4.3 【低-中】`AiQuotaSources` 三份平行 switch

`Ai/AiQuotaDtos.cs:57-91` 对同一个 `AiQuotaSource` 枚举写了 `ToCode`、`ToDisplayName`、`ToSubjectType` 三个 9 分支 switch（70-82、57-68、85-91）。新增来源档位必须同时改三处，漏一处就会编译通过但对外码/中文名/主体类型错位。

**建议**：改为一张静态描述表（`AiQuotaSourceDescriptor` 含 `Code`、`DisplayName`、`SubjectType`）或让枚举值携带元数据（`[Description]`/自定义特性 + 单一查表扩展），三个方法都从同一表查。

#### 4.4 【低】`PageQuery.BuildOrderItems` 的循环 + switch + 三处重复抛错

`Querying/PageQuery.cs:38-76`：校验长度（46-49）→ 清洗字符并转下划线（50-51）→ 兼容方向词（54）→ 拆分并校验长度（56-61）→ 循环内 `switch` 决定 asc/desc 并抛错（68-73）。三处 `throw new ServiceException("排序参数有误")` 文案相同，逻辑本可收敛为「解析函数返回 `OrderByItem?`，外层统一判定失败」。同时 `OrderByColumn` 的形态清洗放在契约层（与 `OrderByMapper` 白名单是两层防线，这点注释已说明，可接受），但方法本身偏长，可继续拆分。

#### 4.5 【低】`JobInfoExportVo.From` / `ResourceAccessSchemaVo.From`：展示映射 + 三处 switch 写在 DTO 里

- `Dtos/Monitor/JobManagementDtos.cs:94-125`：`From(JobInfoVo)` 里 `TriggerType`、`Source`、`SyncState` 三个 switch 负责把稳定码映射成中文，`Status` 用三元表达式按 `Scheduled/Paused` 派生，`Retry`/`Manageable`/`Registered` 把布尔拼成中文串。导出展示语义混入契约 DTO，且 `ReadConverterExp` 已在同文件其它导出列重复表达同一套中文映射（57-58、`SysExportDtos.cs` 各处），形成两套展示口径。
- `Security/ResourceAuthorization/ResourceGrantDtos.cs:83-100`：`ResourceAccessSchemaVo.From` 把描述符转 VO 并 `.ToString()` 输出枚举名，`Fallback`/`GrantMode`/`DeptMatch` 的线协议依赖 enum 成员名（PascalCase），而项目其它地方（如 `AiQuotaSources`、`PushType`）使用稳定小写字符串常量——契约编码风格不统一。

**建议**：`From` 映射移到表示层导出器/控制器映射器（Contracts 只留纯数据），或抽一个共享的码→中文映射器；`ResourceAccessSchemaVo` 的枚举输出与稳定字符串码口径需要前端契约用例固定，避免重命名枚举成员破坏线协议。

#### 4.6 【低】`CacheCatalog` 内嵌授权判定并抛领域异常

`Caching/CacheCatalog.cs:43-60`：`EnsureAccessible` / `EnsureKeyAccessible` 直接读取 `ICurrentUser` 并 `throw new DomainException("没有访问权限")`。这使一个「缓存目录常量表」同时承担了访问控制决策。代码很短，但把授权语义放在契约静态类里，会让缓存监控端点与非 Web 路径对权限的理解分散。

**建议**：目录类只保留清单与查找/匹配；「超管门控」改由应用层策略或过滤特性处理（如已在别处的授权管线），或至少把判定方法移到带测试的授权服务中。

---

### 5. 架构腐化（是否破坏既有结构连贯性 / 是否引入与既有架构约束冲突的依赖）

#### 5.1 【中】契约层「可执行逻辑」不断累积，但没有任何门禁识别纯度或宽度

逐项清点契约层内的非声明式代码：

| 文件 | 性质 | 体量 |
| --- | --- | --- |
| `Scheduling/JobParameterSchemaValidator.cs` | JSON Schema 解析与校验引擎 | 231 行 |
| `Directory/ClientPolicyRules.cs` | 路径通配 + IP/CIDR 匹配算法 | 169 行 |
| `Documents/DocumentExtractionLimitsFactory.cs` | `AiOptions` → `DocumentExtractionLimits` 配置映射 | 96 行 |
| `Ai/AiAgentConfigSchema.cs` | 149 行内嵌 JSON Schema 字符串 | 162 行 |
| `Querying/PageQuery.cs` | 排序参数清洗、拆分、方向解析 | 77 行 |
| 6 处载荷编解码类 | JSON 序列化/容错反序列化 | 见 §2.1 |
| `Models/LoginUser.cs`、`Caching/CacheCatalog.cs` | 派生判定 / 权限门控 | 见 §1.6、§4.6 |

从分层定位看，`Api.Contracts` 的既定约束是「端口与 DTO 的契约层，零基础设施依赖」，上述代码虽未引入第三方依赖，但已超出「契约/声明」本身；`GodClassArchitectureTests` 的覆盖目录不含 `framework\MudAdmin.Api.Contracts`，也没有接口成员数/类型复杂度上限的门禁，因此 `ISystemDirectory`（27 方法）、`ISchedulingAiToolFacade`（17 方法）可以无感越过模块层同类的结构预算。**新增代码正在沿着「需要复用 → 放进 Contracts」的惯性持续把实现逻辑拉入契约层，而门禁不会提示。**

**建议**：明确契约层边界并加门禁（例如 `ContractsPurityArchitectureTests`：非白名单文件禁止出现 `static class` 方法体、禁止 `Regex`/`JsonDocument.Parse`/`try-catch`，白名单登记上述文件与理由；`InterfaceWidthArchitectureTests`：接口方法数上限 + 登记例外），把可执行逻辑逐步移到 `SharedKernel`（纯算法）或对应适配器/应用层（校验/映射）。

#### 5.2 【低】依赖面本身合规，未发现越层依赖

- `.csproj` 仅 `SharedKernel` + `Mediator.Abstractions`，无 ORM/Redis/Web/第三方基础设施包。
- `Contracts` 内跨目录 using 均在程序集内部与 `SharedKernel`（如 `DocumentExtractionLimitsFactory.cs:1` 引 `SharedKernel.Options`），无反向依赖 `MudAdmin.Domain`/`Application`/适配器。
- `JsonSerializationArchitectureTests` 的判据（禁止 `new JsonSerializerOptions`、序列化调用须引用统一配置档）在契约层全部满足：编解码统一 `JsonDefaults.Web/Storage`。
- 无 `DateTime.Now/Today`，`PushPayload.Of`（`PushMessages.cs:32-36`）使用 `DateTimeOffset.UtcNow`，符合时间约束。
- 无重复类型名、无未被引用的孤立 DTO 迹象（抽查 `RoleDto`/`PostDto` 有 Identity 使用，`CacheCommandStat` 有 `ICacheAdmin` 使用）。

#### 5.3 【中】注释与文档漂移（新增代码破坏连贯性的直接证据）

| 位置 | 现象 |
| --- | --- |
| `Dtos/System/SysAiModelDtos.cs:164-169` | `FallbackChain` 上同时挂着旧 `/// <summary>降级模型标识…单层降级…</summary>`（164-167）与新 `/// <summary>有序降级链（≤3 层…）</summary>`（168）：旧说明已被新语义取代却未删除，XML 文档生成会出现双 summary/语义冲突 |
| `Ai/AiAgentContracts.cs:90` | `public sealed record AiAgentQuestionRecommend(...);/// <summary>智能体级长期记忆开关…</summary>` 两声明与注释挤在同一行（161 字符），`AiAgentMemoryConfig` 丢失了正常的类型级文档，且行尾 `///` 不被 `CommentHygieneArchitectureTests.ClassifyLines`（只认 `TrimStart().StartsWith("//")`）识别，G-5 门禁漏检 |
| `Workflow/IWorkflowAiToolFacade.cs:8` | 注释写「提案写能力在后续阶段并入同一端口」，但接口（38-46）已包含 `CreateStartProposalAsync`/`CreateCompleteProposalAsync`，属于过期的阶段说明 |
| `Push/IPushSessionManager.cs:5` | 注释写「SSE 长连接会话按 (userId, token) 登记」，而 `backend/AGENTS.md` 现行硬约束是「按 (userId, connectionId) 登记；connectionId 缺省退化为按 token」——契约注释与架构约束不同步 |
| `Scheduling/JobExecutorRegistryPort.cs:1-2` | 文件首两行重复 `using MudAdmin.Api.Contracts.Scheduling;`（同一命名空间自引用） |
| `Ai/AiChatContracts.cs:136-144` | `AiChatRequest` 位置参数未按全文件风格缩进（首行参数顶格），`AiAgentContracts.cs:122-123` 参数内联注释插在参数列表里，风格漂移 |

**建议**：修正上述 6 处（删除旧 summary、把行尾 `///` 恢复独立行、更新过期阶段说明与登记语义、删除重复 using）；给 `CommentHygieneArchitectureTests` 增加「含 `///` 的非行首注释」检测用例（金丝雀），防止同类破损再次逃逸。

#### 5.4 【低】`AiAgentRunParamKeys` 与 `AiAgentRunTaskOptions` 的手工同步

`Ai/AiAgentRunContracts.cs:128-140` 用 10 个字符串常量复述了 `AiAgentRunTaskOptions`（78-89）的 camelCase 字段名；`.Parse` 依赖 `JsonDefaults.Storage` 的大小写不敏感匹配。字段改名/增删时，常量表不会报错但会与真实 JSON 键漂移。属既有约定，建议加一份「常量键集合 == `JsonSerializer.Serialize(new AiAgentRunTaskOptions(...))` 的键集合」单测守卫。

---

## 三、做得好的地方（避免只挑刺）

1. **分层与依赖面干净**：仅依赖 `SharedKernel` + `Mediator.Abstractions`；权限/数据目录/向量/文档/调度等端口抽象在契约层可见，边界与 `backend/AGENTS.md` 一致；`ILoginUserStore`、`ISystemDirectory`、`IAiDocumentReader` 等注释写清了「唯一入口 / 失败语义 / 不泄漏实体」，对实现方有约束力。
2. **共享协议码收口**：`AiToolKeys`、`AiSchedulingToolNames`、`AiWorkflowToolNames`、`AiPendingActionKinds`、`WorkflowProposalCodes`、`CustomJobSources`、`AiChatErrorCodes`、`JobRetryDefaults` 等把跨程序集字面量集中为单一来源，直接避免路由/授权失配。
3. **文档解析领域的坐标系与失败语义契约设计与实现一致**：`DocumentTextResult` 用 `OcrApplied` 派生、`Ok/Fail` 工厂、`UnreadablePages/OcrPages` 单一事实源；`DocumentNormalizedPage.ToSource*` 把 90/180/270 逆映射唯一实现内聚在记录内；`IDocumentOcrEngine`/`IDocumentLayoutAnalyzer` 明确「失败不伪造、以分类/注记返回、仅取消上抛」。
4. **精简的策略端口**：`IAiToolActionExecutor` 只有 `ToolKey` + `ExecuteAsync`，可选幂等增强用派生接口 `IAiToolProposalActionExecutor`（`Ai/IAiToolProposalActionExecutor.cs:7-12`），比塞进同一个接口更可控，是接口隔离的正面范例。
5. **注释卫生整体达标**：无工单/章节号、无装饰线、`docs/` 引用 ≤2 处、连续注释块未超限；多数 XML 文档对调用方语义（失败、空值、互斥关系）说明到位。
6. **无重复类型名、无时间/JSON 违规**：630 个类型无同名冲突，`DateTime.Now`/`new JsonSerializerOptions` 均为 0。

---

## 四、整改优先级建议

### P1（结构债，建议尽快收敛）

1. **拆 `ISystemDirectory`**：纯目录读与工作流办理人解析分离；分页/筛选改查询对象；补接口宽度门禁（登记例外清单）。
2. **拆 `ISchedulingAiToolFacade` 与收敛 `ITokenService`/`IUserSessionManager` 边界**：按「只读诊断 / 管理预检 / 参数校验」拆端口；撤销与刷新只保留一个编排入口。
3. **统一提案载荷编解码**：抽通用 `PayloadJson` 编解码器，替换 6 份重复实现，统一「空白/损坏」返回语义。
4. **消除重复投影 DTO**：`RoleDto`/`PostDto` 与 `LoginRole`/`LoginPost` 合并；`CacheCommandStat` 与 `CacheCommandStatVo` 二选一，同步删除 Identity/Persistence 中的逐字段转换。

### P2（契约层纯度与复杂度控制）

1. **建立契约层纯度与宽度门禁**（`ContractsPurityArchitectureTests` / 接口成员上限）：登记 `JobParameterSchemaValidator`、`ClientPolicyRules`、`DocumentExtractionLimitsFactory` 等现有例外与理由；后续新增静态实现进入白名单审查。
2. **`JobParameterSchemaValidator`**：关键词校验改规则表分发；`Regex` 加超时/缓存；决定 `array.items` 是支持还是从 schema 与文档中移除；评估是否把校验器移出 Contracts。
3. **`ClientPolicyRules`**：按路径规则/IP 规则拆类型，规则种类用策略分派替代顺序 if 链。
4. **长参数/摘要单点化**：`DocumentExtractionLimits`/`OcrExecutionProfile` 的 `DigestKey` 改字段驱动并加「字段-摘要一致性」单测；`DocumentExtractionLimits`、`AiKnowledgeIndexChunk`、`AiAgentRunDetails` 等超长记录按职责分组或组合；`GetJobLogsAsync` 与 Directory 分页改查询对象。

### P3（膨胀清理与文档一致性）

1. **`AiQuotaSources` 三份平行 switch** 改单描述表；**`PageQuery.BuildOrderItems`** 收敛重复抛错与解析步骤；**`JobInfoExportVo.From` / `ResourceAccessSchemaVo.From`** 展示映射移出 DTO 并统一枚举线协议编码风格。
2. **清理文档/注释漂移**：`SysAiModelDtos.cs:164-169` 双 summary、`AiAgentContracts.cs:90` 合并行、`IWorkflowAiToolFacade.cs:8` 过期阶段说明、`IPushSessionManager.cs:5` 登记语义、`JobExecutorRegistryPort.cs:1-2` 重复 using；给注释门禁补「行内 `///`」样例。
3. **文件级大杂烩按子域拆分**：`AiAgentContracts.cs`（配置/运行时/种子）、`AiQuotaDtos.cs`、`AiAssetDtos.cs`、`SchedulingAiToolFacade.cs`；常量类从 DTO 文件中独立成文件。
4. **`AiAgentRunParamKeys` 键集合守卫**：加单测断言常量集合与序列化输出键集合一致。

---

## 五、附：关键证据索引

| 位置 | 结论 |
| --- | --- |
| `framework/MudAdmin.Api.Contracts/MudAdmin.Api.Contracts.csproj:9-19` | 仅引用 SharedKernel + Mediator.Abstractions，依赖面干净 |
| `Directory/ISystemDirectory.cs:23-139` | 27 个方法，横跨用户/角色/岗位/部门 + 办理人解析 |
| `Scheduling/SchedulingAiToolFacade.cs:35-100` | 17 个方法，五类职责；84-89 两个预检注释逐字相同 |
| `Auth/ITokenService.cs:10-53`、`Auth/IUserSessionManager.cs:10-35` | 13 方法四职责；撤销统一入口重叠 |
| `Ai/AiAgentContracts.cs:127-277`（27 类型）、`Ai/AiQuotaDtos.cs`（20 类型）、`Dtos/System/AiAssetDtos.cs`（19 类型） | 文件级大杂烩 |
| `Scheduling/JobParameterSchemaValidator.cs:11-230` | 契约层手写 Schema 校验器；185 行 `Regex.IsMatch` 无超时；101-161/163-219 串行 if 链 |
| `Directory/ClientPolicyRules.cs:6-168` | 路径通配 + CIDR 匹配算法；`MatchPath` 六段分支、`MatchWildcard` 两指针循环 |
| `Documents/DocumentExtractionLimitsFactory.cs:15-96` | 契约层配置→运行时 limits 映射，96 行 |
| `Ai/AiChatContracts.cs:99-122,188-209`、`Ai/AiAgentContracts.cs:234-245`、`Ai/AiAgentRunContracts.cs:104-120`、`Workflow/WorkflowProposalPayloads.cs:38-64,132-158`、`Scheduling/SchedulingToolPayloads.cs:35-80`、`Documents/IDocumentDraftWriter.cs:32-58` | 6 份重复载荷编解码；异常兜底语义三套（`[]`/`null`/抛） |
| `Models/LoginUser.cs:6,11`、`Auth/ILoginUserStore.cs:17,20`、`MudAdmin.Identity/Authentication/LoginUserBuilder.cs:110-111` | `RoleDto`/`PostDto` 与 `LoginRole`/`LoginPost` 同构两套 + 逐字段拷贝 |
| `Caching/ICacheAdmin.cs:4`、`Dtos/Monitor/MonitorDtos.cs:109-116` | `CacheCommandStat` 与 `CacheCommandStatVo` 两套投影 |
| `Scheduling/SchedulingToolPayloads.cs:11-25`、`Scheduling/SchedulingAiToolFacade.cs:80-96`、`Dtos/Monitor/JobManagementDtos.cs:129` | 调度目标寻址三套表示（两份载荷 + 裸参数 + `TriggerJobRequest`） |
| `Documents/DocumentExtractionLimits.cs:10-32,56-86` | 16/14 位置参数；`DigestKey`/`BuildDigest` 手工复述 14 字段 |
| `Ai/AiKnowledgeIndexingContracts.cs:5-26`、`Ai/AiAgentRunContracts.cs:55-72,186-210,227-244`、`Dtos/Install/InstallDtos.cs:132-152` | 18/16/24/16/20 字段位置记录 |
| `Scheduling/SchedulingAiToolFacade.cs:45-47`、`Directory/ISystemDirectory.cs:41-58` | 9 参 / 7 参裸参数分页与筛选，未用过滤对象 |
| `Ai/AiQuotaDtos.cs:57-91` | 同一枚举三份平行 switch |
| `Querying/PageQuery.cs:38-76` | 循环 + switch + 三处相同异常文案 |
| `Dtos/Monitor/JobManagementDtos.cs:94-125`、`Security/ResourceAuthorization/ResourceGrantDtos.cs:83-100` | DTO 内的展示/转换映射与枚举名直出线协议 |
| `Caching/CacheCatalog.cs:43-60` | 契约静态类内做权限门控并抛 `DomainException` |
| `Dtos/System/SysAiModelDtos.cs:164-169` | `FallbackChain` 重复/过期旧 summary |
| `Ai/AiAgentContracts.cs:90` | 文档注释与 record 声明同行（161 字符），G-5 判据漏检 |
| `Workflow/IWorkflowAiToolFacade.cs:8`、`Push/IPushSessionManager.cs:5` | 过期阶段说明；登记语义与 `AGENTS.md` 不一致 |
| `Scheduling/JobExecutorRegistryPort.cs:1-2` | 重复 `using` |
| `Ai/AiAgentRunContracts.cs:128-140,146-168` | 参数键常量手工复述；schema 声明 `items` 但校验器不校验 |
| `framework/MudAdmin.Api.Contracts/**`（全量扫描） | 0 处 `DateTime.Now`/`DateTimeOffset.Now`；0 处 `new JsonSerializerOptions`；630 类型无重名 |
