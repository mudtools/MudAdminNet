# PRD-38 · AI 智能体图编排节点参数配置 Bug 修复与功能完善方案

> 版本：v1.2　状态：四视角评审修订与分阶段实施完成　日期：2026-12-28
> 角色：产品经理 + 系统架构师 + 高级程序员 + 质量保障
> 关联基线：`docs/需求说明-05-AI.md`、`docs/PRD/PRD-34-AI智能体编排与运行时能力完善方案.md`、`docs/PRD/PRD-36-AI智能体编排体验统一与工作台完善方案.md`
> 范围：`frontend/admin/src/views/ai/agent/edit` 编排图「节点属性」面板（控件声明、参数值口径、变量与输入别名编辑）、`modules/AiOrchestration` 节点参数 Schema/编译校验/运行期消费、宿主 `OrchestrationPublishRule` 图节点发布体检与工具候选只读接口
> 边界与前置：项目**未发布**，本方案**不做历史数据迁移、不保留旧格式兼容分支、不留双轨开关**，一次性切换契约与实现；与 PRD-36 的边界是「PRD-36 负责编辑承载、模式心智与配置/图接管关系，本方案负责节点参数本身的声明、控件、运行消费与体检闭环」，不重复改动编辑器外壳与路由

---

## 0. 摘要（先读这里）

1. **根因不是「漏配了几个下拉框」，而是 Schema 只表达了类型、没表达业务数据源与控件语义**：当前属性面板（`AgentWorkflowParams.vue`）把无 `enum` 的字符串一律渲染成自由输入框、把所有数组一律渲染成无候选 `tags` 输入框、把所有对象一律渲染成裸 JSON textarea。结果是模型 `modelKey` 靠手敲、工具 `toolNames` 下拉为空只能手填、`inputMap` 手写 JSON，甚至对象数组 `Variable.assignments` 被 tags 控件写成 `"[object Object]"`。
2. **审查与评审共核实 15 项问题（4 项 P0 直接损坏数据或阻断功能，B-01~B-15 见第 2 节台账）**，其中多个与选择器无关、但会在用户真正开始编排时立即爆发：
   - `OrchestrationPublishRule` 拿运行时函数名 `toolName` 去比对授权键 `toolKey`（形如 `business:xxx`）集合，导致 Tool 节点几乎必被 `node_tool_not_granted` 误阻断（B-01）；
   - Agent 节点的 `subAgentIds` / `mcpServerIds` 只声明了 Schema、运行期 Handler 和工具集装配完全没读取，用户填了也不生效（B-02）；
   - ID 数组声明 `items.type=integer` 经前端 `parseInt` 丢雪花 ID 精度（B-04）；`minItems`/`maxItems` 在 Schema 校验器注释里声称支持但代码未实现，`knowledgeIds` 空数组可绕过非空约束（B-05）。
3. **产品四个核心决策**：
   - **D1 声明式控件，不写前端 if-else 映射表**：后端 `paramSchema` 扩展标准 `title`/`description` 与非校验注解 `x-ui`（`widget`/`group`/`purpose`/`enumLabels`），前端用 **Widget 注册表**把 widget 映射到系统已有组件；`AiNodeParamSchema` 与 OpenAPI DTO 结构天然忽略 `x-ui`。
   - **D2 参数值与语义一步到位收口**：ID 数组元素统一为字符串（`"type":"string"` + `"format":"longId"`），后端同步改读取，根除精度丢失；工具函数名统一存 `name`（不混用 `toolKey`）；新增显式 `toolMode`（`whitelist` 默认 / `all`）取代「空数组 = 全量挂载」的隐式危险语义；普通工具、MCP 服务器、子智能体三类能力**独立声明、并集挂载**。
   - **D3 声明了就必须运行期生效**：补齐 `subAgentIds` / `mcpServerIds` 在 Agent 节点运行链路的装配，严格复用 `AiToolCatalog` 授权过滤、`McpToolSource` 白名单、`IAiSubAgentInvoker` 深度/循环约束与现有护栏中间件，**不新建第二套工具管线**；单工具直调（Tool 节点）与 Agent 多轮工具集分开入口，防止互相污染。
   - **D4 静态编译与资产体检分层不变**：`AiWorkflowCompiler` 保持无 DB 依赖的纯静态权威（修 `minItems`/`maxItems`、移除伪保留根 `env`、补 `inputMap` 别名合法性、统一 `params.xxx` 字段定位）；资产存在性/启用态/授权/循环引用校验统一收口在已有的 `OrchestrationPublishRule`；运行期模板未解析占位不再静默吞告警。

---

## 0A. 四视角评审结论与勘误记录（v1.1，2026-12-28 全量源码复核）

> 评审方式：对 v1.0 引用的后端模块、框架适配器、宿主与应用层、前端面板与共享组件逐文件打开源码核对，不按文档转述推断。
> 效力声明：正文 §1~§10 已按本节结论**原地修订为 v1.1 口径**，实施以修订后的正文 + 本节勘误表为准；v1.0 中被推翻的设计不再保留兼容分支（项目未发布，允许一步到位重构）。

### 0A.1 产品经理视角：问题真实性、必要性与最优解

- **问题真实性**：v1.0 台账 B-01~B-09、B-11、B-12 全部属实；B-10 中 `inputMap`（`{别名: 上游nodeId}`）属实，但 `structuredOutput` 根因**判断错误**——运行期把整个 `params.structuredOutput` 当 JSON Schema 对象解析（`AiNodeStructuredOutputs.ToResponseFormat` 直接 `JsonDocument.Parse(output.SchemaJson)` 传给 `ChatResponseFormat.ForJsonSchema`，契约 `record AiNodeStructuredOutput(string SchemaJson)` 的字段承载的就是对象原文），种子 `AiAgentTemplateSeeds.cs` 写的也是 `new { type = "object" }`。`{ schemaJson: "..." }` 只是个别测试夹具写法，不是真实契约。
- **评审新发现的 3 项遗漏缺陷（并入台账，一并修复）**：
  - **B-13（P1）**：`UserFillUp` 与 `Approval` 两个 Handler（`UserFillUpNodeHandler.cs:37`、`ApprovalNodeHandler.cs:44`）都读取 `replyTemplate`，但 Schema 未声明该字段且 `additionalProperties: false`，用户配了必报 `NODE_PARAM_UNKNOWN`。本次补 Schema 声明并配 `variable-textarea`。
  - **B-14（P1）**：`AiNodeParamSchema` 三个底层缺陷——(a) 必填与未知键 issue 的 `Field` 传裸属性名而 `Path` 传 `$` 父路径（嵌套对象缺字段时 `Field="maxAttempts"`、`Path="$.retryPolicy"`，直接拼 `params.` 会错定位成 `params.maxAttempts`）；(b) `additionalProperties` 只处理 `false`，忽略对象 schema（如 `inputMap` 的 `{"type":"string"}`），且 `properties` 不存在时提前 return 连 `additionalProperties:false` 都漏查；(c) 数组元素非字符串被静默忽略（`InputMapEntries` 忽略非字符串 value）。
  - **B-15（P1）**：ID 字符串化范围漏了两处——`AiWorkflowProjector` 除了 `mcpServerIds`/`subAgentIds`，`Retrieval.knowledgeIds` 也是 `long[]`（`AiWorkflowProjector.cs:55`）；`AiAgentTemplateApplier.ReplaceNode` 同样写入 `long[]` 数字数组并按数字 `0` 识别占位。
- **业务闭环与边界取舍（最优解收敛）**：
  1. 普通工具选择器**只包含内置/业务/检索/通用信息等普通工具**，不含技能工具（技能工具由智能体技能绑定与技能版本快照独立管理，运行期普通工具来源用 `Skills` 快照控制）——修正 v1.0 §3.2「普通工具含技能」的说法。
  2. `allowWriteTools` **只约束普通工具的 `WritesData` 过滤**：源码中 MCP 工具（`AiToolDescriptors.Mcp`）、子智能体工具（`AiToolDescriptors.Agent`）、技能工具的描述符 `Capability` 全部标为 `WritesFiles`，`WritesData` 均为 `true`！若按 v1.0 把 `ExcludeWriteTools = !allowWriteTools` 传给 `AiTurnToolsetRequest`，默认 `allowWriteTools=false` 会把用户显式勾选的 MCP 与子智能体**全部过滤光**。因此改为 `ExcludeWriteTools: false` 进目录，在装配后处理阶段只对普通工具应用 `AllowWriteTools || !WritesData`。Schema `allowWriteTools` 文案同步写明只作用于普通工具。
  3. 模板未选知识库时保留占位 `"0"`：`format:longId` 实际口径为**非负整数字符串（`>=0`）**，故 `"0"` 可通过静态 Schema 编译（保证套用模板即可预览/保存草稿）；真正未绑定知识库的拦截放在发布体检 `OrchestrationPublishRule`（`LongIdArrayParam(..., allowZero: true)` 把 `"0"` 送入 `GetHealthAsync` 健康查询，因查无此库按 `node_knowledge_unavailable` 阻断并定位 `params.knowledgeIds`），同时 `knowledgeIds` 声明 `minItems: 1` 拦截空数组，运行期不把未绑定占位当真实知识库检索。（v1.2 更正：此处替代 v1.1 所写的「`>0` 在编译期拦截」口径。）
  4. 错误点击定位本期只覆盖**画布编译 issues**（`editor.issues`）：发布体检 `OrchestrationPublishRule` 的 issues 只在发布接口返回，当前不在 `editor.issues` 中（v1.0 §3.6 误以为两者已统一在一个列表），不做跨接口体检合并重构，避免扩大范围。

### 0A.2 系统架构师视角：逻辑闭环、架构兼容与原方案勘误

| 编号 | v1.0 原设计（位置） | 源码核实结论 | v1.1 定稿修正（前后端闭环口径） |
| --- | --- | --- | --- |
| E-01 | 普通工具 `IsSelected` 用 `Skills(ToolNames: null, ...)` 保证全放行（§4.4.3） | **致命反转**：`AiToolSnapshotNames.IsSelected` 实现为 `skills is null \|\| (skills.ToolNames is not null && skills.ToolNames.Contains(toolName))`。`Skills != null` 且 `ToolNames == null` 返回 **false**，普通工具与子智能体会全部挂载为空 | 不改全局 `IsSelected`。`AiNodeToolsetBuilder.BuildForAgentAsync` 内做**双趟无预算解析再合并**：Pass A 传 `Skills: null` 拿普通工具与子智能体；Pass B（仅 `mcpServerIds.Count>0`）传 `Skills: new AiAgentSkillsConfig(ToolNames: [], McpServerIds: 字符串ID列表)` 且 `SubAgents: []` 专拿 MCP。详见 §4.4.3 |
| E-02 | `AiNodeToolsetBuilder` 构造注入 `IAiSubAgentInvoker`（§4.4.3） | **DI 启动失败**：`IAiSubAgentInvoker` 接口刻意不注册容器（`AiServiceCollectionExtensions.cs` 注明「随请求传入，不经容器」）；实现 `AiTurnEngine` 以具体类 Scoped 注册（`AddScoped<AiTurnEngine>()`），同在 `MudAdmin.AI` 程序集 | 构造函数注入具体类 `AiTurnEngine`（作 `SubAgentInvoker`）、`IAiAgentRuntimeReader`、`ICurrentClientDomain`（后两者均 Scoped 已注册）。生命周期同为 Scoped，兼容 `HostCompositionDiTests` |
| E-03 | 子智能体「防环与 graph 支持」由 `IAiSubAgentInvoker` 兜底（§4.4.3、§9 R-1/R-2） | 源码 `AiTurnEngine.InvokeAsync` 只校验 `Depth > MaxReferenceDepth`，**无独立防环集合**，且直接走单 Agent `ExecuteNonStreamAsync`（绕过 graph 分流）；`ApprovalMiddleware` 只记指标不产生提案，子智能体内部写提案留在子轮 `toolScope`，不会冒泡为外层节点 `PendingAction`（R-2 解除） | 目标口径定为**仅支持非 `graph` 模式（`Config.OrchestrationMode != "graph"`）的已发布子智能体**：发布体检对 graph 目标报 `node_subagent_unavailable` 阻断，运行期同样过滤 graph 目标，保证「体检与运行口径一致」。`AiSubAgentCallContext` 参数固定：`ParentTurnId: 0`（图节点无父对话轮次行，0 哨兵）、`Depth: 1`、`SessionId`（取作用域会话 ID）、`MaxReferenceDepth: AiTurnCallContext.DefaultMaxReferenceDepth`（=8）、`Preview: false`、`AutoRun: null`（子智能体内部写工具不自动执行，按子轮提案模式处理，返回可读结果文本） |
| E-04 | 把 `ListVisibleAsync` 提升到 `IAiToolCatalog` 接口（§4.7） | **跨层编译不过**：`AiTurnToolsetRequest` 定义在 `MudAdmin.AI.Tools`，而 `IAiToolCatalog` 在 `MudAdmin.Application`，Application 不能反向引用 `MudAdmin.AI` | `ListVisibleAsync` 留在具体类 `AiToolCatalog` 上，仅追加末尾可选参数 `bool applyBudget = true`（透传给 `ResolveEntriesAsync`）。宿主 Handler 直接注入 `AiToolCatalog`（已注册自身，宿主引用 `MudAdmin.AI`），调 `applyBudget: false` 避免默认 20 条预算截断候选 |
| E-05 | 候选接口返回全来源工具、前端按中文 `Source !== "MCP"` 过滤（§4.7、§5.2） | MCP 描述符 `Descriptor.Name` 是**原始工具名**，而运行期 `Function.Name` 是 `mcp_{serverId}_{base64url}`；前端按 `Source` 中文/英文过滤脆弱 | 后端在返回前直接按 `ToolKey` 前缀剔除 `mcp:`、`agent:`、`skill:`，只下发普通工具描述符（前端不再做来源字符串过滤）。`Tool` 节点 `toolName` 同样只从这些普通工具中选 |
| E-06 | 新端点 OpenAPI 分组「通常 `tool`」（§4.7） | 分组按路由前缀匹配，`"/tool"` 前缀是代码生成器工具；`/ai/tool/options` 前缀 `/ai` 落入 **`resource`** 分组 | 明确落 `resource` 分组（在 6 个允许分组并集内），更新 `openapi.baseline.json` 时核对 |
| E-07 | 新 `GetAiToolOptionsQuery` 与 Handler 一起放宿主 `AiToolHandlers.cs`（§4.7） | 既有先例：`GetAiToolListQuery` record 在 `MudAdmin.Application/Ai/AiToolQueries.cs`，Handler 在宿主 `AiToolHandlers.cs`（CQRS Handler 归属约束） | 严格照此先例：`GetAiToolOptionsQuery` 放 `Application/Ai/AiToolQueries.cs`，`GetAiToolOptionsQueryHandler` 放宿主 `AiToolHandlers.cs`，返回 DTO 放 `Api.Contracts/Ai/AiToolDtos.cs` |
| E-08 | `inputMap` 别名/上游报错新增 `NODE_INPUT_ALIAS_INVALID`/`NODE_INPUT_UPSTREAM_INVALID`；上游只要求「图中存在节点」（§4.5） | 现有 `ValidateInputRules` 只在入边数 `>=2` 校验 `inputMap`，单入边是漏洞；且已用 `DataFromConflict`/`DataFromUnknown`，`Field` 传 `params.inputMap`；运行期 `inputMap` 别名优先于画布输出但低于 `sys/now/item/index` | 抽 `ValidateInputMaps` 对**所有节点**执行，从 `ValidateInputRules` 删掉重复逐条循环。复用现有码：别名非法（`Identifier64` 且不撞保留根 `sys/now/item/index`）报 `DataFromConflict`；上游不在**该节点直接入边 `From` 集合**报 `DataFromUnknown`（与多入边既有规则完全一致，`Field` 均为 `params.inputMap`） |
| E-09 | `AiNodeToolsetBuilder` 只解析 `SubAgents` 后 `SubAgentToolSource` 按 `toolNames` 过滤（隐含假设） | `SubAgentToolSource.cs:40` 也调 `IsSelected(context.Skills, "agent_{id}")`，函数名是 `agent_{id}`（非 `subagent_`）；`ToolKey` 为 `agent:{id}`，`RequiresGrant: true` | Pass A 中 `Skills: null` 使 `IsSelected` 恒 true，`SubAgents` 传已按 `subAgentIds` 白名单裁剪后的列表，子智能体天然全保留（不再按 `toolNames` 过滤）。子智能体工具需角色授权（`agent:{id}`），非超管未授权时被目录过滤（在面板说明中提示） |
| E-10 | 前端 `param-variable-options.ts` 直接返回中文分组名（§5.2）；`ModelSelect` 普通 v-model（§3.3）；`form.id` 取当前智能体 ID（§5.2）；`inputMap` 上游用拓扑祖先（§5.2） | 1) `admin/src/views` 下任何 `.ts`/`.vue` 中文字面量触发 `check:i18n`；2) `ModelSelect` 是 `value` + `update:value`（`v-model:value`），默认 `source='knowledge'`，需显式 `source="system"`；3) 当前智能体 ID 在 `draft.currentAgentId`（`form` 无 `id`），`options.subAgents` 元素字段是 `agentId` 不是 `id`；4) 编译器 `inputMap` 上游只认直接入边 `From` | 纯函数只产出 i18n key 与原始数据，由组件 `t()` 翻译；`ModelSelect` 用 `v-model:value`、`purpose` 取 `meta.purpose ?? 'Chat'`、`source="system"`、`:options` 传 `chatModelList`/`rerankModelOptions`；子智能体选项 `value: String(item.agentId)`、MCP `value: String(item.id)`、排除 `String(draft.currentAgentId)`；`inputMap` 上游下拉候选 = **当前节点直接入边来源节点**（`edges.filter(e => e.to === nodeId).map(e => e.from)`），与编译器严格一致 |
| E-11 | 根 `AGENTS.md` 模块清单需补第 5 模块（§10） | 根 `AGENTS.md` 已列 5 个模块（含 `AiOrchestration`），`docs/需求说明-05-AI.md` 未描述 `toolNames` 等具体参数名 | 删除该条过时任务；`需求说明-05` 仅补一段图节点参数契约口径（字符串 ID 数组、`toolMode`、三类工具来源并集） |

### 0A.3 高级程序员视角：重复、冗余与最小改动原则

1. **不新增第二套工具管线、不改全局 `IsSelected` 语义**：所有裁剪只在 `AiNodeToolsetBuilder` 内基于 `AiToolCatalog.ResolveEntriesAsync(request, applyBudget: false, ct)` 结果做 LINQ 过滤，最后调一次预算裁剪（将 `AiToolCatalog.ApplyToolBudget` 由 `private` 改 `internal` 供同程序集复用），避免两次预算各裁一遍导致并集被误截断。过滤谓词中的 `ToolKey` 前缀判断用 `AiToolKeys` 集中常量（补 `AgentKeyPrefix = "agent:"` 与 `IsMcpToolKey`/`IsSubAgentToolKey`/`IsSkillToolKey` 静态方法，普通工具判定 = 三前缀均不命中），不散落字符串字面量。
2. **不新增重复编译码与前端映射表**：`inputMap` 复用 `DataFromConflict`/`DataFromUnknown`；控件分发只认 `x-ui.widget`，类型兜底集中在一个 `param-primitive-field.vue`，不另建 `param-field-registry.ts` 引入循环 import（直接在 `param-field-renderer.vue` 内以显式 `component :is` 映射表 + 静态 import 分发即可，TS 文件放轻量共享 props 类型与 i18n key 常量）。
3. **`AiNodeParamSchema` 修改保持通用纯函数语义**：`LlmNodeHandler.TryNormalizeStructured` 也复用该验证器校验模型输出 JSON，因此只补标准 JSON Schema 关键字（`minItems`/`maxItems`/`additionalProperties` 对象形态）和约定 `format:longId`，不引入任何节点业务分支；`AiNodeParamIssue` 的 `Field` 与 `Path` 统一为完整子路径（`Path` 保留 `$` 前缀如 `$.retryPolicy.maxAttempts`，`Field` 改为与 `Path` 相同字符串——原 `Field` 裸名无任何外部消费者依赖，编译器改用 `Path` 或 `Field` 转换均为同一结果）。`additionalProperties` 为对象 schema 时，对未在 `properties` 声明的属性值逐一递归校验该 schema。
4. **`AiWorkflowRunner` 日志可选参数化，不扰动既有 8 处测试 `new`**：`AiWorkflowRunner` 是显式构造函数且 8 处测试手动 `new AiWorkflowRunner(a,b,c)`，给它和 `AiNodeExecutionContext` 追加**末尾可选参数** `ILogger<AiNodeExecutionContext>? logger = null`（Context 为非泛型 `ILogger?` 即可），DI 激活时自动注入，既有手动 `new` 全部零改动编译通过；日志在 `AiNodeExecutionContext`（声明 `partial`）内自带 `private static partial class Log` 记录，不经 Runner 私有嵌套类转发（v1.0 §4.5 让 Context 调 Runner 的 `private` Log 无法编译）。
5. **不新增无用冗余**：`AgentNodeHandler` 直接通过 `AiNodeParams` 读取参数构造 `AiNodeAgentRequest` 末尾 3 个新字段；`AiNodeToolsetBuilder` 私有 `BuildCoreAsync` 只抽取「构建 `AiTurnToolScope` + 包装 `attemptScope`/`AiMiddlewareAIFunction`」一段，候选获取差异留在两个公开入口各自一行表达，避免为复用而造多层策略对象。

### 0A.4 质量保障视角：可落地测试分层与门禁策略

- **离线可跑原则**：本机无 pwsh（PS 5.1 读不了 `gate.ps1`），后端 Fast 门禁等价手工执行：`dotnet build MudAdmin.slnx -f net10.0` + 全部非 TestKit/非 IntegrationTests 测试工程 `-f net10.0` + `IntegrationTests` 加 `--filter "Category=Component"`；契约门禁用 `MUDADMIN_CONTRACT_UPDATE=1 dotnet test tests/MudAdmin.ContractTests` 更新基线后人工审 diff，再不带环境变量复跑 ContractTests + ArchTests。前端 Git Bash 下 pnpm shim 不可用，直接用 `node` 调 `vitest`/`vue-tsc` 与 `frontend/scripts/check-*.mjs` 逐项跑。
- **测试落点修正**：`AiNodeToolsetBuilder` 是 `MudAdmin.AI` 的 `internal` 类，`InternalsVisibleTo` 仅含 `MudAdmin.UnitTests` 与 `MudAdmin.IntegrationTests`（**不含** `MudAdmin.Modules.AiOrchestration.Tests`）。其装配矩阵测试放 `backend/tests/MudAdmin.UnitTests/AI/AiNodeToolsetBuilderTests.cs`（离线纯 mock `IAiToolSource` 注入目录或 mock 端口，不依赖 DB/Redis，随 `UnitTests` 默认执行，无需外部中间件）。模块 Handler/编译器/Schema 测试放 `MudAdmin.Modules.AiOrchestration.Tests`；发布体检与投影测试放 `MudAdmin.UnitTests`（`AiAgentPublishSplitTests.cs` 构造 `OrchestrationPublishRule` 的调用点约 8 处与 DI 双态测试需同步补新增可选端口参数）。
- **回归金丝雀覆盖**：19 位字符串 ID 不丢精度（Schema + Handler + Projector + Applier 四层）、`allowWriteTools=false` 时显式所选 MCP/子智能体仍挂载而普通写工具被剔除（防写过滤误伤显式白名单回归）、`whitelist` 空 `toolNames` 普通工具为 0 但 MCP/子智能体非空（防 B-06 与 E-01 组合回归）、模板未绑定知识库占位 `"0"` 编译报 `params.knowledgeIds` 且 Applier 传入真实 ID 后编译通过、编译 issue `Field` 全为 `params.xxx`（含嵌套 `retryPolicy` 与数组下标）、关闭 `structuredOutput` 后 `params` 不含该键且发布体检 `HasParam` 不误判。

---

## 1. 已核实现状与可复用架构能力

### 1.1 现状渲染链路与证据

- 面板入口：`frontend/admin/src/views/ai/agent/edit/orchestration/orchestration-node-inspector.vue:158` 渲染 `<AgentWorkflowParams>`，传入 `descriptor.paramSchema` 与 `node.params`。
- 渲染器：`frontend/admin/src/views/ai/agent/components/agent-draft/AgentWorkflowParams.vue`（235 行），是 `AgentWorkflowParams` 的唯一调用方；元数据解析在 `frontend/admin/src/views/ai/agent/composables/workflow-param-schema.ts`。
  - `string` 且 `enum` → `FormSelect`（`AgentWorkflowParams.vue:155`）；
  - `string` 且 `maxLength > 200` → `FormTextArea`（`:163`）；
  - 其余 `string` → `FormInput`（`:168`）；
  - `array` → 固定 `mode="tags"` 的 `FormSelect`，**无 `options`**，`:token-separators="[',']"`（`:189-200`）；回写经 `toWorkflowArrayValue`（`workflow-param-schema.ts:123`），`itemType === 'integer'` 时 `Number.parseInt`；
  - `object` → 原生 `<textarea>` 手写 JSON，失焦 `JSON.parse`（`:206-221`）；
  - label 固定为 `meta.key + ' *'`（`:72-74`），所有非必填且已有值的字段下方各挂一个「清除」按钮（`:224-231`）。
- 后端描述符：`backend/modules/AiOrchestration/Core/Components/AiNodeComponentRegistry.cs`（16 类节点 JSON Schema 字符串，模块测试断言 `Assert.Equal(16, types.Count)`），`Descriptor` 输出 `AiNodeComponentDescriptor`（`backend/framework/MudAdmin.Api.Contracts/Ai/AiOrchestrationContracts.cs`，`ParamSchema` 为 `JsonElement`），经 `GET /ai/orchestration/components` 下发。前端描述符 TS 类型在 `frontend/packages/contracts/src/ai/orchestration.ts`。

### 1.2 可直接复用的架构能力（禁止重造）

| 能力 | 位置 | 本方案复用方式 |
| --- | --- | --- |
| Schema 校验器忽略未知注解关键字 | `AiNodeParamSchema.cs`（读取 `type/required/properties/additionalProperties/enum/minimum/maximum/minLength/maxLength/items`；未知注解如 `title`/`description`/`x-ui` 不报错） | Schema 增加 `title`/`description`/`x-ui` 直接兼容；补 `minItems`/`maxItems`、对象形态 `additionalProperties`、`format:"longId"`，并修 `Field`/`Path` 一致性 |
| 编译器与即时编译端点 | `AiWorkflowCompiler`（`IAiWorkflowCompilePort`，Scoped，`AiOrchestrationModule.cs:59-62`）、`POST /ai/orchestration/compile` | 保持纯静态校验；模板根校验已有 `allowedRoots`（节点 ID + 变量名 + 保留根）与 `WithInputMapRoots`（追加本节点 `inputMap` 别名）；草稿保存不跑编译 |
| 发布体检框架 | `backend/framework/MudAdmin.Application/System/AiAgentPublish/OrchestrationPublishRule.cs`（实现 `IAiAgentPublishRule`，输出 `params.xxx` 定位的 `Blocking` issue） | 在本规则内修复工具/推理误判并扩展节点资产有效性检查；Application 层可直接使用 `IAiModelCatalog`（`Application` 端口）、`IAiToolCatalog`（`Application` 端口）、`IAiToolGrantProvider`（`Application` 端口）以及 `Api.Contracts` 的 `IAiAgentRuntimeReader`/`IAiMcpServerDirectory`/`IAiKnowledgeCatalog`（用 `IEnumerable<T>` + `AiCapabilityResolver.SingleOrNone` 注入） |
| 运行时工具目录与来源过滤 | `AiToolCatalog`（`MudAdmin.AI/Tools`）、`McpToolSource.cs:24-28`、`SubAgentToolSource.cs:40` | 角色授权与目录去重由 `ResolveCoreAsync` 统一裁决；`McpToolSource` 在 `Skills != null` 时要求 `McpServerIds` 非空且包含服务 ID（字符串）才放行；`SubAgentToolSource` 按 `context.SubAgents` 且 `IsSelected(context.Skills, toolName)` 过滤（`Skills` 非 null 且 `ToolNames` 为 null/空集时不挂载！） |
| 子智能体调用链路 | `AiTurnEngine`（实现 `IAiSubAgentInvoker`，Scoped 注册具体类）、`AiSubAgentCallContext`、`IAiAgentRuntimeReader`、`ICurrentClientDomain` | `IAiSubAgentInvoker` 接口本身未注册 DI；在 `MudAdmin.AI` 内注入具体类 `AiTurnEngine`。`InvokeAsync` 校验 `Depth > MaxReferenceDepth` 抛 `AgentDepthExceeded`，内部走单 Agent `ExecuteNonStreamAsync` |
| 工具函数名与授权键映射 | `AiToolDescriptor(Name, DisplayName, ..., Source, ToolKey, RequiresGrant, WritesData, ...)`；`AiToolDescriptors.cs` | `Descriptor.Name` 对普通工具 = 函数名；MCP 运行函数名是 `McpScopedFunction.Name`（`mcp_{serverId}_{base64url}`），而 `Descriptor.Name` 是原始名——普通工具选择器不含 MCP。`WritesData` 由 `Capability == WritesFiles` 推导，MCP/子智能体/技能的 `WritesData` 全为 true |
| 模型选择器 | `frontend/admin/src/components/model-select/model-select.vue`（`purpose`/`source`/`options`/`keepUnavailable`/`showSearch`） | 主表单 `AgentRuntimeTab.vue:39` 已用 `purpose="Chat" source="system" :options="modelOptions"`；支持 Chat 与 Rerank，自带已选不可用占位 |
| 通用实体选择器 | `SelectorField`（`@mud/ui/business/selector`）+ `SelectorSource`（`@mud/selectors`，`search`/`resolve`/`available`/`capabilities`）；`AgentKnowledgeTab.vue:52` 已用 `createKnowledgeSelectorSource()` | 字符串 key 工作、支持 `mode="multiple"`、`maxSelect`、`defaultStatus="0"`、`excludeKeys`、`resolve` 反解失效名称；知识库直接复用，不新写知识库数据源 |
| 草稿上下文与选项 | `useAgentDraftContext()`（`AgentWorkflowParams` 当前已在用）；`useAgentOptions` 的 `chatModelList`/`rerankModelOptions`/`mcpServers`/`subAgents` 与 `optionsReady` | 模型、MCP、子智能体选项直接取 context，不重复发请求；MCP/子智能体失效 ID 可参照 `agent-reference-status.ts` 的 `invalidSubAgentIds`/`invalidMcpIds` 判定 |
| 组件预算与门禁 | `frontend/scripts/component-budgets.json`（`watchedRoots` 已含 `admin/src/views/ai/agent`；默认 SFC 600 / `<script setup>` 250 / 子 SFC 500 / TS 350 行） | 新组件与纯函数拆分全部落在默认预算内，**不往 `entries` 加白名单条目** |

> 程序集边界红线（已核实）：`IAiToolCatalog` 位于 `MudAdmin.Application/Ai/Ports/IAiToolCatalog.cs`（框架 Application 程序集），**模块 Core 不可引用**。因此「当前用户可用工具候选接口」必须放在宿主 `AiToolController` + 宿主 Handler（与现有 `GetAiToolListQueryHandler` 同构），不能放进 `modules/AiOrchestration/Core/ReadModels`。

---

## 2. Bug 与缺陷台账（均已对照源码核实）

严重级别定义：P0 = 数据损坏、功能完全不生效或发布被错误阻断；P1 = 校验漏洞、错误语义引导或核心体验缺失导致高频出错；P2 = 可读性、一致性与排障效率。

| 编号 | 级别 | 问题 | 代码证据与根因 | 影响与后果 |
| --- | --- | --- | --- | --- |
| B-01 | P0 | Tool 节点发布体检把函数名当授权键比对，误阻断发布 | `OrchestrationPublishRule.cs:51-55` 构造 `grantedToolKeys` 取的是 `entry.ToolKey`（如 `business:propose_document`、内置 `builtin:...`）；`:83-89` 把 `params.toolName`（运行时按 `Function.Name` 匹配，见 `AiNodePortAdapters.cs` `AiToolInvokerAdapter` 与 `AiNodeToolset.cs:62`）直接 `grantedToolKeys.Contains(toolName)`；且未区分 `RequiresGrant=false` 的内置工具 | 任何 Tool 节点只要配了 `toolName`，发布几乎必报 `node_tool_not_granted`（“未授权给任何角色”），且提示文案误导用户去授权一个已授权的键 |
| B-02 | P0 | Agent 节点 `subAgentIds`/`mcpServerIds` 运行期未消费，声明了不生效 | `AgentNodeHandler.cs:56-58` 只把 `toolNames` 转成 `AiNodeToolSpec`；`AiNodeAgentRequest` 无子智能体/MCP 字段；`AiNodeToolset.cs:47-58` 构造 `AiTurnToolsetRequest` 写死 `Skills: null, SubAgents: [], SubContext: null, SubAgentInvoker: null` | 用户配置了子智能体与 MCP 服务器，保存/编译可通过，但运行时既不挂载子智能体工具也不按白名单控制 MCP |
| B-03 | P0 | 非字符串数组（对象数组）被 tags 输入破坏 | `workflow-param-schema.ts:106-118` 把任何 `type:array` 归为 `kind:'array'`；`AgentWorkflowParams.vue:193` 用 `fromWorkflowArrayValue` 做 `String(item)`；`Variable.assignments` 的 `items` 是 `{name,valueTemplate,type}` 对象（`AiNodeComponentRegistry.cs:159-164`） | 节点挂载/切换或编辑 `assignments` 时，对象变成 `"[object Object]"` 回写进草稿，产生脏参数并触发编译报错；`retryPolicy` 又被迫手写 JSON |
| B-04 | P0 | 雪花 ID 数组 JS 精度丢失 | `AiNodeComponentRegistry` 把 `subAgentIds`/`mcpServerIds`/`knowledgeIds` 声明为 `items:{"type":"integer"}`；`workflow-param-schema.ts:131` 对 `integer` 数组 `Number.parseInt`；后端 `AiNodeParams.ReadIntArray`（`AiNodeParams.cs:70-79`）只收 `JsonValueKind.Number` | 超过 `2^53-1`（约 9.007e15）的 19 位雪花 ID 被静默改成相邻整数（如 `1761400000000020001` → `...20000`），违反 AGENTS.md「超 JS 安全整数 long 对外为字符串」硬约束，运行按错 ID 检索/调用或静默空集 |
| B-05 | P1 | `AiNodeParamSchema` 漏实现 `minItems`/`maxItems` | `AiNodeParamSchema.cs:24-25` 注释声明支持 `minItems`，但 `ValidateValue` 的 `case JsonValueKind.Array:`（`:170-180`）只递归 `items`，未读取 `minItems`/`maxItems` | `Retrieval.knowledgeIds` 声明 `minItems:1`，传 `[]` 编译照样通过；`toolNames`/`subAgentIds`/`mcpServerIds` 的 `maxItems` 形同虚设，超限到运行期才暴露 |
| B-06 | P1 | `toolNames` 空值隐式等于「全量挂载授权工具」，与直觉相反 | `AgentNodeHandler.cs:56-58` 空数组转成 `[]`；`AiNodeToolsetBuilder`（`AiNodeToolset.cs:19` 注释、`:60-63`）`specs` 非空才过滤，否则保留 `entries` 全部工具；前端仅提示“以逗号或回车分隔” | 用户清空标签以为不挂工具，实际挂载当前用户全部可见工具（含检索/业务工具），存在提示词注入诱发误调与预算消耗风险；配合 `Skills:null` 还会让全量 MCP 工具混入候选集 |
| B-07 | P1 | 发布体检推理需求判定与 Schema 枚举不一致 | `OrchestrationPublishRule.RequiresReasoning`（`:157-166`）：`reasoningEffort` 非空即 true（包含 `"none"`）；`reasoningOutput` 检查 `"delta"`（Schema 无此值）却漏了 `"summary"`；运行期 `AiReasoningOptionsMapper.cs:18` 明确 `"none"` 返回 `null`（关闭推理），合法输出为 `none/summary/full` | 显式选 `reasoningEffort="none"`（关闭推理）反而被判为「声明了推理档位」，非推理模型无法发布；`reasoningOutput="summary"` 反而不检查模型推理能力 |
| B-08 | P1 | 模板未解析告警被运行期静默丢弃；保留根 `env` 假开放 | `AiNodeExecutionContext.RenderAsync`（`:112-116`）只取 `rendered.Text` 脱敏返回，直接丢弃 `rendered.Warnings`；`AiWorkflowCompiler` `ReservedRoots` 含 `"env"`，但 `AiCanvasValueResolver.cs:47-51` 对 `env` 恒返回 `null` | 用户写错变量名（或引用尚未产出的后序节点）时，运行输出直接残留 `{{xxx.yyy}}` 字面量且无任何日志/事件线索；`{{env.xxx}}` 编译放行、运行必不解析 |
| B-09 | P1 | 应选未选控件矩阵缺失 + 枚举数组不识别 | `AgentWorkflowParams.vue` 只认顶层 `enum`；`retryPolicy.retryOn` 的 `enum` 写在 `items` 内（`AiNodeComponentRegistry.cs:43`） | `modelKey`/`rerankModelKey`/`toolName` 手敲；`retryOn` 手敲错误码 `NODE_TIMEOUT`/`NODE_FAILED`，极易拼错 |
| B-10 | P1 | 模板与 `inputMap`/结构化输出无领域编辑器，靠裸文本 | `inputMap` 真实结构是 `{"别名":"上游nodeId"}`（`AiNodeExecutionContext.BuildAliasOutputs` 以 value 查 `canvas.Outputs`），却被当成任意 KV JSON；`structuredOutput` 真实契约是**直接的 JSON Schema 对象原文**（`AiNodeStructuredOutputs.ToResponseFormat` 直接 `JsonDocument.Parse(output.SchemaJson)` 作 `ForJsonSchema` 入参，种子用 `new { type = "object" }`；`{"schemaJson":...}` 只是部分测试夹具误写），裸 textarea 不校验对象结构且旧 `setParam(key, undefined)` 不会删键；`OrchestrationPublishRule:123` 用 `HasParam` 判定结构化输出 | 用户不知道 `inputMap` value 是 nodeId 而非 `{{...}}`；`structuredOutput` 写成 `{"schemaJson":...}` 会把包装层当 JSON Schema 传给模型；关闭开关若只写 `undefined` 键仍在（`HasParam` 为 true）仍误触发模型结构化输出能力体检 |
| B-11 | P2 | 可读性、分组与错误定位缺失 | label 只显示英文 key（`AgentWorkflowParams.vue:73`）；`description` 后端未下发；LLM/Agent 15+ 参数平铺；`nodeIssues`（`orchestration-node-inspector.vue:96-99`）仅 `<li>` 文本展示；后端编译 Schema issue 的 `field` 传 `problem.Field`（裸名/不一致），发布体检 issue 为 `params.xxx`，前缀不统一 | 非研发用户读不懂 `subAgentIds`/`topP`；编译报错只能肉眼找字段；非必填项下方一排「清除」链接干扰视觉 |
| B-12 | P2 | 工具候选接口权限与编排编辑者权限错配 | `GET /ai/tool/list` 声明 `[RequirePermission("ai:tool:list")]`（`AiToolController.cs:25`）并返回全量工具与 `roleIds` 授权明细；`useAgentOptions.loadOptions` 调用它失败时触发整体 `optionsLoadFailed` 警告且 `skillTools` 为空 | 只有 `ai:agent:edit`/`query` 而没有工具授权管理权限的编排用户，工具下拉加载失败；且全量工具 ≠ 当前用户运行期实际可用工具 |
| B-13 | P1 | `replyTemplate` Handler 已读取但 Schema 未声明且禁额外属性 | `UserFillUpNodeHandler.cs:37` 与 `ApprovalNodeHandler.cs:44` 读取 `replyTemplate`，而注册表两节点 Schema 均无此属性且 `additionalProperties:false` | 一旦配置 `replyTemplate` 编译必报 `NODE_PARAM_UNKNOWN`；补声明并配 `variable-textarea` 控件 |
| B-14 | P1 | `AiNodeParamSchema` 路径与对象约束实现残缺 | 必填/未知键 issue 的 `Field` 传裸属性名而 `Path` 传 `$` 父路径；`additionalProperties` 对象形态被忽略；`properties` 缺失时提前 return 连 `additionalProperties:false` 都漏查；数组 `minItems`/`maxItems` 未实现 | 嵌套字段报错定位错误；`inputMap` value 非字符串不被 Schema 拦截；未知额外键在特定 Schema 形态下漏检 |
| B-15 | P1 | ID 字符串化改造漏了投影与模板套用链路 | `AiWorkflowProjector` 的 `knowledgeIds` 也写 `long[]`；`AiAgentTemplateApplier.ReplaceNode` 按数字 `0` 识别占位并写 `long[]`；种子 `PlaceholderKnowledgeId = 0`（int）；三处模板含 `[0]` 占位 | 若只改 Handler 读取字符串数组，单 Agent 投影成图与从模板建草稿两条主路径产出的 DSL 会立即全部编译失败 |

---

## 3. 产品方案设计（产品经理视角）

### 3.1 产品设计原则

1. **显式优于隐式**：挂载全部工具必须用户主动选择，不能由「空数组」暗含；开启结构化输出必须是明确开关，不能由「留下一个 `{}`」隐式触发。
2. **最小权限与知情授权**：工具候选只展示当前用户实际有权使用的工具；写工具标注「写操作」，Agent 写工具能力默认关闭。
3. **选了必生效，未生效不让选**：凡在面板上可配置的参数，必须有真实运行链路消费与发布体检兜底；不做「先放个好看的假选择器」。
4. **消灭记忆语法**：变量通过下拉点选插入（插入标准 `{{...}}` 文本），`inputMap` 通过别名 + 上游节点选择配置，JSON 字段带校验与示例。
5. **不破坏「后端描述符唯一事实来源」**：前端不按 `nodeType + 字段名` 硬编码控件映射；字段控件、分组、中文标题、说明、枚举中文标签全部由描述符下发。

### 3.2 核心交互模型：Agent 节点三类能力独立声明、并集挂载

将原 Agent 节点模糊的「`toolNames` 含不含 MCP/子智能体」重构为三个互不重叠、清晰可预期的配置组（并集挂载，统一经过角色授权与护栏中间件）：

| 能力类别 | 参数字段 | 用户交互 | 运行期语义（最终口径） |
| --- | --- | --- | --- |
| 普通工具（内置/业务/检索/通用信息等，**不含 MCP、子智能体与技能工具**） | `toolMode`（默认 `"whitelist"`）+ `toolNames`（函数名字符串数组） | 单选 Radio/Segmented：`指定工具`（`whitelist`，默认）/ `自动挂载全部可用工具`（`all`）；选 `whitelist` 时展示工具多选下拉；下方提示「按当前运行用户角色权限与工具授权过滤」 | `whitelist`：仅挂载 `toolNames` 中列出的普通工具（空数组 = **不挂载普通工具**）；`all`：挂载当前用户全部可用普通工具（受普通写工具开关约束） |
| MCP 服务 | `mcpServerIds`（服务器 ID 字符串数组） | 启用态 MCP 服务器多选下拉（显示名称，状态异常回显「已停用/不存在」标签） | 挂载所选 MCP 服务提供的工具（仍受当前用户角色对 MCP 工具的授权约束）；空数组 = **不挂载任何 MCP 工具** |
| 子智能体 | `subAgentIds`（智能体 ID 字符串数组） | 已发布的非 graph 模式智能体多选下拉（排除当前智能体自身；显示名称；上限取 `maxItems` 16；数据源仍取 context `options.subAgents`，graph 目标由发布体检与运行期双重过滤） | 将所选已发布子智能体作为「子智能体调用工具」（函数名 `agent_{id}`）挂载，复用 `AiTurnEngine` 深度上限（`AgentDepthExceeded`）与失败降级；**需角色对 `agent:{id}` 授权**（超管除外）；空数组 = 不挂载子智能体 |

- 三类能力互不依赖：勾选了 `subAgentIds` 不需要再去 `toolNames` 里找子智能体函数名；选了 `mcpServerIds` 也不需要再去 `toolNames` 里勾 `mcp_...` 函数名。技能工具由智能体「技能绑定」统一治理，不进入节点 `toolNames`。
- `allowWriteTools`（布尔，默认 false）：**仅控制普通工具中 `WritesData=true` 的写工具是否挂载**（MCP 工具、子智能体工具描述符 `WritesData` 均为 true，若一刀切 `ExcludeWriteTools` 会把显式选中的 MCP/子智能体全部误杀，故它们由各自白名单显式控制）；面板 tooltip 写明「关闭时过滤普通写操作工具；MCP 与子智能体由各自选择器显式控制；内部写提案仍走统一护栏与人工确认机制」。
- 工具多选下拉里每个选项展示：`displayName`（主行）+ `name`（等宽小字）+ 标签（`写操作` / `只读`，来源标签如 `业务`/`内置`）。`value` 一律取 `name`（运行时函数名），**禁止**取 `toolKey`。

### 3.3 参数控件映射矩阵（全量节点）

统一规则：后端字段有 `enum` 或 `x-ui.enumLabels` 时下拉显示中文标签（`label`），写入值仍是原始枚举值（`value`）；布尔开关 `Switch`；数字 `InputNumber`（严格 `min`/`max`/`step`）；`x-ui` 未声明或未知 widget 一律回落原类型渲染并保证不崩溃。所有多选/单选选项组件支持 `show-search`（按 label 过滤）与失效值占位（不静默丢已选值）。

| 节点类型 | 参数 key | `x-ui.widget` | 复用/新建组件与值格式 |
| --- | --- | --- | --- |
| LLM / Agent | `modelKey` | `model-select`（`purpose:"Chat"`） | 薄封装 `ModelSelect`（内部 `v-model:value`、`source="system"`、`purpose` 取 `meta.purpose`、`:options` 用 context `chatModelList`，`keepUnavailable`）→ `string` |
| Retrieval | `rerankModelKey` | `model-select`（`purpose:"Rerank"`） | 同上（`purpose="Rerank"`，`:options` 用 context `rerankModelOptions`）→ `string`，可清空 |
| Agent | `toolNames` | `tool-select`（多选） | 基于新只读候选接口 `GET /ai/tool/options`（后端已只返回普通工具）的 `FormSelect mode="multiple"` → `string[]`（函数名 `name`） |
| Agent | `toolMode` | `radio-group` | `RadioGroup`（`whitelist` 指定工具 / `all` 自动挂载全部可用普通工具）→ `string`；仅 `whitelist`（含缺省）时显示 `toolNames`（用 `x-ui.visibleWhen` + Schema `default` 声明） |
| Tool | `toolName` | `tool-select`（单选） | 同上候选接口的 `FormSelect show-search` → `string`（函数名）；选项带「写操作（需人工确认）」标记 |
| Agent | `subAgentIds` | `sub-agent-select` | `FormSelect mode="multiple" show-search`，数据取 context `options.subAgents`（`value: String(item.agentId)`，`label: item.name`），排除 `String(draft.currentAgentId)` → **字符串数组**；`optionsReady === true` 后仍不在候选中的已选 ID 补「不可用/未发布（id）」占位 |
| Agent | `mcpServerIds` | `mcp-select` | `FormSelect mode="multiple" show-search`，数据取 context `options.mcpServers`（`value: String(item.id)`，`label: item.name`）→ **字符串数组**；`optionsReady === true` 后不在启用候选中的已选 ID 补「已停用或不存在」占位 |
| Retrieval | `knowledgeIds` | `knowledge-select` | 直接复用 `SelectorField` + `createKnowledgeSelectorSource()`（照抄 `AgentKnowledgeTab.vue:52-63` 的 columns/statusOptions/source，`default-status="0"`、`max-select` 取 schema `maxItems`，`update:modelValue` 收窄为 `string[]`；无知识库列表权限时 `available()` 为 false 退化为手输框属 `SelectorField` 既有行为，作为已知边界接受）→ 字符串数组 |
| 所有含 `inputMap` 的节点（LLM/Agent/Retrieval/Tool/Message/UserFillUp/Approval） | `inputMap` | `input-map-editor` | 新建行式编辑器：每行「别名输入框（合法标识符校验）→ 上游节点选择下拉（候选 = **当前节点直接入边来源节点**，显示 `displayName \|\| name (nodeId)`）+ 删除按钮」，底部「添加映射」→ `{ [alias: string]: upstreamNodeId: string }`，全空时删除该键 |
| 模板/脚本类文本：`systemInstruction`、`userTemplate`、`queryTemplate`、`template`、`argumentsTemplate`、`summaryTemplate`、`replyTemplate`（UserFillUp/Approval 新增）、`itemsTemplate`、`while`（以及分支门 `Switch.source`/`Categorize.text`/`Scored.score`） | `variable-textarea` | 新建 `param-template-input.vue`（textarea + 右上角「插入变量」下拉按钮） | 在光标处插入 `{{表达式}}` 字符串（若用户未选中区域则插入光标位置）；`rows` 由 `x-ui.rows` 指定（默认 3，长提示词 5） |
| Code | `script` | `code-textarea` | 等宽字体多行 textarea（`font-mono`、保留 Tab 缩进）→ `string`；**不引入重型代码编辑器依赖**，保护 `check:size` 体积门禁 |
| LLM | `structuredOutput` | `json-schema-editor` | 新建开关 + JSON Schema 对象编辑器：开关打开且未配置时填充默认示例 `{"type":"object","properties":{"answer":{"type":"string"}},"required":["answer"]}`；编辑区文本 `JSON.parse` 必须为 plain object（非数组/非 null）才回写**该 JSON Schema 对象本身**（**不包 `schemaJson` 外层**）；**开关关闭回传 `undefined` 由父层显式 `delete next[key]` 删除 `structuredOutput` 键**（配合 `HasParam` 体检口径） |
| UserFillUp | `formSchemaJson` | `json-text` | 多行等宽 textarea + 失焦 JSON 合法性校验与「格式化」按钮 → 字符串（非法 JSON 红框提示且不写入半成品） |
| UserFillUp | `requiredFields` | `form-field-select` | 多选下拉：候选由同节点 `formSchemaJson` 实时 `JSON.parse` 提取字段名（支持常见表单 schema 的 `properties` 键集合）→ `string[]`；`formSchemaJson` 未解析成功时允许显示当前已选值并提示「请先完善表单定义 JSON」 |
| Variable | `assignments` | `assignments-editor` | 新建行编辑器：每行「变量名（Input）+ 类型（Select：string/number/boolean/json）+ 值模板（带插入变量的输入框）+ 删除」，底部「添加赋值」→ 对象数组 `{ name, type, valueTemplate }[]`（修复 B-03） |
| 节点通用（`retryPolicy`） | `retryPolicy` | `retry-policy`（结构化子表单） | 小型行内卡片：最大尝试次数 `InputNumber`（1~5，必填联动）、初始延迟 `InputNumber`（ms）、退避倍数 `InputNumber`（step 0.1）、重试错误码多选（`items.enum` 自动生成选项）→ 对象；未启用重试时不写 `retryPolicy` 键（提供「启用重试」开关） |
| 其余枚举/数值/布尔/普通短文本 | 未指定特殊 widget | 按 Schema 标准驱动 | `string`+`enum` → `FormSelect`（label 取 `enumLabels`）；`array`+`items.enum` → `FormSelect mode="multiple"`（修复 `retryOn` 场景兜底）；`integer`/`number` → `FormInputNumber`；`boolean` → `Switch`；普通 `string` → `FormInput`（带 `maxLength` 字数限制）；未知 `object` → 保留带校验的 JSON 编辑器作兜底 |

### 3.4 参数分组与信息层级

后端通过 `x-ui.group` 下发分组键，前端只维护「分组 key → i18n 标题 key + 默认展开状态」的顺序表，不维护「字段名 → 分组」映射：

| 分组 key | 展示标题（i18n） | 默认状态 | 收纳字段示例（LLM / Agent） |
| --- | --- | --- | --- |
| `basic` | 模型与指令 | 展开 | `modelKey`、`systemInstruction`、`userTemplate`、`toolMode`、`toolNames`、`subAgentIds`、`mcpServerIds`、`maxTurns`、`allowWriteTools`、`historyWindow` |
| `sampling` | 采样与推理 | 折叠 | `temperature`、`topP`、`maxOutputTokens`、`reasoningEffort`、`reasoningOutput` |
| `io` | 输入映射与结构化输出 | 折叠 | `inputMap`、`structuredOutput`（Retrieval 的 `knowledgeIds`/`queryTemplate` 放 `basic`） |
| `retry` | 重试与容错 | 折叠 | `retryPolicy` |
| 无 `group` 的字段 | 其他参数（直接平铺，不加多余分组头） | 展开 | 未归组字段按 Schema 声明顺序排在最前或按原顺序兼容 |

> 具体分组键闭集建议定为 `basic` / `sampling` / `io` / `retry` 四个；后端未标 `group` 的字段直接平铺在分组区上方，保持原声明顺序。右侧属性面板基础信息（`nodeId`/`name`/`displayName`/`parentId`）保持现状，不在本次重做。

### 3.5 变量插入器设计（与后端解析口径严格一致）

候选**纯函数计算**（输入当前节点 `nodeId`、全图 `nodes`/`edges`/`variables`、当前节点 `inputMap` 别名），分 5 组：

1. **输入别名（`inputMap`）**：本节点声明的每个别名 → 插入 `{{别名.content}}`（也可展开选 `别名` 下具体输出字段）。别名在 `AiCanvasValueResolver` 中带选择器解析时优先于画布输出与变量，但低于 `sys`/`now`/`item`/`index`（因此编译器禁止别名撞这四个保留根）。
2. **上游节点输出**：候选只列**当前节点作用域内拓扑前序（祖先可达）节点**（排除自身与后序/下游节点，避免运行期上游未产出导致占位原样残留）。节点分组标题显示 `displayName || name（nodeId）`，字段列出 `AiCanvasValueResolver.OutputRoot`（`:114-138`）真实支持的键：
   - 通用：`content`（主文本，默认推荐）、`modelKey`、`inputTokens`、`outputTokens`、`terminal`；
   - 知识检索节点追加 `citations`；工具/审批相关按需展示 `toolCalls`（`pendingAction` 结构复杂，仅在高级说明中提及，不默认铺给普通用户）。
   - 插入格式固定 `{{<nodeId>.content}}`（或所选字段），`nodeId` 须满足标识符规范（编译器已强制 `NodeIdPattern`）。
3. **全局变量**：来自 `dsl.variables` 的变量名，插入格式为**裸引用** `{{<变量名>}}`（`AiCanvasValueResolver.cs:26-31`：无选择器时先查全局变量表，不能写成 `{{var.value}}`）。
4. **系统上下文（`sys`）**：严格按 `AiCanvasValueResolver.SystemRoot`（`:85-98`）给出 8 项并配中文说明：
   `query`（用户提问）、`userName`（用户姓名）、`userId`（用户 ID）、`sessionId`（会话 ID）、`runKey`（运行键）、`agentId`（智能体 ID）、`agentVersionId`（版本 ID）、`source`（来源渠道）。
5. **时间（`now`）与宏作用域变量（`item`/`index`）**：
   - `now.year/month/day/hour/minute/second`（插入 `{{now.year}}` 等）；
   - **`item` / `index` 仅当当前节点位于 `Loop` / `Parallel` 宏作用域内（即沿 `parentId` 链向上能找到 `Loop`/`Parallel` 祖先节点）时显示**，插入 `{{item}}` 或 `{{index}}`（作用域内裸引用由 `AiCanvasValueResolver.cs:53-58` 支持）。
   - **不提供 `env` 分组**（配合后端从保留根移除 `env`，编译期直接拒绝，见 §4.5）。

> 对于「同一父作用域下、上游已连接但跨宏边界」的特殊引用，本版本候选器采取保守策略只推荐确定可解析的作用域内前序节点；编译器仍按原 `allowedRoots` 全集裁决，用户手敲其他合法路径不被前端阻止，运行期未命中则由 §4.5 的告警日志记录。

### 3.6 发布体检与错误回显的产品体验

- **两层校验分工不变**：
  - 画布即时编译（`POST /ai/orchestration/compile`）：结构、`paramSchema`（类型/必填/长度/条数/枚举/`longId` 格式）、边/作用域/拓扑、模板引用根合法性、`inputMap` 别名合法性。
  - 发布体检（`OrchestrationPublishRule` 等 `IAiAgentPublishRule`，含编译步骤，发布前触发）：在编译通过后校验外部资产——模型存在/启用/Chat、重排模型为 Rerank、工具存在且授权口径正确、普通工具与 MCP/子智能体挂载时模型支持工具调用（`SupportsTools`）、子智能体已发布且非自身且非 graph 模式、MCP 服务存在且启用、知识库存在且启用。
- **草稿保存不跑编译、不阻断资产缺失**（源码核实 `AiAgentTemplateApplier` 注释与发布规则调用链，`POST ai/agent/draft` 直接落草稿 JSON，编译在 `OrchestrationPublishRule` 与显式编译端点触发）。
- **可点击问题列表（仅覆盖编译 issues）**：`orchestration-node-inspector.vue` 的 `nodeIssues`（来自 `props.editor.issues.value`，发布体检 issues 不在其中，本期不做跨接口合并）改为按钮列表（沿用面板已有 `relatedEdges` 的按钮样式）。点击时从 `issue.field`（统一为 `params.<key>...`）解析出顶层参数名（`/^params\.([^.\[]+)/`），滚动到对应 `[data-param-key]` 容器并平滑居中、1.5s 高亮边框；非 `params.*` 的字段保持按钮/文本展示但不滚动。
- **已选值失效不静默清空**：所有选择器遇到已选 ID/Key 不在候选列表（被停用、取消发布、无权限或加载未完成）时，显示带警示色的占位标签（如 `已不可用 · 176...`）并保留原值；面板提供「一键清理失效引用」小按钮仅清理确认失效的项（加载中 `optionsReady=false` 时不显示该按钮，复用 `useAgentOptions` 防误判理念）。

---

## 4. 后端技术方案（高级程序员视角）

### 4.1 Schema 元数据规范：`title` / `description` / `format` / `x-ui`

`x-ui` 为纯表现层对象，**不允许后端把业务校验规则藏进 `x-ui`**（业务规则仍用 JSON Schema 标准关键字，保证编译器与前端校验同源）。

字段级结构：

```json
"modelKey": {
  "type": "string",
  "minLength": 1,
  "maxLength": 100,
  "title": "模型",
  "description": "仅可选启用中的对话（Chat）模型",
  "x-ui": { "widget": "model-select", "purpose": "Chat", "group": "basic" }
},
"toolNames": {
  "type": "array",
  "items": { "type": "string" },
  "maxItems": 64,
  "title": "指定工具",
  "description": "留空表示不挂载普通工具；MCP 工具与子智能体分别由下方配置控制",
  "x-ui": {
    "widget": "tool-select",
    "group": "basic",
    "visibleWhen": { "param": "toolMode", "in": ["whitelist"] }
  }
},
"knowledgeIds": {
  "type": "array",
  "items": { "type": "string", "format": "longId" },
  "minItems": 1,
  "maxItems": 16,
  "title": "知识库",
  "x-ui": { "widget": "knowledge-select", "group": "basic" }
},
"reasoningEffort": {
  "type": "string",
  "enum": ["none", "low", "medium", "high", "extra_high"],
  "title": "推理档位",
  "x-ui": {
    "widget": "select",
    "group": "sampling",
    "enumLabels": { "none": "关闭", "low": "低", "medium": "中", "high": "高", "extra_high": "极高" }
  }
}
```

**规范要点**：
- `toolMode` 声明必须带标准关键字 `"default": "whitelist"`，前端 `visibleWhen` 缺省比较用 `currentParams[param] ?? meta.defaultValue`（不写死字段名）。
- `x-ui` 允许的键闭集：`widget`（string）、`group`（`basic`/`sampling`/`io`/`retry`）、`purpose`（string）、`rows`（正整数）、`enumLabels`（string→string 映射）、`visibleWhen`（`{ "param": "<同节点参数名>", "in": [<允许值>] }`）。不引入任意 JS 表达式条件渲染，保持 JSON 可静态分析。
- `visibleWhen` 首期只服务 `toolMode → toolNames` 一处，但由 Schema 声明而非前端写死字段名；条件不满足时仅隐藏表单项，**不清空已存值**（避免用户来回切换丢失勾选）。
- `widget` 闭集（前端 TS 联合类型 + 后端单测双向锚定）：`select`、`radio-group`、`model-select`、`tool-select`、`sub-agent-select`、`mcp-select`、`knowledge-select`、`variable-textarea`、`code-textarea`、`input-map-editor`、`json-schema-editor`、`json-text`、`form-field-select`、`assignments-editor`、`retry-policy`。后端在 `AiNodeComponentRegistry` 测试中遍历全部 16 类描述符断言每个 `x-ui.widget` 都在上述闭集内、`group` 合法、`visibleWhen.param` 指向同节点已声明字段且 `in` 值属于目标 `enum`。

**后端集中常量**：为避免字符串散落拼错，在 `Core/Components` 新增内部静态常量类 `AiNodeUiWidgets`（PascalCase 常量名，字符串值为上述 kebab-case）与 `AiNodeToolModes`（`Whitelist = "whitelist"`、`All = "all"`）；JSON Schema 字符串拼装处可用 C# 插值或占位符替换写入常量值（保证 raw string 可读性，或在测试中断言 schema 中的值与常量一致）。`AiNodeToolModes` 放 `Api.Contracts.Ai`（因为 `AiWorkflowCompiler`、`OrchestrationPublishRule`（Application）与运行 Handler 都需要读 `toolMode` 判定口径，共享枚举值常量应放在可共同引用的契约层）。

### 4.2 `AiNodeParamSchema` 校验器补齐（修 B-05、B-04、B-14）

文件：`backend/modules/AiOrchestration/Core/Components/AiNodeParamSchema.cs`

1. **`Field` 与 `Path` 统一为完整子路径**：`ValidateObject` 中必填缺失（`(path, name, ...)` 改为 `(childPath, childPath, ...)`，`childPath = path + "." + name`）、未知键（同样传 `childPath`）以及类型/枚举/范围/数组项错误一律保证 `issue.Path == issue.Field` 且以 `$` 开头（如 `$.modelKey`、`$.retryPolicy.maxAttempts`、`$.knowledgeIds[0]`；根对象自身 `$`）。同步更新 `<record>` `<summary>` 对 `Field` 的说明。
2. **补 `minItems` / `maxItems`**：在 `case JsonValueKind.Array:` 分支中，先读取 `value.GetArrayLength()`，若 `minItems` 存在且越界、或 `maxItems` 存在且越界，加入 `(path, path, AiNodeParamIssueCodes.Range, ...)` issue；随后**不短路继续遍历 `items`** 做元素校验（同时给出长度错误与具体非法元素路径）。
3. **支持 `format: "longId"`**：`case JsonValueKind.String:` 分支内（`TypeMatches` 已通过）若 `format == "longId"`，要求 `long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedId) && parsedId > 0`（`using System.Globalization;`），否则报 `Range`。JSON Number 本身因 `items.type == "string"` 已被 `TypeMatches` 判为 `Type`。
4. **补 `additionalProperties` 对象 schema 与无 `properties` 时的检查**：移除「无 `properties` 就提前 return」的逻辑；对象分支统一处理：`additionalProperties` 为 `false` 时未声明键报 `Unknown`；`additionalProperties` 为 `JsonValueKind.Object`（如 `inputMap` 的 `{"type":"string"}`）时，未在 `properties` 中声明的每个属性值以 `path + "." + property.Name` 递归调用 `ValidateValue` 校验该 schema（例如 `inputMap` 的 value 写成数字会报 `TYPE`）。
5. **不改 `additionalProperties: false` 对 `params` 实例键的语义**：`title`/`description`/`x-ui` 是 Schema 自身的键不是 `params` 实例的键，不会误报 `UNKNOWN`。`LlmNodeHandler.TryNormalizeStructured` 复用本验证器校验模型输出 JSON，以上全部是标准 JSON Schema 行为，保持通用语义。更新类头 `<summary>` 关键字列表（注意注释门禁：无 `§`、无编号、单行 ≤140 字符、连续 `///` ≤15 行）。

### 4.3 Schema 值口径与节点描述符改造（修 B-04、B-06、B-09、B-10）

文件：`backend/modules/AiOrchestration/Core/Components/AiNodeComponentRegistry.cs`

一次性调整（不做双格式兼容）：
1. **ID 数组全部字符串化**：
   - `Agent.subAgentIds`、`Agent.mcpServerIds`、`Retrieval.knowledgeIds` 的 `items` 统一改为 `{"type":"string","format":"longId"}`，保留各自 `minItems`/`maxItems`，补 `title`/`x-ui`。
2. **Agent 新增 `toolMode`**：
   - `"toolMode":{"type":"string","enum":["whitelist","all"],"default":"whitelist","title":"普通工具范围","x-ui":{"widget":"radio-group","group":"basic"}}`（非必填，运行与体检缺省一律按 `whitelist` 处理）；
   - `toolNames` 保持 `items.type:"string"`，`x-ui` 配 `widget:"tool-select"` + `visibleWhen` 指向 `toolMode`（`in: ["whitelist"]`）；
   - 补 `allowWriteTools`（title 写明「普通工具写操作」，description 说明仅过滤普通写工具）、`maxTurns`、`historyWindow` 等的 `title`/`description`/`group`。
3. **补 `UserFillUp.replyTemplate` 与 `Approval.replyTemplate` 声明（修 B-13）**：`{"type":"string","maxLength":...,"title":"回复模板","description":"...","x-ui":{"widget":"variable-textarea","group":"basic","rows":3}}`（`maxLength` 参照同类 `summaryTemplate` 上限），消除 Handler 已读而 Schema 拒绝的错位。`retryPolicy` 内层补 `title`/`enumLabels`（`retryOn` 前端按 `items.enum` 渲染多选）。
4. **补齐所有 16 类节点所有字段的中文 `title` 与 `description`**：
   - 面向业务用户写清业务含义与约束，例如 `inputMap` 的 description 写「为直接上游节点输出起别名，模板中用 {{别名.content}} 引用；多上游节点建议显式配置」，不要在文案里引用内部类名。
   - `inputMap` 键名与上游合法性由编译器检查（`propertyNames` 不在校验器关键字集内，见 §4.5）。
5. **ID 产出方同步字符串化（修 B-15，范围含 Projector + 模板种子 + Applier）**：
   - `AiWorkflowProjector`（`BuildAgentParams` 与 Retrieval 参数构造）：`mcpServerIds`、`subAgentIds`、`knowledgeIds` 三处全部输出**字符串数组**（`id.ToString(CultureInfo.InvariantCulture)`，已字符串的 `mcpServerIds` 原样透传字符串数组）；`BuildAgentParams` 固定写 `"toolMode": "whitelist"`，且 `toolNames` 为 null/空时显式写 `[]`（不再被 `SerializeParams` 剔除，因为原单 Agent 快照 `Skills.ToolNames` 空/null 在原 `IsSelected` 下本来就不挂普通工具，显式写 `"whitelist"` + `[]` 与原运行口径完全一致且绝不扩权为 `"all"`）。
   - `AiAgentTemplateSeeds`：5 套模板凡构造 Agent 节点 `toolNames` 处显式写 `toolMode = "whitelist"`（未用 `toolNames` 的 Agent 节点也补 `toolMode = "whitelist", toolNames = Array.Empty<string>()` 使语义明确）；3 套含 `PlaceholderKnowledgeId` 的 Retrieval 模板占位改为**字符串数组 `new[] { "0" }`**（可新增字符串常量 `PlaceholderKnowledgeIdText = "0"`，保留原 `int` 常量或替换引用）。
   - `AiAgentTemplateApplier.ReplaceNode`：占位识别兼容字符串 `"0"`（未发布不留数字双轨，统一识别字符串 `"0"`，种子已改为字符串占位），替换时写入 `JsonSerializer.SerializeToNode(knowledgeIds.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToArray(), JsonDefaults.Storage)`（字符串数组）；用户未传知识库时保留字符串占位 `["0"]`，发布编译期被 `format:longId`（`>0`）拦截在 `params.knowledgeIds` 提示选择知识库。同步更新 `AiAgentTemplateApplierTests` 的 `KnowledgeIdsOf`（读 `GetString()` 并断言）与占位断言。

### 4.4 运行时消费改造：接通子智能体与 MCP（修 B-02、B-06）

**目标**：`Agent` 节点按「普通工具（`toolMode`+`toolNames`） ∪ MCP 服务器（`mcpServerIds`） ∪ 子智能体（`subAgentIds`）」并集挂载；`Tool` 节点单工具直调行为不被新白名单误伤。

#### 4.4.1 契约层调整

文件：`backend/framework/MudAdmin.Api.Contracts/Ai/AiOrchestrationPorts.cs`、`Ai/AiToolKeys.cs`

- 扩展 `AiNodeAgentRequest`（当前末尾参数为 `AiNodeStructuredOutput? StructuredOutput = null`，在末尾追加带默认值参数，位置参数顺序不变）：
  - `string ToolMode = AiNodeToolModes.Whitelist`
  - `IReadOnlyList<long>? SubAgentIds = null`
  - `IReadOnlyList<long>? McpServerIds = null`
  - `AiNodeToolModes` 常量类放 `Api.Contracts/Ai`（`Whitelist = "whitelist"`、`All = "all"`，`public static class`，供模块 Core、Application、AI 适配器三方共同引用）。
- `AiToolKeys` 增加 `public const string AgentKeyPrefix = "agent:";`（`Agent(long)` 改用 `$"{AgentKeyPrefix}{agentId}"`）及静态帮助 `IsMcpToolKey(string)`、`IsSubAgentToolKey(string)`、`IsSkillToolKey(string)`（用 `StartsWith(prefix, StringComparison.Ordinal)`；空值安全）。普通工具判定统一为 `!IsMcpToolKey && !IsSubAgentToolKey && !IsSkillToolKey`。
- 全局 grep `new AiNodeAgentRequest(` 核对调用点（生产仅 `AgentNodeHandler.cs:71`，测试仅 `AiReplayPayloadAndRecordedTests.cs:123`、`AiEvalEndpointTests.cs:456` 等，编译器报错处全部核对）；`AiNodePortAdapters` 内无 `request with { ... }` 重建，直接复用 `request` 对象传给 `RunAsync`/`RunStreamAsync` 天然保留新字段。

#### 4.4.2 `AgentNodeHandler` 读取参数

文件：`backend/modules/AiOrchestration/Core/Components/Nodes/Basic/AgentNodeHandler.cs`、`RetrievalNodeHandler.cs` 与 `AiNodeParams.cs`

- `AiNodeParams`（`internal static class`）：将 `IntArrayParam`/`ReadIntArray` 改名为 `LongArrayParam`/`ReadLongArray`，返回 `IReadOnlyList<long>?`（或 `IReadOnlyList<long>` 空列表，与原签名风格保持一致），**元素只接受 `JsonValueKind.String`** 且 `long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0`，非字符串与 `<=0` 元素跳过；**不再接受 JSON Number**。
- `AgentNodeHandler` 组装 `AiNodeAgentRequest` 末尾显式传：`ToolMode = string.Equals(node.StringParam("toolMode"), AiNodeToolModes.All, StringComparison.Ordinal) ? AiNodeToolModes.All : AiNodeToolModes.Whitelist`、`ToolNames` 保持 `StringArrayParam` 读取结果（空数组不再被转成隐式全量）、`SubAgentIds = LongArrayParam(node, "subAgentIds")`、`McpServerIds = LongArrayParam(node, "mcpServerIds")`。
- `RetrievalNodeHandler` 改用 `LongArrayParam(node, "knowledgeIds")`（原 `IntArrayParam` 删除，调用点全部更新）。

#### 4.4.3 `AiNodeToolsetBuilder` 职责分离与双趟并集装配（核心）

文件：`backend/framework/MudAdmin.AI/Orchestration/AiNodeToolset.cs`、`Tools/AiToolCatalog.cs`（仅 `ApplyToolBudget` 可见性 `private` → `internal`）、`Orchestration/AiNodePortAdapters.cs`

删除原混淆语义的 `BuildAsync`，拆成两个内部入口（`AiNodeToolsetBuilder` 本身 `internal sealed class`，无需改可见性），共用私有 `BuildCoreAsync` 完成 `AiTurnToolScope` 构造、`AiTurnAttemptScope` 组装、`middlewarePipeline.BuildToolInvoker` 与 `AiMiddlewareAIFunction` 包装：

1. **构造函数追加依赖**（全部 Scoped，与现有 `AddScoped<AiNodeToolsetBuilder>()` 兼容）：
   `IAiAgentRuntimeReader agentRuntimeReader`、`ICurrentClientDomain clientDomain`、`AiTurnEngine subAgentInvoker`（具体类，同程序集 `MudAdmin.AI.Chat.Turns.AiTurnEngine`，Scoped 注册，实现 `IAiSubAgentInvoker`；不注入未注册 DI 的 `IAiSubAgentInvoker` 接口）。同时 `using MudAdmin.Api.Contracts.Context;`、`MudAdmin.Api.Contracts.Ai;`、`MudAdmin.AI.Tools;`（注意现有 `AiNodeToolsetBuilder.cs` 顶部 `using` 现状，避免类型别名——禁用 `using X = Y` 别名门禁，同名类型用限定名）。

2. **`BuildForAgentAsync(AiNodeCallContext call, AiNodeAgentToolsetSpec spec, CancellationToken ct)`**
   - `internal sealed record AiNodeAgentToolsetSpec(string ToolMode, IReadOnlyList<string>? ToolNames, IReadOnlyList<long>? McpServerIds, IReadOnlyList<long>? SubAgentIds, bool AllowWriteTools)`（放 `AiNodeToolset.cs` 内）。
   - 归一 `toolMode`：非 `"all"` 一律按 `"whitelist"`；`allowWriteTools` 默认 false；`subAgentIds` 去重且 `>0`。
   - **解析子智能体快照**（仅当 `subAgentIds.Count > 0`）：`domain = await clientDomain.GetDomainAsync(ct)` → `await agentRuntimeReader.ListPublishedByIdsAsync(ids, domain, ct)` → 过滤 `sub.AgentId != call.AgentId`（排除自引用）且 `!string.Equals(sub.Config.OrchestrationMode, AiOrchestrationModes.Graph, StringComparison.OrdinalIgnoreCase)`（排除 graph 目标，与发布体检一致；`AiOrchestrationModes.Graph` 值 `"graph"`）并按请求 ID 集合收敛，保持 `subAgentIds` 声明顺序（`ListPublishedByIdsAsync` 顺序不保证时按 `ids` 重排）。
   - 若解析出子智能体，构造 `subContext = new AiSubAgentCallContext(ParentTurnId: 0, Depth: 1, SessionId: sessionId, MaxReferenceDepth: AiTurnCallContext.DefaultMaxReferenceDepth, Preview: false, AutoRun: null)`（`sessionId = call.SessionId ?? $"graph-{call.RunId}"` 与 scope 一致），否则 `subContext = null`、`subInvoker = null`（传 null 给 `SubAgentInvoker` 参数而非非空占位）。
   - **Pass A（普通工具 + 子智能体）**：构造 `AiTurnToolsetRequest(currentUser.IsAdmin, AiTurnToolsetBuilder.RoleIds(currentUser), Skills: null, ExcludeWriteTools: false, SkillRefs: null, SubAgents: subAgents, SubContext: subContext, SubAgentInvoker: subInvoker, TurnScope: scope, AgentId: call.AgentId, AgentVersionId: call.AgentVersionId)`（注意 `TurnScope` 参数名以 `AiTurnToolsetRequest` 定义为准，现有 `AiNodeToolset.cs:56` 已用 `TurnScope: scope`），调 `await toolCatalog.ResolveEntriesAsync(requestA, applyBudget: false, ct)`。对结果过滤：
     - `AiToolKeys.IsMcpToolKey(key) || AiToolKeys.IsSkillToolKey(key)` → **剔除**（Pass A 排除 MCP 与技能；技能工具由智能体技能绑定管理）；
     - `AiToolKeys.IsSubAgentToolKey(key)` → **保留**（已由 `subAgents` 白名单与角色授权决定，且 `ExcludeWriteTools: false` 不会被 `WritesData` 误过滤）；
     - 其余普通工具：`ToolMode == All` 时要求 `spec.AllowWriteTools || !entry.Descriptor.WritesData`；`Whitelist` 时要求 `toolNameSet.Contains(entry.Function.Name) && (spec.AllowWriteTools || !entry.Descriptor.WritesData)`（`toolNameSet` 用 `StringComparer.Ordinal` HashSet）。
   - **Pass B（MCP，仅当 `mcpServerIds.Count > 0`）**：构造 `requestB` 与 A 的差别仅为：`Skills: new AiAgentSkillsConfig(ToolNames: [], McpServerIds: mcpServerIds.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToArray())`、`SubAgents: []`、`SubContext: null`、`SubAgentInvoker: null`（`ExcludeWriteTools: false`）。调 `ResolveEntriesAsync(requestB, applyBudget: false, ct)`，只保留 `AiToolKeys.IsMcpToolKey(entry.Descriptor.ToolKey)` 的条目（天然只含白名单 MCP 服务且通过角色授权）。
   - **合并与单次预算**：Pass A 顺序在前、Pass B 在后，按 `ToolKey`（`Ordinal` HashSet）去重合并成列表，调一次 `toolCatalog.ApplyToolBudget(merged)`（改为 `internal` 后同程序集可直接调用，完成单轮 `MaxToolsPerTurn` 裁剪与超限告警日志）。
   - 将合并结果交给私有 `BuildCoreAsync` 包装（`AiTurnAttemptScope` 上填 `SubContext = subContext`、`SubAgentNames = subAgents.ToDictionary(s => s.AgentId, s => s.Name)`、`AutoRun = autoRun`——`BuildForAgentAsync` 签名保留 `AiAutoRunBudget? autoRun` 参数，与现有 `AiNodeAgentRunnerAdapter` 传入 `runBudget` 一致）。

3. **`BuildForSingleToolAsync(AiNodeCallContext call, string toolName, AiAutoRunBudget? autoRun, CancellationToken ct)`**（供 `AiToolInvokerAdapter.InvokeAsync` 调用）
   - 请求沿用 `Skills: null, SubAgents: [], ExcludeWriteTools: false, SubContext: null, SubAgentInvoker: null`，`ResolveEntriesAsync(request, applyBudget: false, ct)` 后按 `entry.Function.Name == toolName`（`Ordinal`）精确匹配单个条目（兼容普通工具名与 `mcp_...` 运行期函数名直调，不受 Agent `mcpServerIds` 空集影响；仍受角色授权过滤），再复用同一 `ApplyToolBudget` 与 `BuildCoreAsync` 包装。
   - 调用点修改（`AiNodePortAdapters.cs` 共 3 处 `BuildAsync`）：
     - `AiNodeAgentRunnerAdapter.RunAsync`(:251) 与 `RunStreamAsync`(:270) 改调 `BuildForAgentAsync(request.Call, new AiNodeAgentToolsetSpec(request.ToolMode, request.Tools?.Select(t => t.Name).ToArray(), request.McpServerIds, request.SubAgentIds, request.AllowWriteTools), runBudget, ct)`（若 `AgentNodeHandler` 把 `toolNames` 转成了 `List<AiNodeToolSpec>` 放在 `request.Tools`，从 `request.Tools.Select(t => t.Name)` 提取函数名最顺，无需改 `AiNodeToolSpec` 结构）；
     - `AiToolInvokerAdapter.InvokeAsync`(:356) 改调 `BuildForSingleToolAsync(request.Call, request.Name, autoRun: null, ct)`，保持后续 `FirstOrDefault(candidate => candidate.Name == request.Name)` 与 `TakePending()` 提案语义不变（写工具仍产生 `PendingAction` 走人工确认）。

### 4.5 编译器与运行期可观测性修复（修 B-08、B-11 前缀）

文件：`backend/modules/AiOrchestration/Core/Compile/AiWorkflowCompiler.cs`、`AiNodeCatalogContracts.cs`、`AiNodeExecutionContext.cs`、`AiWorkflowRunner.Retry.cs`

1. **移除伪保留根 `env`**：`AiWorkflowCompiler.cs:37-38` 的 `ReservedRoots` 去掉 `"env"`，改为 `{ "sys", "item", "index", "now" }`；`AiCanvasValueResolver.cs:48-51` 删除 `env` 特判分支（落入后续普通解析返回 null）。效果：`{{env.xxx}}` 编译期直接报 `TemplateReferenceUnknown`（对应现有测试 `AiWorkflowCompilerTests.cs:344` 的 `[InlineData("env")]` 改为验证 `env` 不再被视为保留根）。全局 grep 确认无内置种子模板或测试夹具依赖 `{{env.`，有则一并清理。
2. **`inputMap` 编译期校验补强（全节点覆盖、复用既有错误码、不重复报）**：
   - 新增 `ValidateInputMaps(workflow, issues)` 对所有节点执行，在 `ValidateInputRules` 之前调用：
     - 遍历该节点 `InputMapEntries`（含非字符串 value 条目一并识别——把 `InputMapEntries` 解析处或专门辅助方法扩展为能拿到原始 `JsonElement`，非字符串 value 直接按上游非法处理）：`Alias` 不匹配 `NodeIdPattern`（`ValidationPatterns.Identifier64()`）或等于保留根（`sys`/`now`/`item`/`index`）→ 报 `AiWorkflowCompileCodes.DataFromConflict`（`field: "params.inputMap"`，文案说明别名非法/与保留根冲突）；
     - 上游集合 `directUpstreams = 当前节点入边（edge.To == node.NodeId 且数据边口径与现有 ValidateInputRules 一致，直接沿用其 `From` 集合写法）`：`Upstream` 不在 `directUpstreams` 中（含不存在节点、非直接上游、指向自身）→ 报 `AiWorkflowCompileCodes.DataFromUnknown`（`field: "params.inputMap"`）。
   - 从 `ValidateInputRules`（仅 `inCount >= 2` 执行）中**移除**原有逐条 `inputMap` 别名/上游循环（避免一条问题报两次），保留其多入边 `dataFrom` 互斥/未知/`InputRuleMissing` 逻辑不变。`WithInputMapRoots` 逻辑不变（此时合法别名已保证不撞保留根）。
3. **Schema issue 的 `field` 统一 `params.` 前缀**：
   - `AiWorkflowCompiler` `ValidateNodes` L186-189 把 `Issue(node.NodeId, problem.Field, ...)` 改为 `Issue(node.NodeId, ToParamField(problem.Path), MapParamCode(problem.Code))`；`ToParamField`：`path == "$"` 返回 `"params"`，`path` 以 `"$."` 开头返回 `"params." + path[2..]`，否则兜底 `"params." + path.TrimStart('$')`（保留 `[0]` 下标）。前端统一用 `/^params\.([^.\[]+)/` 取顶层 key。
   - 全局 grep `tests/MudAdmin.Modules.AiOrchestration.Tests` 中编译 issue `Field`/`$` 断言同步更新为 `params.xxx`。
4. **模板渲染告警不再静默（修 B-08）**：
   - `AiNodeExecutionContext` 声明改为 `public sealed partial class`，主构造末尾加可选参数 `ILogger? logger = null` 存私有字段；类内新增 `private static partial class Log`，用 `[LoggerMessage(Level = LogLevel.Warning, Message = "...nodeId={NodeId}, runKey={RunKey}, warnings={Warnings}")]` 源生成方法（禁止 `logger.LogWarning` 直调）。`RenderAsync` 中 `rendered.Warnings.Count > 0 && _logger is not null` 时记录（参数含 `string.Join("; ", rendered.Warnings)`），**不抛异常、不改变保留原占位并脱敏返回的文本**。
   - `AiWorkflowRunner`（显式构造函数，已是 `partial`）末尾加可选参数 `ILogger<AiNodeExecutionContext>? logger = null` 存字段；`AiWorkflowRunner.Retry.cs:132` `new AiNodeExecutionContext(...)` 末尾传 `logger`。DI（`AddScoped<AiWorkflowRunner>()`）自动注入 `ILogger<T>`，既有 8 处测试 `new AiWorkflowRunner(a, b, c)` 与模块注册代码**零改动**。

### 4.6 发布体检修复与资产有效性补齐（修 B-01、B-07，完善兜底）

文件：`backend/framework/MudAdmin.Application/System/AiAgentPublish/OrchestrationPublishRule.cs`（参照 `SkillPublishRule.cs`、`KnowledgePublishRule`（若存在）的端口注入与批量校验风格）

#### 4.6.1 修正误判

1. **构造函数端口追加（全部可选默认 `null` + `AiCapabilityResolver.SingleOrNone(port ?? [], "描述")`）**：保留原 3 个位置参数不动，末尾追加 `IEnumerable<IAiToolCatalog>? toolCatalogs = null`、`IEnumerable<IAiAgentRuntimeReader>? agentRuntimeReaders = null`、`IEnumerable<IAiMcpServerDirectory>? mcpServerDirectories = null`、`IEnumerable<IAiKnowledgeCatalog>? knowledgeCatalogs = null`（端口类型分别在 `Application.Ai.Ports` 与 `Api.Contracts.Ai`，Application 引用合规；既有测试 3 参 `new` 不炸，DI 下全部正常解析）。仅当 `_toolCatalog is not null` 时才在需要时调一次 `tools = await _toolCatalog.ListAsync(ct)`。
2. **Tool 节点与 `toolNames` 工具校验（修 B-01）**：
   - 普通工具候选集：`tools` 中按 `ToolKey` 剔除 `mcp:`/`agent:`/`skill:` 前缀后的普通工具，建 `byName`（`StringComparer.Ordinal`，同名取首个）与 `grantedToolKeys`（来自 `_toolGrantProvider?.ListAsync(ct)`，为 null 时授权检查降级跳过但存在性检查仍做）。
   - Tool 节点 `toolName`：找不到普通工具 → `node_tool_unavailable`（`field: "params.toolName"`）；找到且 `RequiresGrant && grantedToolKeys is not null && !grantedToolKeys.Contains(tool.ToolKey)` → `node_tool_not_granted`（文案显示 `DisplayName` 说明未授权给任何角色，`field: "params.toolName"`）。
   - Agent 节点 `toolNames`（当 `toolMode != "all"` 时非空才有意义）：复用同一校验方法逐个查存在性/授权，`field: "params.toolNames"`。
3. **推理需求判定（修 B-07）**：重写 `RequiresReasoning`：`effort` 非空且不等于 `"none"`（OrdinalIgnoreCase）→ true；`output` 非空且不等于 `"none"`（覆盖 `summary`/`full`）→ true；其余 false。
4. **Agent 工具能力位判定（`ValidateModelNodeAsync` 中 `!llm` 分支）**：`usesTools` 更新为：`toolMode == "all"` 或 `toolNames` 非空 或 `subAgentIds` 非空 或 `mcpServerIds` 非空（`allowWriteTools` 单独为 true 不挂载工具不算使用工具，修正原 `|| BoolParam(allowWriteTools)` 误判——当无其他来源时开关不产生任何工具），模型 `!model.SupportsTools` 时报 `node_model_capability_missing`（`field` 指向触发来源参数）。

#### 4.6.2 新增资产存在性/启用态校验（在编译 `Success` 后执行）

严格在 `MudAdmin.Application` 层内做，只用 `Api.Contracts`/`Application` 端口（不引用 `MudAdmin.AI` 或 `modules/*` 实现类）。各端口为 null（如单测未注入）时跳过对应资产项检查。

| 目标参数 | 校验内容 | issue code 与 field |
| --- | --- | --- |
| `Agent.subAgentIds` | 新增 `LongIdArrayParam`（读 `JsonValueKind.String` 元素并 `long.TryParse` 过滤 `>0`）收集 ID 集合；`await _agentRuntimeReader.ListPublishedByIdsAsync(ids, null, ct)` 批量取已发布快照（domain 为 null 按管理端处理）：每个请求 ID 先判 `id == context.Agent.Id` → `node_subagent_self_reference`；不在返回列表中或 `Config.OrchestrationMode == AiOrchestrationModes.Graph` → `node_subagent_unavailable`（阻断 graph 目标，与运行期过滤一致） | `node_subagent_unavailable` / `node_subagent_self_reference`，`field: "params.subAgentIds"` |
| `Agent.mcpServerIds` | `LongIdArrayParam` 转 `long` 集合；`_mcpServerDirectory.ListEnabledAsync(ct)` 一次取启用服务（元素 `Id` 为 `long`），请求 ID 不在启用集合 → 阻断（`mcpServerIds` 为空时直接跳过不查端口） | `node_mcp_unavailable`，`field: "params.mcpServerIds"` |
| `Retrieval.knowledgeIds` | `LongIdArrayParam` 非空时 `_knowledgeCatalog.GetHealthAsync(ids, ct)` 批量查询；返回项中不存在对应 ID、`!health.Exists` 或 `!health.Enabled` → 阻断（先核对 `AiKnowledgeHealth` record 字段名） | `node_knowledge_unavailable`，`field: "params.knowledgeIds"` |
| `Retrieval.rerankModelKey` | 非空时经 `modelCatalog.FindAsync` 校验存在、`Enabled` 且 `ModelType` 为 `AiModelTypes.Rerank`（常量值 `"Rerank"` 以源码为准） | `node_rerank_model_unavailable` / `node_model_type_invalid`，`field: "params.rerankModelKey"` |

> 同步在 `OrchestrationPublishRule` 遍历循环中去掉 Tool 节点的 `continue` 短路跳过其它检查问题（Tool 节点无模型参数，`continue` 可保留；Agent 节点需**同时**跑 `ValidateModelNodeAsync` 与 `toolNames`/`subAgentIds`/`mcpServerIds` 资产检查，不要在 `Agent` 分支检查后漏调 `ValidateModelNodeAsync`——现有循环已对各类型 `continue`，扩展时保持每个节点进入对应组合检查方法）。所有 `field` 保持 `params.<key>` 格式与前端 `data-param-key` 对齐。

### 4.7 当前用户可用工具候选接口（修 B-12）

不复用 `GET /ai/tool/list`（避免要求编排编辑者持有 `ai:tool:list` 管理权限，也不泄露 `roleIds` 角色配置；同时只返回当前用户运行期真正可见的工具，避免选了却运行挂不上）。

- **路由与宿主**：在 `backend/hosts/MudAdmin.Api/Controllers/Ai/AiToolController.cs` 新增 `GET /ai/tool/options`：
  - `[RequirePermission("ai:agent:query")]`（**复用已有权限码，不新增权限码**；持有智能体查看/编辑权限即可拉取工具候选）。
  - `[OperLog("AI 工具", BusinessType.Query, Action = "查询编排可选工具", Target = "AI 工具", IsSaveResponseData = false)]`（与相邻查询动作一致；若 `OperLogDeclarationArchitectureTests` 有豁免白名单规则按其执行，先保持显式 `[OperLog]`）。
  - 动作签名返回 `R<AiToolOptionListResult>`（`AiToolOptionListResult` / `AiToolOptionItem` record 放 `backend/framework/MudAdmin.Api.Contracts/Ai/AiToolDtos.cs`：`Name`、`DisplayName`、`Description`、`Source`、`RequiresGrant`、`WritesData`；字段全部为字符串/布尔，无 long 精度问题）。
- **Query / DTO / Handler 位置（严格对齐 `GetAiToolListQuery` 先例与分层约束）**：
  - `GetAiToolOptionsQuery`（`public sealed record GetAiToolOptionsQuery : IQuery<AiToolOptionListResult>;`，具体接口签名照 `AiToolQueries.cs` 现有 `GetAiToolListQuery` 写法）放 `backend/framework/MudAdmin.Application/Ai/AiToolQueries.cs`（**不放宿主**，保持查询协议与 Handler 分离的 CQRS 门禁约定）。
  - `GetAiToolOptionsQueryHandler` 放 `backend/hosts/MudAdmin.Api/Ai/AiToolHandlers.cs`。
  - `AiToolCatalog.ListVisibleAsync` **不提升到 `IAiToolCatalog` 接口**（参数 `AiTurnToolsetRequest` 在 `MudAdmin.AI`，接口在 `Application`，跨层不可达）。改为在 `AiToolCatalog` 类方法签名末尾加可选参数 `bool applyBudget = true`，内部传 `ResolveEntriesAsync(request, applyBudget, ct)`。
- **Handler 实现口径**：注入 `AiToolCatalog catalog`（具体类，宿主已引用 `MudAdmin.AI`）与 `ICurrentUser currentUser`（`Microsoft.AspNetCore` 或 `Api.Contracts.Context` 命名空间以现有 Handler 为准）。构造 `AiTurnToolsetRequest(isSuperAdmin: currentUser.IsAdmin, roleIds: currentUser.LoginUser?.Roles.Select(r => r.RoleId).Distinct().ToArray() ?? [], Skills: null, ExcludeWriteTools: false, SkillRefs: null, SubAgents: [], SubContext: null, SubAgentInvoker: null)`，调 `catalog.ListVisibleAsync(request, ct, applyBudget: false)`。在**后端**直接按 `ToolKey` 前缀剔除 `mcp:`/`agent:`/`skill:`（用 `AiToolKeys` 新辅助方法），只返回普通工具并映射为 DTO。这样前端不再按中文 `Source` 字符串过滤，也彻底避开 MCP `Descriptor.Name` 与运行期函数名不一致的陷阱。
- **契约门禁影响**：
  - OpenAPI：`GET /ai/tool/options` 路由前缀 `/ai` 落入 **`resource`** 分组（在 6 个允许分组并集内，`ContractTests` 通过）。更新基线方式（本机无 pwsh）：在 `backend/` 下 `MUDADMIN_CONTRACT_UPDATE=1 dotnet test tests/MudAdmin.ContractTests/MudAdmin.ContractTests.csproj -f net10.0` 后**人工审查 `openapi.baseline.json` diff** 确认只新增预期端点与 DTO，再不带环境变量复跑 ContractTests + ArchTests。
  - 权限码复用已有 `ai:agent:query`（已在 `permissions.baseline.json`），前端无需重新生成权限码常量，跑 `check-permissions.mjs` 验证。

---

## 5. 前端技术方案（高级程序员视角）

### 5.1 元数据解析扩展（原文件升级）

文件：`frontend/admin/src/views/ai/agent/composables/workflow-param-schema.ts`（**保留原路径**，避免测试与引用无意义搬迁；组件移走后仅它留作纯函数解析器，<350 行）

1. 新增导出类型（`WorkflowParamWidget` 联合类型严格对应 §4.1 后端闭集）：
   - `WorkflowParamMeta` 增加：
     - `title?: string`（label 显示 `title || key`）
     - `description?: string`
     - `widget?: WorkflowParamWidget`
     - `group?: 'basic' | 'sampling' | 'io' | 'retry'`
     - `purpose?: string`（供 `model-select` 读 `Chat`/`Rerank`）
     - `rows?: number`
     - `enumLabels?: Record<string, string>`
     - `itemEnumOptions?: Array<{ label: string; value: string | number }>`（读取 `items.enum` 与 `items` 上的 `x-ui.enumLabels`）
     - `visibleWhen?: { param: string; in: unknown[] }`（仅接受 `in` 为数组且 `param` 为非空字符串的合法对象，畸形安全丢弃）
   - 保留 `enumOptions`（`label` 计算改为 `enumLabels?.[String(item)] ?? String(item)`）。
   - `readWorkflowParamMetas` 中：
     - `multiline` 保持兜底（`maxLength > 200`）供未标 widget 的字段回落；
     - **不再把 `array` 一刀切为 tags**：`kind` 保持 `'array'`，但 `readWorkflowParamMetas` 额外输出 `arrayItemKind: 'primitive' | 'object' | 'enum'`，前端分发逻辑据此区分字符串/数值数组、`items.enum` 数组、对象数组（无特殊 widget 的对象数组也走安全兜底，绝不走 tags）。

2. `toWorkflowArrayValue` 调整：
   - 纯数字语义的小整数数组仍保留数值转换（如确有），但 ID 数组因 `itemType` 已变为 `'string'` 天然走字符串原样返回；为防止任何 ID 场景误转 number，增加保护：当 schema `format === 'longId'` 时 `itemType` 强制为 `'string'`（`readWorkflowParamMetas` 里处理）。

3. 纯函数辅助（同文件或拆 `composables/workflow-param-visible.ts`，控制行数）：
   - `isParamVisible(meta, currentParams)`：无 `visibleWhen` 返回 true；有则比较 `currentParams[visibleWhen.param]`（缺失时若字段非必填，按后端默认值语义处理：`toolMode` 缺省视为 `"whitelist"`——通用做法：`const currentVal = currentParams[meta.visibleWhen.param] ?? defaultValueOfParam(...)`，最简实现是 Schema 的 `toolMode` 加 `"default": "whitelist"` 并由 `readWorkflowParamMetas` 读取标准 `default` 关键字做缺省比较，`currentParams[param] ?? metaDefault ?? paramDefault`，避免前端写死字段名）。
   - 新增 `defaultValue?: unknown` 字段解析标准 `default` 关键字（同时工具切换初始化时可选用）。

### 5.2 组件拆分与目录结构（严守组件预算门禁）

- **删除**旧文件 `frontend/admin/src/views/ai/agent/components/agent-draft/AgentWorkflowParams.vue`（仅编排面板使用，无其他调用方，已 grep 核实；删除后清理 `components/agent-draft/` 下无用引用，目录其余组件不动）。
- 新建子目录 `frontend/admin/src/views/ai/agent/edit/orchestration/params/`（遵循编排目录 kebab-case 命名风格），所有文件满足默认预算（SFC ≤600、`<script setup>` ≤250、子 SFC ≤500、TS ≤350 行），不进 `component-budgets.json` 的 `entries`：

| 文件 | 职责 | 预估规模（上限约束） |
| --- | --- | --- |
| `workflow-param-form.vue` | 面板入口替代旧 `AgentWorkflowParams`：props `schema`、`modelValue`、`nodeId`、`nodes`（全图节点，供 inputMap/变量候选）、`edges`、`variables`（`dsl.variables` 字典）——**图数据由 `orchestration-node-inspector.vue` 从 `props.editor` 显式传入，不从 `form` 猜字段**；解析 `metas`，按 `group` 分组渲染（`Collapse` 折叠 `sampling`/`io`/`retry`），非分组字段平铺；每项外包 `<div :data-param-key="meta.key">`；统一 `updateParam(key, value)`（`value === undefined` 时 `delete next[key]` 真正删键）经 `update:modelValue` 回写 | SFC <300 行，script <150 行 |
| `param-field-renderer.vue` | 单个字段分发器：label 用 `meta.title || meta.key`，tooltip 用 `description` + 范围提示；`v-if="isParamVisible(meta, modelValue)"`；内部静态映射或 `component :is` 分发专用编辑器；无/未知 widget 交 `param-primitive-field.vue`；非必填值清除在 label 右侧小链接（调 `emit('update:modelValue', undefined)`，由顶层删键） | SFC <420 行 |
| `param-primitive-field.vue` | 纯类型兜底控件（string/enum select、number、boolean switch、primitive array tags、enum array 多选、未知 object JSON），保证原有用例无回归；**不建 `param-field-registry.ts`**，避免组件/TS 循环引用 | SFC <250 行 |
| `param-tool-select.vue` | 工具单/多选：内部调 `useToolOptions`（后端已只返回普通工具，前端不再按 `source` 过滤），`FormSelect`（多选 `mode="multiple"`，`show-search`，`option-filter-prop="label"`），选项 label `displayName（name）` 带「写操作」标记；不在候选中的已选函数名补「不可用工具（name）」占位 | SFC <200 行 |
| `param-asset-select.vue` | 子智能体 / MCP 多选：props `kind: 'subAgent' \| 'mcp'`、`maxItems`、`modelValue: string[]`；子智能体取 `options.subAgents`（`value: String(item.agentId)`），排除 `String(draft.currentAgentId)`（自身 ID 取自 `draft.currentAgentId`，**不是 `form.id`**）；MCP 取 `options.mcpServers`（`value: String(item.id)`）；`optionsReady === true` 时才把已选缺失项合并为失效占位（避免加载中误标失效） | SFC <200 行 |
| `param-knowledge-select.vue` | 知识库多选薄封装：`createKnowledgeSelectorSource()` + `SelectorField`（照抄 `AgentKnowledgeTab.vue` 的 columns/statusOptions/source，`default-status="0"`，`:model-value` 传字符串数组，`@update:model-value` 收窄为 `string[]` 后回写） | SFC <100 行 |
| `param-template-input.vue` | 变量模板编辑器：props `modelValue: string`、`rows`、`nodeId` + 图数据 props（透传自 renderer/form）；用 `Select` 下拉放按钮区（`show-search`、选中即插入并清空 Select 值，分组 options 的 label 用 `t(groupTitleKey)`）；`insertVariable(text)` 用 textarea ref `selectionStart`/`selectionEnd` 插入并回设光标 | SFC <250 行 |
| `param-variable-options.ts` | 纯函数：输入 `nodes`/`edges`/`variables`（字典，键即变量名）/`inputMap`/`nodeId`，计算 §3.5 五组候选。**`.ts` 文件严禁任何中文字面量**：分组标题返回 i18n key（如 `'pages.ai.agent.paramVarGroupAlias'`），`sys` 字段说明也返回 i18n key，由调用方组件 `t()` 翻译；沿入边 BFS/DFS 求祖先集合，按 `parentId` 链判 `Loop`/`Parallel` 宏祖先决定 `item`/`index` | TS <250 行（配套纯函数单测） |
| `param-input-map-editor.vue` | `inputMap` 行编辑器：内部维护编辑行列表（含正在输入的非法别名草稿态，非法行红字提示且不写入 `modelValue` 脏 key）；重命名先删旧 key 再写新 key；全空回传 `undefined` 由顶层删键；右侧上游下拉候选 = **`edges.filter(e => e.to === nodeId).map(e => e.from)` 对应节点**（与编译器直接入边校验严格一致） | SFC <260 行 |
| `param-assignments-editor.vue` | `Variable.assignments` 行编辑器：name Input、type Select（选项走 Schema `items.properties.type.enum` + `x-ui.enumLabels` 读取，不在前端硬编码枚举文案；文案仅作 label 兜底）、valueTemplate 复用 `param-template-input.vue`（小号 rows=1 或普通输入框 + 插入按钮）；回写 `{ name, type, valueTemplate }` 对象数组 | SFC <220 行 |
| `param-json-schema-editor.vue` | `structuredOutput` 开关 + JSON Schema **对象原文**编辑（编辑缓冲文本 `JSON.parse` 为 plain object 才回写对象本身，错误红框不回写；提供「格式化」「插入示例」；开关关闭 emit `undefined` 由顶层 `delete` 删键）；另建轻量 `param-json-text.vue` 处理 `formSchemaJson` **字符串** JSON 校验与格式化（`formSchemaJson` 契约是字符串，不要混淆） | 各 SFC <220 行 |
| `param-retry-policy-editor.vue` | `retryPolicy` 结构化编辑：启用 Switch（关闭删除 `retryPolicy` 键）+ 开启时渲染 `maxAttempts`/`initialDelayMs`/`backoffFactor` 数字框与 `retryOn` 多选（选项直接来自 schema `properties.retryPolicy.properties.retryOn.items.enum`） | SFC <200 行 |
| `use-tool-options.ts`（或放 `composables/use-orchestration-tool-options.ts`） | 模块级缓存当前用户工具候选（`shallowRef` + 单次加载 Promise 单飞 + 错误状态暴露），请求新接口 `GET /ai/tool/options`（前端 API 函数加到 `frontend/admin/src/api/ai/orchestration/index.ts` 或 `api/ai/tool/index.ts`——端点前缀是 `/ai/tool/options`，放 `api/ai/tool/index.ts` 与 `getAiToolList` 并列最自然，类型放同目录 `model.d.ts`） | TS <120 行 |

> `param-field-registry.ts` 与 `param-field-renderer.vue` 之间注意循环引用：`param-field-registry.ts` 只 import 各专用 widget 组件，而基础类型兜底组件 `param-primitive-field.vue` 作为普通 import 直接写在 `param-field-renderer.vue` 模板里，不走 registry，即可彻底避免环。

### 5.3 父子组件接线与上下文传递

- `orchestration-node-inspector.vue`（`edit/orchestration`）：
  - 改引 `params/workflow-param-form.vue`；
  - 传参：`:schema="descriptor?.paramSchema"`、`:model-value="node.params ?? {}"`、`:node-id="node.nodeId"`、`:nodes="graphNodes"`、`:edges="graphEdges"`、`:variables="graphVariables"`（具体 getter 以 `useWorkflowEditor` 返回的 `dsl`/`nodes`/`edges` 只读 ref 为准，实施时读 `use-workflow-editor.ts` 对齐）、`@update:model-value="editor.setNodeParams(node.nodeId, $event)"`。
  - `useAgentDraftContext()` 在当前面板已被 `AgentWorkflowParams` 成功调用，Provider 链路不变；`draft.currentAgentId` 为当前草稿智能体 ID（新建未保存草稿可能为 undefined，此时排除条件跳过）。
  - `nodeIssues` 改为可点击按钮列表：
    - 新增 `focusParam(issue)`：从 `issue.field` 提取参数 key（匹配 `/^params\.([^.\[]+)/` 取 `$1`，或匹配裸顶层 key 集合中的项）；
    - 提取到 key 时，在面板容器 `ref` 上 `querySelector('[data-param-key="' + CSS.escape(key) + '"]')` 调用 `scrollIntoView({ behavior: 'smooth', block: 'center' })` 并加 1.5s 高亮 class；未提取到（如 `edges`/`parentId`）不滚动。
  - 本文件改动后检查行数仍在默认预算内（当前 183 行，增加后预计 <260 行，script <100 行）。
- `editor.setNodeParams` 回写检查：查看 `use-workflow-editor.ts` 的 `setNodeParams` 是否深拷贝/替换节点对象触发节点卡片副标题刷新——模型切换后画布节点卡片上显示的模型名（截图中 `deepseek/deepseek-flash`）应自动更新。实施时确认节点卡片取值来自 `node.params.modelKey`（若是，换 `ModelSelect` 后联动天然生效；补一条组件/编辑器测试断言）。

### 5.4 国际化与字典/硬编码门禁合规

- 新增面板文案全部放 `pages.ai.agent.*` 命名空间下的新 key，语言包实际位置为 **`frontend/packages/foundation/src/i18n/langs/zh-CN/pages/ai/agent.json` 与 `en-US/pages/ai/agent.json`（扁平 JSON，key 不带 `pages.ai.agent.` 前缀，运行时前缀即 `pages.ai.agent.`）**，zh-CN 与 en-US 同步添加（无需改 `namespaces.json`）。
- `paramTagsHint`（“以逗号或回车分隔”）仅保留给真正无候选的兜底原始字符串数组；配了选择器的字段展示各自的业务提示文案（如 `toolWhitelistHint` / `toolAllHint`），不再显示 tags 提示。
- `paramSchema` 的 `title`/`description`/`enumLabels` 由后端中文下发（与描述符 `displayName`/`description` 中文下发口径一致），前端 `label` 只做 `enumLabels` 字典查表渲染，不新增任何硬编码枚举选项数组或中文映射表，确保通过 `pnpm check:dict-hardcode`、`pnpm check:i18n` 与 `check:i18n-namespaces`。
- 业务枚举（如 `reasoningEffort`）仍保持 Schema enum 来源，无需同步 `DictEnum`（`DictEnum` 只对应后端种子字典类型，本次未增删种子字典，不动 `dict-enum.ts`）。

---

## 6. 测试方案（与门禁分层对齐）

### 6.1 后端单元与模块测试

1. **`backend/tests/MudAdmin.Modules.AiOrchestration.Tests`**（新增/更新测试文件，测试方法名用中文业务描述，**不在方法名或注释里写 `BUG-`/`PRD-` 编号**）：
   - `AiNodeParamSchema` 校验测试：
     - `minItems`：空数组 `[]` 对 `minItems:1` 返回 `RANGE`；达到下限通过；
     - `maxItems`：数组长度超 `maxItems` 返回 `RANGE`，数组内非法元素同时报 `TYPE`（验证不短路）；
     - `format: "longId"`：`"1761400000000020001"`（超 JS 安全整数）通过；JSON Number `123` 报 `TYPE`；`"0"`/`"-1"`/`"abc"`/空串报 `RANGE`；
     - 带 `title`/`description`/`x-ui` 的 Schema 校验正常参数不产生 `UNKNOWN`。
   - 描述符注册表测试（遍历 `registry.List()`）：
     - 所有属性含 `title`（非空中文标题）；
     - 所有 `x-ui.widget` 值属于约定闭集、`x-ui.group` 属于合法分组；
     - 所有 `x-ui.visibleWhen` 的 `param` 在同节点 `properties` 中存在，`in` 值属于该目标字段 `enum`；
     - `subAgentIds`/`mcpServerIds`/`knowledgeIds` 的 `items.type == "string"` 且 `format == "longId"`。
   - 编译器测试：
     - `{{env.xxx}}` 编译失败（`TemplateReferenceUnknown`）；`env` 不在允许根；
     - `inputMap` 别名非法（含点号、空格、中文、与保留根同名）与上游 nodeId 不存在/指向自身分别报对应新 issue code；合法 `inputMap` 编译通过且模板中 `{{别名.content}}` 通过根校验；
     - Schema 参数错误的 issue `Field` 均为 `params.xxx`（如 `params.modelKey`），与发布体检格式一致；
     - 更新既有因 `field` 前缀变化而失败的断言。
   - 运行期与 Handler 测试：
     - `AgentNodeHandler` 把 `toolMode`/`toolNames`/`subAgentIds`（字符串 ID）/`mcpServerIds` 正确转换进 `AiNodeAgentRequest`；19 位字符串 ID 精确无精度丢失；非数字字符串不混入 `long` 列表；
     - `RetrievalNodeHandler` 通过 `LongArrayParam` 读取字符串 `knowledgeIds`；
     - `AiNodeToolsetBuilder` 装配矩阵放 **`backend/tests/MudAdmin.UnitTests/AI/AiNodeToolsetBuilderTests.cs`**（`AiNodeToolsetBuilder` 是 `MudAdmin.AI` internal 类型，`InternalsVisibleTo` 仅含 `MudAdmin.UnitTests` 与 `MudAdmin.IntegrationTests`，不含模块测试工程；`UnitTests` 可离线直接跑。可通过自定义假 `IAiToolSource` 列表 + 测试用目录构造函数组装 `AiToolCatalog`，或 mock 目录/端口）：
       - `whitelist` + 空 `toolNames` → 不挂普通工具；
       - `all` → 挂全部当前用户可用普通工具（写工具按 `AllowWriteTools` 过滤）；
       - 选定 `mcpServerIds=[A]` → 只含 A 的 MCP 工具、不含 B 的；`mcpServerIds=[]` → 不含任何 MCP 工具；
       - `subAgentIds` 非空 → 生成对应子智能体调用工具且 `SubContext`/`SubAgentInvoker` 非空、`SubAgentNames` 含名称映射；
       - 三类能力同时配置 → 工具并集无重复、无跨组串扰；
       - 单工具直调入口（`BuildForSingleToolAsync`）在 `mcpServerIds` 为空语境下仍能解析并调用 MCP 工具函数名（锁死 B-02 回归边界）。
     - 模板渲染告警：`AiNodeExecutionContext.RenderAsync` 遇到未知变量时仍返回保留原占位文本且写出一条 Warning 日志（可用测试 logger/记录器断言），正常模板不写日志。

2. **`backend/tests/MudAdmin.UnitTests`**（更新 `AiAgentPublishSplitTests.cs` 及 `AiWorkflowProjectionTests.cs` 等）：
   - `OrchestrationPublishRule`：
     - 内置工具（`RequiresGrant=false`）配 `toolName`（函数名）发布**通过**（B-01 回归金丝雀）；
     - 业务工具已授权（`grantedToolKeys` 含其 `ToolKey`）→ 通过；未授权 → `node_tool_not_granted`；函数名在目录不存在 → `node_tool_unavailable`；
     - Agent `toolNames` 含未授权工具 → 报错定位 `params.toolNames`；
     - `reasoningEffort: "none"` 对 `SupportsReasoning=false` 模型**不报**能力缺失；`reasoningEffort: "low"` 报缺失；`reasoningOutput: "summary"` 对非推理模型报缺失；`"none"` 不报；
     - `toolMode: "all"` 或 `subAgentIds`/`mcpServerIds` 非空 + `model.SupportsTools=false` → 报 `node_model_capability_missing`；
     - `rerankModelKey` 指向 Chat 模型或停用模型 → 报错；
     - `subAgentIds` 含自身/未发布智能体 → 阻断；`mcpServerIds`/`knowledgeIds` 含停用或不存在 ID → 阻断（对应 mock 端口返回值）；
     - 更新所有 `field` 断言为 `params.*`（现有 `AiAgentPublishSplitTests.cs:...` 已断言 `params.structuredOutput` 等，保持一致）。
   - 投影器 `AiWorkflowProjector`：`subAgentIds`/`mcpServerIds` 输出为 JSON 字符串数组，且 ID 精度完整；`toolMode` 写入符合预期。

### 6.2 契约测试与架构门禁

- `./tools/contract-gate.ps1`：
  - 新端点 `GET /ai/tool/options` 需执行一次 `./tools/contract-gate.ps1 -UpdateBaseline` 更新 `openapi.baseline.json`，**人工审查 diff** 确认只新增了预期端点与 DTO schema，并确认它落在允许的 6 个分组之一；若 `permissions.baseline.json` 因端点-权限映射改变而更新，检查前端 `pnpm check:permissions`。
- `dotnet build MudAdmin.slnx`：确保 ArchTests（分层、`ITransactionalCommand`、`DateTime`、`JsonDefaults`、日志源生成、常量 PascalCase、无 `using` 别名）全过。

### 6.3 前端单测与组件测试

- 更新/迁移测试：
  - 保留原 `frontend/admin/src/views/ai/agent/composables/__tests__/workflow-param-schema.test.ts` 原地扩展：`title`/`x-ui`/`items.enum`/`default`/`visibleWhen` 解析、畸形 `x-ui` 安全降级、`longId` 数组回写保持字符串（断言 `"1761400000000020001"` 原样保留，不被 `parseInt` 改值）。
  - 已 Grep 核实 `AgentWorkflowParams.vue` **无任何测试引用**（唯一引用方是 `orchestration-node-inspector.vue`），直接删除即可；新组件测试放 `edit/orchestration/__tests__/`（测试文件若含中文断言文案，注意 `check:i18n` 是否豁免 `__tests__`——参照 `composables/__tests__/workflow-param-schema.test.ts` 现有写法，若脚本只豁免 `.test.ts` 中文字面量即可正常写，先读 `scripts/check-i18n.mjs` 确认）。
- 新增测试（放 `edit/orchestration/__tests__/` 或 `params/__tests__/`）：
  - `param-variable-options.test.ts`（纯函数）：
    - 只含当前节点拓扑前序节点、不含自身与后序节点；
    - 全局变量插入文本为 `{{varName}}` 裸引用；
    - `sys` 8 项字段齐全、不含 `env`；
    - 非宏作用域节点无 `item`/`index`，宏子节点（`parentId` 指向 `Loop`/`Parallel`）含 `item`/`index`；
    - `inputMap` 别名组排在最前且插入 `{{alias.content}}`。
  - `param-template-input.test.ts`：在指定光标位置插入变量、保留前后文本、空文本插入完整 `{{...}}`。
  - `param-input-map-editor.test.ts`：添加合法别名 + 选上游节点回写 `{alias: nodeId}`；非法别名不写入脏 key；重命名别名删除旧键；删除行移除映射。
  - `param-assignments-editor.test.ts`：编辑对象行回写的是对象数组而非 `"[object Object]"`（B-03 金丝雀回归）。
  - `param-field-renderer.test.ts`：未知 widget 回落原类型控件；`items.enum` 数组渲染多选下拉而非 tags；`visibleWhen` 隐藏 `toolNames` 时保留已选值；`structuredOutput` 开关关闭删除键（`undefined`）。
  - `workflow-param-form` 分组折叠默认状态与 `data-param-key` 属性存在性。

---

## 7. 实施步骤、门禁与验收清单

### 7.1 推荐实施顺序（一次性整体交付，中间态不单独发布）

| 阶段 | 内容 | 完成判据 |
| --- | --- | --- |
| Step 1 后端契约与静态校验 | `AiNodeToolModes` 常量、`AiNodeParamSchema` 补 `minItems`/`maxItems`/`longId`、`AiNodeComponentRegistry` 全量 `title`/`description`/`x-ui` 与 ID 字符串化、`toolMode`、编译器移除 `env` + `inputMap` 校验 + `params.` field 统一 | `MudAdmin.Modules.AiOrchestration.Tests` 编译器/Schema 用例通过（运行链路相关测试在 Step 2 同步改完再一起跑） |
| Step 2 后端运行链路与发布体检 | `AiNodeParams.LongArrayParam`、`AgentNodeHandler`/`RetrievalNodeHandler`、`AiNodeAgentRequest` 扩展、`AiNodeToolsetBuilder` 双入口与并集装配、`AiToolInvokerAdapter` 切单工具入口、`AiWorkflowProjector` 字符串 ID、模板告警日志、`OrchestrationPublishRule` 修复与资产检查 | 后端 `dotnet build MudAdmin.slnx` 0 错误；`MudAdmin.UnitTests` 与 `MudAdmin.IntegrationTests`（Category=Component）相关用例全绿 |
| Step 3 工具候选只读接口 | `AiToolDtos` 新 DTO、`AiToolQueries.cs` 加 Query、`AiToolCatalog.ListVisibleAsync` 加 `applyBudget` 可选参数（具体类保留）、`GET /ai/tool/options` Controller + 宿主 Handler（注入具体类 `AiToolCatalog`，后端只返回普通工具，OpenAPI 落 `resource` 分组） | `ContractTests` 通过且基线 diff 人工审查只含预期新增；权限码 `ai:agent:query` 生效 |
| Step 4 前端元数据与组件重构 | `workflow-param-schema.ts` 扩展、API/类型补充、新建 `edit/orchestration/params/` 各组件、`orchestration-node-inspector.vue` 接线与 issue 定位、删除旧 `AgentWorkflowParams.vue`、i18n 语言包补齐 | `pnpm lint && pnpm typecheck && pnpm test:unit` 全绿（含预算、i18n、硬编码字典、边界检查） |
| Step 5 基线更新与全量门禁 | 人工审查后更新 OpenAPI 基线；跑后端 Fast 门禁与契约门禁；清理无关 diff | 下方「交付门禁命令」全部本地跑绿 |

### 7.2 交付门禁命令（本地必须全绿）

后端（`cwd = backend/`）：
```powershell
dotnet build MudAdmin.slnx
./tools/contract-gate.ps1 -UpdateBaseline   # 仅首次为新端点更新基线；人工审查 diff 后复跑下面不带 Update 的命令确认幂等
./tools/contract-gate.ps1
./tools/gate.ps1                            # Fast 交付门禁（构建 + 全部测试工程 + Category=Component 集成测试）
```
> 若后续验证发布态要求，按仓库定义执行 `./tools/gate.ps1 -Profile Full`。

前端（`cwd = frontend/`）：
```powershell
pnpm lint
pnpm typecheck
pnpm test:unit
```
若确认未改构建产物与依赖边界，不强制 `pnpm gate`；但因本次新增了多个 SFC/TS 文件且涉及 `@mud/ui/business/selector` 引用，建议追加执行一次 `pnpm gate`（注意 `build:app:native` 需先注入完整 HTTPS 的 `VITE_API_BASE_URL` 环境变量，不具备条件时如实说明跳过原因，不伪造通过）。

### 7.3 手工端到端验收场景（管理端 `ai/agent` 编辑页「编排图」）

1. **模型与提示词**：选中 `Agent` 节点 → `模型` 显示中文标题且为带图标/搜索的模型下拉，切换模型后画布节点卡片副标题同步更新；在 `系统指令` / `用户输入模板` 点击「插入变量」→ 选择 `sys.query` 与某上游节点的 `content` → 光标处正确插入 `{{sys.query}}` 与 `{{节点ID.content}}`。
2. **普通工具挂载**：默认 `指定工具` 模式下 `toolNames` 为空 → 保存编译通过，试运行确认未挂载普通工具；切换到 `自动挂载全部可用工具` → `指定工具` 下拉隐藏但已选工具不丢失，切回后勾选恢复显示。仅选择 2 个工具 → 试运行模型只能调用这 2 个工具（非超管账号复核时工具不超过该账号角色可见范围）。
3. **MCP 与子智能体**：选择一个启用的 MCP 服务与一个已发布子智能体 → 保存草稿、发布体检通过（无旧有 `toolName` 误报）→ 发布后发起一次能触发子智能体或 MCP 工具的运行 → 运行详情/事件流中确实调用了所选 MCP 工具与子智能体，未选择的 MCP 服务工具未被调用。
4. **知识库精度与选择**：`知识检索` 节点选择 2 个知识库（含大 ID 库）→ 检查请求保存的 DSL JSON 中 `knowledgeIds` 为字符串数组且末位数字与原 ID 完全一致；清空知识库保存/发布被 `minItems` 拦截并提示对应字段。
5. **变量别名（`inputMap`）与消息输出**：给有 2 个上游的 LLM 节点添加两行映射（如 `docA` → 节点 A，`docB` → 节点 B）→ `userTemplate` 变量插入器首组出现 `docA`/`docB`，插入 `{{docA.content}}` 后编译通过 → `消息输出` 节点模板引用 LLM 的 `content` → 试运行最终输出为真实模型回答，不残留 `{{...}}`。
6. **变量赋值与结构化输出**：`变量赋值` 节点添加 2 行赋值（string + number）→ 面板切换其他节点再切回，行数据完整（无 `"[object Object]"`）→ 编译通过。LLM 节点打开「结构化输出」开关填写非法 JSON → 红框提示且原值不被破坏；关闭开关 → DSL `params` 中无 `structuredOutput` 键。
7. **发布体检误判回归**：放一个只调用已授权业务工具的 `Tool` 节点与一个只调用内置工具（如获取当前时间）的 `Tool` 节点 → 发布**成功**；把工具改成未授权业务工具或把模型改成非 Chat/不支持工具模型开启工具 → 发布被阻断且错误列表点击对应项能滚动高亮到对应字段。

---

## 8. 工程红线与实施注意事项（防踩门禁）

1. **注释卫生门禁（`CommentHygieneArchitectureTests`）**：
   - 代码注释（含测试注释）中**严禁出现**本文档编号（`PRD-38`）、Bug 编号（`BUG-` / `B-01` 若形似编号正则也避开）、章节号符号（`§ 5`）与装饰线（`// ——`、`// ===`）；
   - 本方案中的 B-01~B-12 编号只用于文档追踪与任务分派，测试名和注释一律写业务语义（如「工具节点按函数名校验授权而非授权键」）；
   - 注释行 ≤140 字符，连续 `///` ≤15 行、`//` ≤6 行，不新增 `docs/` 路径引用（文件内 `docs/` 引用 ≤2 处且只能在文件头或类型 `<summary>`）。
2. **架构与 CQRS 门禁**：
   - `modules/*` 只引用 `SharedKernel`、`Api.Contracts`、`Infrastructure.Abstractions` 与同模块 `Core`；工具目录接口 `IAiToolCatalog` 在框架 `Application` 中，因此新工具候选 Handler 必须留在宿主 `hosts/MudAdmin.Api/Ai/`，不可图方便下沉到模块 `Core/ReadModels`（模块若要读工具，用 `Api.Contracts` 已有端口或经 `MudAdmin.AI` 适配层注入）。
   - 仓储不注入 `IUnitOfWork`；本次只改只读与运行期内存对象，预计不涉新事务命令；若新增 Command 必须标 `ITransactionalCommand`。
   - 日志只用 `[LoggerMessage]` 源生成（宿主/Runner 类声明 `partial` 并内置 `private static partial class Log`），严禁 `logger.LogWarning(...)`。
   - 不 `new JsonSerializerOptions(...)`（统一 `JsonDefaults`）；不用 `DateTime.Now`/`DateTimeOffset.Now`（用 `TimeProvider`）；`long` 常量/参数命名 PascalCase（`LongArrayParam` 等）。
   - `OrchestrationPublishRule` 内引用 `IAiToolCatalog` 等集合注入时使用 `AiCapabilityResolver.SingleOrNone` 解析，保证编排模块未启用或 AI 裁剪部署时 DI 不抛「解析到多个注册」异常；发布规则为 Scoped，不捕获 Singleton 服务。
3. **前端门禁**：
   - HTTP 请求只走 `@mud/core` 的 `runtime.http`（沿用 `@/api/ai/tool/index.ts` 现有 `runtime.http.get`），禁止新建 axios 实例。
   - 共享包边界：本次所有业务选择器组件放 `frontend/admin` 内，**不要**下沉到 `packages/*` 以免触发 `@/api`、权限、跨 owner 边界检查失败；`packages/contracts` 仅在确需时改纯 TS 类型，不引任何 Vue/API 依赖。
   - `component-budgets.json` 受控根 `admin/src/views/ai/agent` 下所有新旧文件必须满足默认预算，靠拆分达标，不靠 `entries` 登记放水。
   - 禁止手改 `packages/foundation/src/core/constants/permission-codes.ts`；本方案复用 `ai:agent:query`，无需重生成权限码，跑 `pnpm check:permissions` 复核即可。

## 9. 风险与应对（R-1/R-2 已经源码定案）

- **R-1（已定案）：`AiTurnEngine.InvokeAsync` 固定走单 Agent `ExecuteNonStreamAsync`，不跑 graph 子图**。
  - 应对：`subAgentIds` 仅允许挂载非 `graph` 模式（`Config.OrchestrationMode != "graph"`）的已发布智能体——`OrchestrationPublishRule` 对 graph 目标报 `node_subagent_unavailable` 阻断，`BuildForAgentAsync` 运行期同步过滤 graph 目标，保证「发布体检与运行口径一致」，不会把 graph 资产静默降级成单 Agent 跑。
- **R-2（已定案，外层提案冒泡不成立）**：`ApprovalMiddleware` 源码只累加 `AiToolMetrics.WriteAttempt` 指标，**不产生提案**；子智能体工具函数（`SubAgentToolSource.cs:46-61`）只调 `InvokeAsync` 并入队 `AiSubAgentCallInfo`，不写 `scope.Proposals`。子智能体内部写提案发生在子轮自己的 `toolScope.Proposals`（图节点传 `SubContext.AutoRun = null` 即子轮非自动执行，写工具以提案结果文本返回给模型），外层图节点的 `PendingAction` 不受子智能体污染，`AgentNodeHandler` 的 `Resume` 分支只会重放本节点直接工具提案（`AgentNodeHandler.cs:28-46` 确认走 `ports.Tool.ConfirmAsync` 不重放 ReAct），无重复执行子智能体风险。用 `AiNodeToolsetBuilder` 测试断言 `scope.Proposals` 在构建与描述符层面不被子智能体工具预写即可。
- **风险 R-3：`paramSchema` 内嵌 JSON 较大（加 `title`/`description`/`x-ui` 后）对 `GET /ai/orchestration/components` 报文体积与快照测试的影响**。
  - 应对：该接口是低频拉取的元数据接口，增量 JSON 约几十 KB 且前端有 gzip 与内存缓存，无性能风险；注意 ContractTests 若对该接口有「黄金报文快照」测试，`contract-gate.ps1 -UpdateBaseline` 一并刷新快照并人工审查 diff。
- **回滚**：项目未发布，无线上数据兼容负担；代码按 git 分支整体回滚即可，无数据库表结构变更（`paramSchema` 是代码常量，`params` 存于智能体草稿/版本 JSON 列中，不涉 DDL 与种子 SQL 变更）。

## 10. 与需求基线/文档同步事项

- 在 `docs/需求说明-05-AI.md` 图编排相关小节补一段节点参数契约口径说明（ID 数组为字符串、Agent `toolMode` 默认 `whitelist` 且三类能力独立并集、普通工具/MCP/子智能体各自的授权与生效规则、`structuredOutput` 为 JSON Schema 对象原文）。
- 根 `AGENTS.md` 已正确列出 5 个模块（含 `AiOrchestration`），**不再修改根 `AGENTS.md`**（删除 v1.0 中已过时的模块清单任务）。

---

## 11. 实施完成记录与最终勘误（v1.2，2026-12-28）

> 本节记录按正文分阶段落地后的真实代码事实与偏差说明；若与 §4~§5 早期行文细节冲突，以本节与代码/自动化门禁为准。

### 11.1 分阶段落地概览

1. **后端契约、Schema 与编译器（第一阶段）**
   - `AiNodeComponentRegistry` 全量补齐 `title`/`description` 与 `x-ui`（15 种 widget 闭集 `AiNodeUiWidgets`、分组 `basic/sampling/io/retry`、`purpose/rows/enumLabels/visibleWhen`），ID 数组全部改为字符串 `longId`；补 `UserFillUp`/`Approval` 的 `replyTemplate` 声明与 `ReplyTemplate` 相关参数定位。
   - `AiNodeParamSchema`：`minItems`/`maxItems` 校验逻辑在现有代码中已实现（v1.0 台账 B-05 关于「完全未实现」的措辞不准确，本次清理了过时的「未实现」注释并把 `knowledgeIds.minItems: 1` 落进 Schema）；补齐 `additionalProperties` 对象 schema 逐值递归校验、`properties` 缺省时的 `additionalProperties:false` 检查、数组元素类型校验与 `format:longId` 非负整数字符串校验；`AiNodeParamIssue.Field` 与 `Path` 统一为完整子路径，编译器输出 `params.<key>` 定位（含嵌套 `retryPolicy.maxAttempts` 与数组下标）。
   - 编译器：`inputMap` 对所有节点校验（别名 `Identifier64` 且不撞 `sys/now/item/index`，上游必须是当前节点直接入边 `From` 集合，复用 `DataFromConflict`/`DataFromUnknown`）；移除伪保留根 `env`；`inputMap` 非字符串上游值拒绝而非静默忽略；保留 `sys` 8 字段与 `now` 6 字段契约。
   - 投影与模板套用：`AiWorkflowProjector`（`mcpServerIds`/`subAgentIds`/`knowledgeIds`）与 `AiAgentTemplateApplier` 统一输出字符串 ID 数组，模板未绑定知识库写 `"0"` 字符串占位；种子 `structuredOutput` 维持 JSON Schema 对象原文。
2. **后端运行链路、发布体检与工具候选接口（第二阶段）**
   - `AiNodeToolsetBuilder.BuildForAgentAsync` 按三类来源并集装配：普通工具严格遵循 `toolMode`（缺省 `whitelist`）与 `toolNames`（函数名 `name`），`allowWriteTools=false` 只剔除普通写工具（`WritesData`）而保留显式勾选的 MCP 与子智能体；MCP 按 `mcpServerIds` 与启用白名单装配；子智能体按 `subAgentIds` 过滤掉 `OrchestrationMode == "graph"` 的目标后挂载（`agent_{id}` 函数名、`agent:{id}` 授权键）。预算只统一裁剪一次，避免多趟预算截断并集。
   - `AiToolCatalog.ListVisibleAsync` 最终签名为 `(AiTurnToolsetRequest request, bool applyBudget = true, CancellationToken ct = default)`（`CancellationToken` 置末位满足 `CA1068`）；候选只读接口 `GET /ai/tool/options` 落在宿主 `AiToolController`（权限 `ai:agent:query`、带 `[OperLog]`、OpenAPI `resource` 分组），Query 定义在 `Application/Ai/AiToolQueries.cs`，Handler 在宿主 `AiToolHandlers.cs`，后端按 `mcp:`/`agent:`/`skill:` 前缀剔除后只下发普通工具（含 `name/displayName/description/source/requiresGrant/writesData`，`applyBudget: false` 不做默认 20 条截断）。
   - `OrchestrationPublishRule` 修复工具授权按函数名比对（不再拿 `toolName` 比 `toolKey` 集合）、知识库 `knowledgeIds` 含 `"0"` 的健康查询阻断、模型能力（Chat/工具支持）与知识库/模型重排/子智能体（非 graph 已发布）/MCP 资产体检；`AiNodePortAdapters`/`AiRuntimeInfoProvider`/`AiWorkflowRunner` 透出模板渲染未解析告警而非静默吞掉。
   - 契约基线：`openapi.baseline.json` 与 `permissions.baseline.json` 已随新端点与接口字段同步（纯增量），ContractTests 复核通过。
3. **前端元数据解析与参数面板重构（第三阶段）**
   - 新增 `admin/src/api/ai/tool` 的 `getAiToolOptions` 与 `AiToolOptionItem` 模型；重写 `composables/workflow-param-schema.ts`，导出 `WorkflowParamMeta`（含 `title/description/widget/group/purpose/rows/defaultValue/enumLabels/itemEnumOptions/arrayItemKind/itemType/minimum/maximum/maxLength/maxItems/visibleWhen/raw`）、`workflowParamDefaults`（供 `visibleWhen` 用 Schema `default` 补齐比较，如 `toolMode` 缺省按 `whitelist`）与 `isParamVisible`。
   - 新目录 `edit/orchestration/params/`：所有控件统一接收 `meta` + `params`（可选 `nodeId/nodes/edges/variables`）并只发出 `update:modelValue`（值为 `undefined` 时 `workflow-param-form` 在副本上 `delete` 对应键，不污染原 `params` 对象）；`param-field-renderer.vue` 用静态 `WIDGET_COMPONENTS` 映射 + `<component :is>` 分发，未识别的 widget 回退 `param-primitive-field`（未知控件仍按原类型可编辑）。
   - 变量插入器（`param-variable-options.ts` + `param-template-input.vue`）输出别名 `{{alias.content}}`（首组）、拓扑祖先节点输出字段、全局裸变量 `{{varName}}`、`sys.*` 8 字段与 `now.*`（仅 `Loop`/`Parallel` 的 `parentId` 链内追加 `item/index`），纯函数零中文字面量（分组名走 i18n key）；`inputMap` 编辑器上游候选严格取 `edges.filter(e => e.to === nodeId)` 的直连来源；`assignments` 编辑器全程回写 `{name,type,valueTemplate}` 对象数组；`structuredOutput` 用 `json-schema-editor` 开关与 JSON 对象校验；`knowledge-select` 复用弹窗选择器 `SelectorField`（`createKnowledgeSelectorSource`）；`model-select` 复用 `ModelSelect`（`source="system"`、`v-model:value`、保留不可用已选值）；`tool-select` 用 `/ai/tool/options` 单飞缓存加载并标注写工具与失效工具项。
   - 面板按 `basic`（默认展开）、`sampling`、`io`、`retry` 分组渲染（`Collapse` 折叠未激活面板懒挂载）；节点检查器 `nodeIssues` 支持点击按 `/^params\.([^.\[]+)/` 提取顶层参数键，调用 `WorkflowParamForm.focusParam(key)` 自动展开目标分组、滚动定位并高亮 1.5s；移除旧 `AgentWorkflowParams.vue`。画布节点副标题读取 `node.params.modelKey`，`setNodeParams` 后响应式同步更新。
   - 中英文 `pages/ai/agent.json` 各新增约 60 个词条（总数对齐 506 键），权限码基线与权限码生成物未变。

### 11.2 本地门禁复核结果

- 后端（本机无 pwsh，按 Fast 口径手工 `dotnet` `-f net10.0`）：解决方案全量构建 0 错误；9 个测试工程（IntegrationTests 限 `Category=Component`）全部 `exit=0`，合计 **7333 通过、13 跳过、0 失败**（其中 `UnitTests` 3567/跳过 7、`ContractTests` 183、`ArchTests` 317、`IntegrationTests` 696/跳过 1、`AiOrchestration.Tests` 283）。
- 前端：本次改动文件 Prettier / ESLint / Stylelint 与 `admin` `vue-tsc` 全部通过；`check:i18n`、`check:i18n-namespaces`、`check:boundaries`、`check:duplicates`、`check:permissions`、`check:api-drift`、`check:secrets`、`check:dict-registry` 与门禁脚本自测（`node --test scripts/check-*.test.mjs` 74 项）全绿；`admin` 全量单测 **204 个文件 1316 用例全部通过**（注意必须保持默认文件隔离，勿加 `--isolate=false` 导致跨文件 mock 污染）。
- 既有基线告警说明：HEAD 上 `ai-knowledge` 的既有提交（与本方案无关、本次未修改）已触发 `check:component-budgets`（`workspace/documents-panel.vue`、`library/index.vue`）与 `check:dict-hardcode`（`chunk-pipeline-modal.vue` 的 `presetOptions`）失败；遵循「不顺手改无关模块扩大 diff」原则未在本次改动中处理，单独记录留待知识库工作流负责方收敛。

### 11.3 手工验收待办（需真实运行环境）

§7.2 列出的端到端人工验收（真实模型对话触发子智能体/MCP 工具、发布体检与试运行闭环、画布点击问题跳转等）依赖本地启动 Api + 模型/MCP/知识库环境，代码与自动化测试已就绪，建议部署联调环境时按 §7.2 清单逐项走查。

### 11.4 复核修复记录（2026-12-28）

- 发布体检 `OrchestrationPublishRule` 的推理能力位校验原先仅覆盖 LLM，Agent 节点已声明 `reasoningEffort`/`reasoningOutput` 并在运行期消费，现统一按 `ReasoningField` 校验模型 `SupportsReasoning`。
- `AiNodeComponentRegistry` 为 `Agent.toolMode` 补齐中文 `x-ui.enumLabels`；前端单选枚举未落库时回显 Schema `default`（`toolMode` 缺省显示 `whitelist` / 指定工具），不再出现空白单选。
- 重试策略编辑器清空 `retryOn` 时移除键而不是写入空数组，避免与编译期「非空数组」校验冲突；`type`/`retryOn` 下拉补齐 `show-search`。
- 变量插入下拉改为受控空值并在插入后复位，连续插入同一变量不再丢失；工具多选在候选加载完成后提供「一键清理失效引用」，仅清理确认不在候选集的已选工具，保留有效项。
- 「需求说明-05-AI」FR-15.8 补充 `all` 受 `allowWriteTools` 约束的表述；上述行为均有后端与前端单测覆盖。
