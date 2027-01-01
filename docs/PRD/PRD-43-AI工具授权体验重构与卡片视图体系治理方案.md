# PRD-43 AI 工具授权体验重构与卡片视图体系治理方案

| 项    | 内容                                                                                                                                    |
| ---- | ------------------------------------------------------------------------------------------------------------------------------------- |
| 文档编号 | PRD-43                                                                                                                                |
| 编制日期 | 2027-01-01                                                                                                                            |
| 文档状态 | 待评审（已完成代码与门禁事实核对，可直接进入实施）                                                                                                             |
| 文档类型 | 缺陷修复 + 产品交互重构 + 共享卡片基座治理                                                                                                              |
| 需求归属 | `docs/需求说明-05-AI.md` FR-6.1～FR-6.17；修订 `FR-6.16`，新增 `FR-6.18`～`FR-6.21`                                                               |
| 关联方案 | PRD-41（AI 工具生态与运行态治理）；PRD-40（事务命令清单治理口径来源）                                                                                            |
| 核心范围 | 后端工具目录/授权契约与角色目录端口、`AiToolController`；前端 `views/ai/tool` 全量重构；`@mud/ui` 的 `EntityCard`、`CardViewPanel`、`useDualViewList` 及全部消费方一步到位迁移 |
| 实施原则 | 项目未发布、无存量数据兼容包袱：契约、组件 Props、组合式函数签名一次性改到位并删除旧实现，不留双轨兼容分支；代码与门禁事实优先于文档                                                                 |

***

## 0. 多维方案评审结论（审查后回写）

- 评审时间：2027-01-01。
- 核对范围：`AiTool*` 相关契约/端口/仓储/宿主 Handler、事务管道与清单测试、`@mud/ui` 卡片三件套、`views/ai/tool` 与全部卡片消费方、前端门禁脚本与契约基线。
- 结论：**问题真实、方案成立、可一步到位落地**。评审发现 7 处事实或迁移清单遗漏，已回写正文（§4.5、§6.6、§8），实施必须按修订后的清单执行。

### 0.1 产品经理视角

- **问题真实性**：逐项核实成立。来源下拉仅 3 项且「类型」混用（`tool-search.vue:13-33`）；内置卡双「内置」标签 + 置灰授权按钮（`ai-tool-card.vue:24-25,40-49`）；角色 200 截断（`AiToolHandlers.cs:55-62` 的 `RolePageSize`）；错误 toast 与空态共用「暂无工具」（`index.vue:91`）；双视图页码/勾选分裂与切回卡片重取（`use-dual-view-list.ts:177-226`）。
- **业务闭环**：看懂与风控 → 配置准入（单工具/多工具/按角色）→ 排查不一致（失效授权清理、生效链路说明）三段完整，覆盖运维日常治理。
- **最优解判断**：工具目录量级为百级，`listAll` 本地缓存是最优解，避免为本地已全量数据引入服务端分页；批量授权采用增量差集而非覆盖式，避免抹平多工具原有角色差异；「仅超级管理员」显式选项消除空集合歧义。
- **评审补充（已回写 §6.6、§8）**：
  1. **遗漏消费方**：`frontend/admin/src/views/ai/agent/composables/use-agent-options.ts:229-235` 读取 `getAiToolList()` 返回的 `item.roleIds` 计算 `granted` 与 `grantedSkillToolKeys`。删除 `roleIds` 后必须改为 `roleGrants.some((g) => g.state === 'enabled')`，并同步 `agent/__tests__/agent-edit-page.test.ts:1224-1310` 夹具。
  2. **文案口径**：失效授权不计入有效角色数，且卡片同时呈现「已授权 N 个角色」与「含失效授权」，两者不能互相覆盖。
  3. **批量配置边界**：按角色模式仅列出 `requiresGrant=true` 工具；单工具「仅超级管理员」由既有 `PUT /ai/tool/grant` 提交空集合承载，批量页不重复提供覆盖语义。

### 0.2 系统架构师视角

- **事务模型勘误属实**：`TransactionPipelineBehavior` 以 `ICommand` 默认开启事务、`INonTransactionalCommand` 退出；`ITransactionalCommand` 已不存在且被 `CommandTransactionInventoryTests` 显式禁止残留；根 `AGENTS.md:88` 与 `backend/AGENTS.md:52,92` 确为过期文档。
- **分层与端口**：`ISystemDirectory` 扩展留在 `Api.Contracts`、`RoleDirectory` 在 `Persistence.FreeSql`；`ApplyAiToolGrantDeltaCommand` 契约在 `Application`、Handler 在 Web 宿主（依赖 `IAiToolCatalog` 裁决）；`AiToolGrantRepository` 不注入 `IUnitOfWork`，事务交给管道，符合 `TransactionArchitectureTests`。
- **评审补充（已回写 §8）**：
  1. **接口实现破坏范围**：新增 `ISystemDirectory.ListEnabledRolesAsync` 需同步手工实现类 `backend/tests/MudAdmin.Modules.Workflow.Tests/Persistence/FlowInstanceQuerySqliteTests.cs` 的 `FakeDirectory`；`IAiToolGrantProvider.ApplyDeltasAsync` 需同步 `AiToolTestBootstrap.cs` 的 `StubToolGrantProvider` 与 `UnitTests/AI/Chat/AiTests.cs` 的 `EmptyToolGrantProvider`。
  2. **Handler 构造参数破坏范围**：`SaveAiToolGrantCommandHandler` 增加 `ISystemDirectory` 后，`AiToolCatalogTests.cs` 中 4 处直接 `new SaveAiToolGrantCommandHandler(...)` 必须注入目录桩。
  3. **契约基线影响面**：`openapi.baseline.json` 有 `AiToolItem`/`AiToolListResult`/`AiToolRoleOption` 记录；`golden-payloads.json` 无 `/ai/tool` 条目（已核对）。更新基线后须人工审查 diff 仅为预期字段变更。
  4. **来源归类校验**：现存全部来源键落在 8 类内（`builtin:`/`business:`/`mcp:`/`agent:`/`skill:`/`retrieval:`/`web:`/`sql:query`/`sandbox:`；工作流、调度、文档、记忆、远程文件均使用 `AiToolKeys.Business`）；`Resolve` 对未知前缀抛异常须由真实目录遍历测试兜底。
  5. **FreeSql 翻译安全**：仓储差集删除前把 `toRemove` 物化为 `long[]` 再进表达式，避免 `IReadOnlyCollection.Contains` 翻译差异。
  6. **`long` 字符串入参**：`LongToStringConverter.ReadLong` 已显式支持 `JsonTokenType.String`（`LongToStringConverter.cs:38-41`），全局注册于 `MudAdminJsonOptions.Apply`，无需新转换器，补契约用例即可。
  7. **前端边界**：`@mud/ui` 禁止引用 `@/api` 与 `pages.ai.tool.*`；`CardActions` 只复用 `pages.common.*` / `component.*`（`core` 命名空间）；新增通用文案同步补 `zh-CN` / `en-US` 的 `pages/common.json` 与 `component.json`。

### 0.3 高级程序员视角（重复与冗余）

1. **删除清单显式化**：`tool-search.vue`、`tool-grant-modal.vue`、`ai-tool-card.vue`、`data.tsx`（过滤纯函数迁至 `tool-filter.ts` 后）删除；`admin/src/views/document/list/` 下的 `document-card-actions.vue`、`use-toolbar-overflow.ts` 及 `__tests__/document-card-actions.test.ts` 删除（仅 `DocumentCardGrid.vue` 引用，已核实）；`entity-card/types.ts` 与 `EntityCardTone` 导出删除。
2. **路径勘误**：`document-card-actions.vue`、`use-toolbar-overflow.ts` 位于 `frontend/admin/src/views/document/list/`，不在 `components/` 子目录；`DocumentCardGrid.vue` 使用自定义 `Card` 而非 `EntityCard`，其迁移只涉及 `CardViewPanel`、`CardActions`、`TagOverflowGroup`。
3. **避免重复实现**：共享包已有 `useTableSelection` 处理 vxe 勾选同步，`useDualViewList` 的 `selectedKeys` 只做跨视图统一游标，不重复实现 reserve 逻辑；动作按钮统一收敛到 `CardActions` 一种渲染实现（不再保留文档私有 Popconfirm 分支）。
4. **旧签名不保留兼容分支**：删除 `useDualViewList` 的 `paged`/`cardPage`/`cardLoading`/`previousPage`/`nextPage`/`totalPages`；7 个消费方（model、agent、skill、prompt、auto-task、tool、document）一次改完。
5. **分类/效果单一来源**：后端 `AiToolCategories`、`AiToolEffectKinds` 为唯一权威，前端不得再按 `toolKey.startsWith` 或中文 `source` 猜测图标、颜色与文案。

### 0.4 质量保障视角

- 原 §8 测试设计可落地，已补以下关键项：
  1. 前端页测沿用既有 `vxe-grid-stub` / `vben-modal-stub` 模式，不依赖真实布局测量；320px 宽度溢出以 `CardActions` 平铺数量上限断言结构，不做真实像素测量。
  2. 角色搜索补齐**竞态用例**（后发请求先返回时丢弃早到响应）与分页去重用例。
  3. `useDualViewList` 本地模式以 `listAll` 调用次数恒为 1 作为核心断言，并覆盖表格勾选回填与快照保留。
  4. 后端补齐测试替身更新（见 §0.2.1、§0.2.2），保留差集幂等、重复行自愈、事务真实回滚三类 SQLite 用例。
  5. 门禁要求不变：后端 `./tools/gate.ps1` 全绿；前端 `pnpm lint && pnpm typecheck && pnpm test:unit` 全绿，更新共享包后追加 `pnpm gate`（先注入 HTTPS `VITE_API_BASE_URL`）；OpenAPI 基线重写后必跑 `pnpm check:api-drift`。若环境无法执行某项门禁，须在交付说明中逐项列明未执行项与原因。

***

## 1. 审查勘误与事实基线（实施前必读）

### 1.1 关于「授权保存事务」结论的勘误

初版口头审查曾将 `SaveAiToolGrantCommand` 未声明 `ITransactionalCommand` 判定为「先删后插未开启事务」的 P0 缺陷。**复核当前代码与事务清单后撤回该结论，严禁按错误前提给代码添加已废弃的接口标记**：

- 当前事务模型为 **`ICommand` 默认开启事务、仅实现 `INonTransactionalCommand` 的命令退出事务**：
  - `backend/framework/MudAdmin.Application/Behaviors/TransactionPipelineBehavior.cs:12-14,22-23,61-64`：判定条件为泛型消息实现 `ICommand<>` 且未实现 `INonTransactionalCommand`；第 33-58 行执行 `BeginAsync` → `next` → `CommitAsync` / `RollbackAsync`。
  - 管道注册顺序为补偿在外、事务在内：`backend/framework/MudAdmin.Application/ApplicationExtensions.cs:88-90`（先注册 `CompensationBehavior`，后注册 `TransactionPipelineBehavior`）。
  - **`ITransactionalCommand` 类型在当前代码库中已彻底删除**：全部 `.cs` 源码中已无该接口声明，`backend/tests/MudAdmin.ArchTests/Persistence/CommandTransactionInventoryTests.cs:15,156` 甚至专门断言「旧 `ITransactionalCommand` 类型不得残留」。现存标记接口只有 `INonTransactionalCommand`（`backend/framework/MudAdmin.Api.Contracts/Commands/INonTransactionalCommand.cs:4-8`）。
  - `backend/tests/MudAdmin.ArchTests/CommandTransactionInventory.json:161-165` 将 `MudAdmin.Application.AI.SaveAiToolGrantCommand` 登记为 `Category: "Transactional"`；`CommandTransactionInventoryTests` 校验全部 `ICommand<T>` 均在清单中、非 `Transactional` 条目与 `INonTransactionalCommand` 实现集合精确相等（同文件 10-16 行）。
  - `AiToolGrantRepository` 自身注释亦明确「只做 SQL，不自行开启事务，由调用方写命令的默认事务管道保证删除 + 插入原子」（`backend/framework/MudAdmin.Persistence.FreeSql/Persistence/Repositories/AI/AiToolGrantRepository.cs:8-11,38-55`）。其 `ReplaceAsync` 的删除与插入在命令默认事务内执行，不存在非原子缺陷。
- **真实的文档缺陷（P2）**：根 `AGENTS.md:88` 与 `backend/AGENTS.md:52,92` 仍要求实现一个**已被架构测试明令禁止、且代码库中不存在**的 `ITransactionalCommand`，属于严重文档漂移。本方案要求在实施同次改动中修正这两处文档（见 §6.4），不新建事务接口、不改事务行为。
- **本方案新命令的事务要求**：新增批量差集命令契约声明 `: ICommand<AiToolGrantDeltaResult>`（不实现 `INonTransactionalCommand`，即享受默认事务），并在 `CommandTransactionInventory.json` 的 `"Commands"` 数组中按字母序插入一条 `"Category": "Transactional"` 的对象项；否则 `CommandTransactionInventoryTests` 会红灯。
- **UoW 并发硬约束**：`FreeSqlUnitOfWork` 显式拦截同一作用域 Unit of Work 上的并发访问并抛出 `ConcurrentUowUsageException`（`FreeSqlUnitOfWork.cs:52-56`）。因此批量授权 Handler 与仓储内部**禁止 `Task.WhenAll` 并发执行写库**，必须在同一事务内**串行 `await`** 执行差集 SQL。

### 1.2 现有架构可直接复用的能力（避免重复造轮子）

| 能力             | 现状证据                                                                                                                                                                                                                        | 本方案复用方式                                                                                                                     |
| -------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------- |
| 工具来源稳定 Key     | `IAiToolSource.Key` 已覆盖 `builtin/business/workflow/scheduling/document/memory/remote-file/web-search/sql-query/graph/retrieval/skill/skill_resource/sub-agent/sandbox/mcp` 等 16 个来源键；`AiToolKeys.cs:9-38` 定义全部 `toolKey` 前缀 | 对外聚合为 8 个用户可理解的来源大类 `categoryCode`，由后端按 `AiToolKeys` 前缀统一解析，前端不再用中文标签或前缀字符串自行猜测                                             |
| MCP 服务维度信息     | `AiMcpServerTools(string ServerId, string ServerName, ...)`（`McpClientToolSource.cs:18`）已按服务分组返回；`McpToolSource.cs:31-36` 构造工具项时只把 `group.ServerId` 传给 `AiToolDescriptors.Mcp`（第 34 行） | 在 `AiToolDescriptor` 增加可选 `init` 属性承载来源分组 ID/名称，由 `McpToolSource` 写入 `group.ServerId`/`group.ServerName`，前端按 MCP 服务分组聚合工具卡 |
| 角色名称与启用状态查询    | `ISystemDirectory` 已有 `GetEnabledRoleIdsAsync(ids)`（`ISystemDirectory.cs:76-78`，注释明确「供跨模块写入前校验」）与 `GetRoleNamesAsync(ids)`（同文件 80-82 行）；`RoleDirectory.cs:40` 已实现 `Status == SystemConstants.Normal` 过滤 | 写前角色有效性校验直接注入 `ISystemDirectory`（宿主 `AiToolHandlers.cs:53` 的读 Handler 已注入该端口，Application 也有 `AiQuotaAssignmentCommands.cs:3` 引用先例，分层允许）；列表返回角色三态避免 `#id` |
| 分页标准契约         | `PageResult<T>` / `PageResult.Build`（`MudAdmin.SharedKernel.Domain`，序列化字段 `rows`/`total`，`PageResult.cs:7-24`）；`long` 出参按字符串下发（`model.d.ts:21` 注释），前端以 `ID` 字符串接收 | 角色搜索端点用显式 `pageNum` / `pageSize` 参数（参照 `AiSessionController.cs:32` 既有写法，避免 `PageQuery`「默认查全部」语义），返回 `R<PageResult<AiToolRoleOption>>` |
| OpenAPI 分组与权限  | `OpenApiGroupExtensions.cs:23-24` 已将 `"/ai"` 前缀配置进 `resource` 组；现有权限码 `ai:tool:list`、`ai:tool:edit` 已在权限基线内 | 新端点挂 `/ai/tool/*` 自动落 `resource` 组；复用既有权限码，**不新增权限码、不改 `permissions.baseline.json`、无需重跑 `gen:permissions`** |
| 共享动作按钮与图标/i18n | `@mud/ui` 已有 `ActionButton`（`ui/business/action-button`）、`ActionConfirmConfig`；`@vueuse/core` 已是 `@mud/ui` 依赖；`pages/common.json` 已有 `more/viewCard/previousPage/nextPage`，`component.json` 已有 `retry`                      | 新卡片动作组件直接组合 `ActionButton` 与 antdv `Dropdown/Modal.confirm`，复用既有包依赖与 `core` 命名空间通用词条，不改 `package.json` `exports` 映射         |

### 1.3 全量本地分页的事实模式（架构降耗关键）

核对发现多个使用 `useDualViewList` 的页面，其数据源本身就是**一次拉全量、再在前端 `.slice` 分页**：

- 技能页：`skill/index.vue:92-99` 调 `getAiSkillList()` 拉全量，本地 `filterSkills` 后 `rows.slice(start, start + size)`，但 `paged: true` 让每次翻页、切页大小、切回卡片都重新请求一次全量接口。
- 自动任务页：`auto-task/index.vue:148-153` 同样调 `fetchTasks` 拿全量数组后再 `slice`。
- 工具授权页：`tool/index.vue:43-50,83-89` `getAiToolList()` 全量返回后内存过滤，卡片却 `paged: false` 一次铺满所有卡片。

本方案在 `useDualViewList` 中正式支持**本地全量缓存模式**（通过显式 `listAll` 选项开启）：首次进入或手动刷新只拉一次全量并缓存于 composable，之后**搜索、筛选、排序、翻页、切换卡片/列表全部在内存中完成，零网络请求**。

***

## 2. 产品定位、目标用户与成功指标

### 2.1 产品定位

「工具授权」不是工具商店橱窗，而是 **AI 能力准入治理台**。管理员在此完成三件事：

1. **看懂与风控**：这是什么工具、属于哪类来源、有什么副作用（只读/写提案/代码执行/外部服务）、现在哪些有效角色能用。
2. **配置准入**：按工具调整可见角色（单工具精细调整或多工具增量批量授权），或按角色一次勾选其可用工具集。
3. **排查不一致**：理解「角色授权只是生效链路一环」，定位「授权了但对话不可用」或「未配置/停用/已删除角色残留授权」等治理问题。

### 2.2 目标与非目标

**目标（In Scope）**

- 修复 `views/ai/tool` 的筛选逻辑、标签重复、错误态误报、角色 200 截断与孤儿角色显示等问题。
- 建立按工具（卡片/列表双视图）与按角色批量配置双工作模式，提供基于差集的原子批量授权。
- 一步到位重构 `@mud/ui` 卡片三件套（`EntityCard`、`CardViewPanel`、`useDualViewList`），并迁移全部既有消费方。
- 修正 `FR-6.16`、新增 `FR-6.18`～`FR-6.21`，同步修正事务规则文档漂移。

**非目标（Non-Goals，本方案严禁顺手扩张）**

- 不修改运行期工具装配算法、来源优先级、`MaxToolsPerTurn` 预算、ask 模式写过滤、自动任务白名单或超管旁路规则（`AiToolCatalog.cs:251-318` 保持不动）。
- 不修改 `sys_ai_tool_authorization` 表结构、不新增 SQL DDL、不引入新的权限码或菜单种子（避免 `InstallSeedValidator` 与权限基线变更）。
- 不把 `WritesData`（运行期并发串行门/ask 剔除口径）直接当作 UI「写数据」风险标签（原因见 §4.2）。
- 不在本页做工具在线试跑、对话调试或完整 MCP 服务运维（通过跳转既有 MCP/智能体页面承接）。
- 不推翻 vxe-table `proxyConfig` 体系：保留 vxe 代理与排序/勾选机制，仅由共享组合式函数统一状态桥接。

### 2.3 可证伪成功指标

| 指标        | 当前基线                                                                  | 目标值与验证方式                                                        |
| --------- | --------------------------------------------------------------------- | --------------------------------------------------------------- |
| 来源筛选覆盖率   | 下拉仅 `内置/业务/MCP` 3 项，`agent/skill/retrieval/web/sql/sandbox` 工具无法按来源筛出 | 8 个来源大类 100% 可筛；单元测试构造覆盖全部 8 类 `categoryCode` 的数据逐项断言           |
| 内置卡重复与死入口 | 双「内置」标签 + 置灰「配置授权」按钮                                                  | 内置卡 0 个重复标签、0 个授权操作按钮（组件渲染测试断言 DOM 不存在）                         |
| 角色规模上限    | 仅前 200 个角色可选，超出显示 `#id`；删除/停用角色仍计入角色数                                 | 角色选择支持服务端搜索分页，无 200 上限；授权角色名称解析覆盖全部已授权 ID；停用/已删除角色单独标识且不计入有效角色数 |
| 批量配置操作数   | 给 1 个角色配 10 个工具需 10 次开弹窗 + 10 次保存 + 10 次整页刷新                          | 按角色模式 0 次弹窗、1 次批量保存、1 次静默对账请求                                   |
| 视图切换副作用   | 切回卡片强制重拉接口、页码与勾选状态分裂                                                  | `local` 模式切换卡片/列表请求增量为 0；页码、页大小、筛选、选中项保持一致                      |
| 加载失败可辨识度  | 请求失败 toast 提示「暂无工具」                                                   | 错误态有独立文案与「重试」按钮；首次失败与筛选无结果在 DOM 上有不同测试标识                        |
| 卡片窄宽溢出    | 智能体卡 6 按钮、自动任务卡 5 按钮不换行直接挤压                                           | 320px 卡宽下动作区 0 横向溢出，超出平铺上限的动作 100% 收进「更多」菜单且功能可达                |

***

## 3. 缺陷修复清单（后端与前端事实缺陷）

| 编号     | 优先级 | 缺陷与取证                                                                                                                                                                                                                                                                                                                                                                   | 根因                                                                       | 修复落点                                                                                                                                         |
| ------ | --- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------ | -------------------------------------------------------------------------------------------------------------------------------------------- |
| BUG-01 | P0  | 来源下拉仅 `builtin/business/mcp` 三项，「类型」下拉却是 `需授权/内置`；`来源=业务 + 类型=内置` 必为空集；`agent:/skill:/retrieval:/web:/sql:/sandbox:` 工具无法按来源过滤，且统一兜底成青色标签与扳手图标。证据：`tool-search.vue:13-33`、`data.tsx:6-25,28-52`；后端 8 类 `Source` 见 `AiToolDescriptors.cs:12-55`                                                                                                                          | 把静态 `requiresGrant` 当用户心智中的「类型」，并用 `toolKey.startsWith` 代替结构化来源枚举；来源覆盖不全 | 契约下发 `categoryCode`（§4.2）；前端改互斥「授权状态」筛选（§5.2）；图标与颜色映射按 `categoryCode` 穷尽映射，禁止依赖中文 `source`                                                   |
| BUG-02 | P1  | 内置卡左上显示两个「内置」标签，表格「来源」与「类型」列同样重复；内置卡底部署灰「配置授权」；装饰光晕 amber/emerald 与标签 cyan/blue/orange 两套颜色语义冲突。证据：`ai-tool-card.vue:24-25,40-49,64-72`、`index.vue:152-169`、`data.tsx:99-116`                                                                                                                                                                                           | `source` 与 `requiresGrant ? 需授权 : 内置` 信息重叠；按钮采用 disabled 占位而非条件隐藏        | 卡片/表格只渲染一个授权状态；内置卡直接不渲染授权按钮；删除装饰光晕（§5.3）                                                                                                     |
| BUG-03 | P1  | 第 201 个及之后的角色在下拉中选不到，已授权超出前 200 的角色显示为 `#id`；后端保存只过滤 `roleId > 0` 不校验角色是否存在/启用（`AiToolCommands.cs:55-66`），角色删除后 `sys_ai_tool_authorization` 残留孤儿记录（全仓库 `Delete<SysAiToolGrant>` 仅 `ReplaceAsync` 调用），孤儿角色仍被计入 `roleIds` 数量。证据：`AiToolHandlers.cs:55-62,77-79`、`data.tsx:68-73`                                                                                          | `RolePageSize=200` 写死首页全量映射；缺少写前有效性校验与已授权角色批量名称解析；未区分有效角色与失效角色授权         | 列表返回 `roleGrants`（含 `enabled/disabled/missing` 状态）；角色选择改服务端搜索分页接口 `/ai/tool/roles`；单工具保存与批量增量 add 均接入 `GetEnabledRoleIdsAsync` 校验（§4.3、§4.4） |
| BUG-04 | P1  | 加载失败时 `onError` toast 使用 `pages.ai.tool.empty`（「暂无工具」）；`useDualViewList` 捕获异常仅保留旧 `cardRows`，首屏失败时页面直接显示「暂无工具」空态。证据：`tool/index.vue:91`、`use-dual-view-list.ts:177-189`                                                                                                                                                                                                 | 缺少显式 `status/error` 状态机，错误与空数据共用一个 `emptyText`                           | `useDualViewList` 与 `CardViewPanel` 内建 `idle/loading/success/empty/error` 状态与重试事件（§6.1、§6.2）；新增 `loadFailed` 词条                              |
| BUG-05 | P1  | 双视图分页/筛选/勾选分裂：composable `cardPage.pageSize` 默认 12（`use-dual-view-list.ts:89-90`），表格全局默认 10（`pager-defaults.ts:26`），页码独立；切回卡片强制 `loadCards` 重取（218-226 行）；`v-model="viewMode"` 先改 ref 再触发 `watch`，`v-if` 已销毁表格导致无法读取表格页码；skill/prompt 切卡片直接清空 `checkedRows`（`skill/index.vue:122-126`、`prompt/index.vue:144-148`）。工具页未传 `persistKey`，每次进页面强制回卡片（`tool/index.vue:77-99`） | 两套状态各自为政；状态快照发生在 DOM 卸载之后；卡片与表格各自实现筛选和选择                                 | 重构 `useDualViewList` 提供受控 `setViewMode(next)`（先快照后切换）与 `listAll` 本地缓存模式（§6.3）；工具页配置 `persistKey: 'ai-tool'`（沿用既有 `mud:view-mode:` 前缀，`use-dual-view-list.ts:92-93`，首次默认卡片，记忆用户上次选择）                      |
| BUG-06 | P1  | 表格「工具标识」列定义 `field: 'toolKey'`，插槽却渲染 `row.name`（`data.tsx:85-91`、`index.vue:146-148`）；弹窗同时出现字面极相近的「工具标识：name」与「授权标识：toolKey」（`tool-grant-modal.vue:65-73`、`tool.json:22-23`）                                                                                                                                                                                            | 列字段元数据与展示值不一致；`toolKey` 命名用了与 `name` 近似的「授权标识」                           | 表格列改 `field: 'name'`；`toolKey` 统一改称「授权键」并仅在详情抽屉/二级信息中展示；`name` 旁提供复制按钮（§5.1、§5.3）                                                            |
| BUG-07 | P1  | 单工具覆盖式弹窗需逐个开关，保存空集合即清空全部角色，无变更 diff 与防误清提示；`grantHint` 只写「业务与 MCP」漏掉其他 5 类需授权工具（`tool-grant-modal.vue:40-53,74-85`、`tool.json:24`）                                                                                                                                                                                                                                      | 只有覆盖写单端点，缺少角色维度视角与变更预览                                                   | 详情与授权抽屉展示变更 diff 与明确「仅超级管理员」选项；新增按角色批量配置与多工具增量授权（§4.4、§5.4～§5.6）                                                                             |
| BUG-08 | P1  | 「可见范围」写「所有登录用户」，但工具实际可用受模型能力、智能体发布快照、单轮工具预算及数据/业务权限共同约束（`需求说明-05-AI.md:268-271`、`AiToolCatalog.cs:251-281,307-318`）；卡片也不展示副作用/能力标签                                                                                                                                                                                                                                      | 把「用户角色授权维度」误标为「全局可见范围」；DTO 缺少面向展示的效果元数据                                  | 文案改为「授权策略 / 角色授权范围」，tooltip 明确生效前提；契约下发 `effectKind` 并克制渲染（§4.2、§5.3）                                                                        |
| BUG-09 | P1  | 卡片共享基座规模化失控：`EntityCard` 固定五段堆叠、标签在标题之上、双光晕装饰、meta 左列死写 `64px` 且不吸底、操作区 `flex` 不换行（`entity-card.vue:80-149`）导致智能体 6 按钮、自动任务 5 按钮溢出；文档卡全量渲染所有标签撑高整行（`DocumentCardGrid.vue:115-147`）；`CardViewPanel` 手写上一页/下一页分页器且无总数/页大小/错误态（`card-view-panel.vue:60-95`）；文档单独维护 `use-toolbar-overflow.ts`（硬编码 `gap=8`、`moreWidth=96`，`use-toolbar-overflow.ts:7-55`）                    | 基座把展示模板写死但把动作布局留给业务，缺少标签/动作上限与分页/状态基础设施                                  | 共享 `EntityCard` / `CardActions` / `CardViewPanel` 重构并全量迁移消费方（§6.1～§6.4、§6.6）                                                                 |
| BUG-10 | P2  | 根 `AGENTS.md:88` 与 `backend/AGENTS.md:52,92` 事务规则文档与当前 `TransactionPipelineBehavior`、事务清单测试不一致，误导开发者（包括导致本次初版口头审查误判）                                                                                                                                                                                                                                                    | 事务模型改为默认开启后未同步文档                                                         | 按 §6.4 修正文档表述，与代码及 `CommandTransactionInventoryTests` 对齐                                                                                     |

***

## 4. 后端与契约架构方案

### 4.1 总体原则与改动边界

- **查询 Handler 落位**：新增 `GetAiToolRoleOptionsQuery` record 放入 `backend/framework/MudAdmin.Application/AI/AiToolQueries.cs`（仅 `IQuery` 契约，不违反 Application 禁放 `IQueryHandler` 规则）；其 Handler 与既有 `GetAiToolListQueryHandler` 一样放在 `backend/hosts/MudAdmin.Api/AI/AiToolHandlers.cs`（命名空间 `MudAdmin.Api.AI`），沿用宿主组合根对 `MudAdmin.Api` 程序集 MediatR Handler 的既有扫描注册，无需改组合根代码。
- **命令契约与 Handler 分层落位（严格对齐现状）**：现有 `SaveAiToolGrantCommand` 契约放在 `backend/framework/MudAdmin.Application/AI/AiToolCommands.cs`（该文件仅 15 行纯契约，不含 Handler），而 `SaveAiToolGrantCommandHandler` 与 `GetAiToolListQueryHandler` 都放在 `backend/hosts/MudAdmin.Api/AI/AiToolHandlers.cs`（命名空间 `MudAdmin.Api.AI`，见该文件 10-14、46-53 行注释：「工具是否存在/是否需授权由 Web 宿主装配的运行时目录裁决，执行端不引入管理工具目录」）。
  - 因此新增批量差集命令**契约** `ApplyAiToolGrantDeltaCommand` 放 `Application/AI/AiToolCommands.cs`（命名空间 `MudAdmin.Application.AI`），其 **Handler `ApplyAiToolGrantDeltaCommandHandler` 放宿主 `AiToolHandlers.cs`**。切勿把依赖 `IAiToolCatalog` 运行时目录裁决的 Handler 塞进 `MudAdmin.Application` 程序集。
- **目录查询零 FreeSql 裸用**：角色搜索在 `RoleDirectory`（`Persistence.FreeSql`）实现，经 `ISystemDirectory` 端口暴露；`MudAdmin.Api` Handler 只调用 `ISystemDirectory` 与 `IAiToolCatalog`，不直接拼 SQL。
- **持久化不越权**：`AiToolGrantRepository` 只实现 `IAiToolGrantProvider` 扩展方法，不注入 `IUnitOfWork`（满足 `TransactionArchitectureTests`），只使用现有 `IFreeSql`/`UnitOfWork` 管道上下文；事务边界完全交给 Mediator 事务管道，不在仓储内手动 `BeginTransaction` 或 `IAdo.Transaction(Action)` 包裹异步代码。
- **权限与 OpenAPI**：
  - 新端点复用 `ai:tool:list` 与 `ai:tool:edit`，`permissions.baseline.json` 不变。
  - `AiToolController` 保持类级 `[OperLog("AI 工具")]`（注意现有标签文案中间有空格，见 `AiToolController.cs:19`）、`[Authorize]`、显式 `R<T>` 返回（用 `R.Ok(...)` 工厂，见同文件 30、47 行）、动作级 `[OperLog("AI 工具", BusinessType.Query/Update, Action = "...", Target = "AI 工具", ...)]` 声明风格。
  - 请求 DTO `long` 入参：前端统一以字符串形式传角色 ID（与现有 `tool-grant-modal.vue:26,45` 一致），确保 `long` 反序列化兼容字符串（契约测试中补一条字符串 ID 反序列化用例兜底）；响应 DTO 的 `long` 继续由全局转换器按字符串下发。
  - 所有新增 DTO 属性沿用 `AiToolDtos.cs` 现有风格，显式标注 `[property: JsonPropertyName("...")]`，不依赖命名策略猜测。

### 4.2 工具目录 DTO 重构（`AiToolDtos.cs` / `AiToolHandlers.cs`）

#### 1. 来源大类 `categoryCode` 与分组字段

在 `backend/framework/MudAdmin.Api.Contracts/AI/AiToolKeys.cs` 同目录新增 `AiToolCategories.cs`（`namespace MudAdmin.Api.Contracts.AI`），提供唯一权威映射函数 `AiToolCategories.Resolve(string toolKey)`，返回以下 8 个稳定代码之一。建议同步在 `AiToolKeys` 补齐 `BuiltinKeyPrefix = "builtin:"`、`BusinessKeyPrefix = "business:"`、`RetrievalKeyPrefix = "retrieval:"`、`WebKeyPrefix = "web:"` 常量（现有 `McpKeyPrefix`、`SkillKeyPrefix`、`AgentKeyPrefix`、`SqlQuery`、`SandboxExecuteCode` 等常量位于 `AiToolKeys.cs:9-38`）并让原工厂方法复用常量，映射表直接引用常量不重复散落字符串字面量：

| `categoryCode` | 匹配 `toolKey` 前缀/规则   | 中文展示（前端 i18n） | 说明                                                                    |
| -------------- | -------------------- | ------------- | --------------------------------------------------------------------- |
| `builtin`      | `builtin:`           | 内置            | `RequiresGrant` 恒为 `false`                                            |
| `business`     | `business:`          | 业务            | 本地业务工具及写提案工具                                                          |
| `agent`        | `agent:`             | 子智能体          | 子智能体委托工具                                                              |
| `skill`        | `skill:`             | 技能            | 含 `skill:read-resource` 与 `skill:{skillName}`                         |
| `retrieval`    | `retrieval:`         | 知识检索          | 知识库检索类工具                                                              |
| `information`  | `web:` 或 `sql:query` | 信息检索          | 与现有 `AiToolDescriptors.Information` / `SqlQuery` 的 `Source="信息检索"` 对齐 |
| `sandbox`      | `sandbox:`           | 代码沙箱          | 代码执行类工具                                                               |
| `mcp`          | `mcp:`               | MCP           | 外部 MCP 工具                                                             |

兜底规则：若未来新增未登记前缀，抛开发期可发现的 `ArgumentException`（在 `AiToolCatalog.ListAsync` 单元测试中覆盖全量已注册源断言不抛异常），**不要静默塞入 `business`**，否则又会重现来源归类失真。也可在 `AiToolCatalog` 收集阶段直接比对 `IAiToolSource.Key` 映射，但采用 `toolKey` 统一函数能同时服务目录项与存量描述符测试夹具，改动最小。

来源分组信息（用于 MCP 按服务聚合）：

- `AiToolDescriptor` 定义在 `backend/framework/MudAdmin.Application/AI/Ports/IAiToolCatalog.cs:28-39`（`namespace MudAdmin.Application.AI.Ports`），在其 record body（现有 `WritesData` 与 `GetEffectiveCapability()` 旁）新增可选 `init` 属性，**不改现有 7 个位置参数列表**，避免大面积修改测试夹具：
  ```csharp
  public string? GroupKey { get; init; }
  public string? GroupName { get; init; }
  ```
- `McpToolSource.cs:31-36` 的 `foreach (var function in group.Tools)` 循环中，构造 `AiToolFunction` 的第一个参数改为 record `with` 表达式附加分组信息（`AiMcpServerTools.ServerId` 本身已是 `string`）：
  ```csharp
  AiToolDescriptors.Mcp(group.ServerId, function) with
  {
      GroupKey = group.ServerId,
      GroupName = string.IsNullOrWhiteSpace(group.ServerName)
          ? $"MCP 服务 {group.ServerId}"
          : group.ServerName,
  }
  ```
- 其余来源本阶段 `GroupKey/GroupName` 默认为 `null`（技能名已在部分 `skill:{name}` 工具键/描述中，不强行解析字符串）。

#### 2. 展示用效果类型 `effectKind`（不直接复用并发口径 `WritesData`）

**架构约束**：`AiToolCapability` 本质是**工具洋葱最内层并发门的隔离粒度分类**（`IAiToolCatalog.cs:3-17` 枚举注释：只读走 `MaxParallelReadOnly` 信号量，`WritesFiles` / `ExecutesCode` / `Network` 共用单飞串行门）。同时 `WritesData` 属性只判断 `GetEffectiveCapability() == AiToolCapability.WritesFiles`（`IAiToolCatalog.cs:32-35`），被用于 ask 模式硬过滤与自动运行白名单收敛（`AiToolCatalog.cs:251-269`）。而 `AiToolDescriptors` 中 Agent、Skill、MCP 全部被构造为 `WritesFiles`（`AiToolDescriptors.cs:20-26` 等）——若直接把 `WritesData` 或 `WritesFiles` 显示成「写数据」标签，会把只读天气类外部 MCP 工具误标为写数据。UI 必须展示**独立的语义效果标签**，绝不直接展示 `WritesData`。

在 `AiToolDescriptor`（`IAiToolCatalog.cs:28-39`）同样以 `init` 属性增加 `EffectKind`，并在 `AiToolEffectKinds` 常量类（放 `MudAdmin.Api.Contracts.AI` 目录下，与 `AiToolCategories` 同文件或独立文件；`IAiToolCatalog.cs` 补 `using MudAdmin.Api.Contracts.AI;`）中定义取值常量：

```csharp
public string EffectKind { get; init; } = AiToolEffectKinds.Unspecified;
```

常量类 `AiToolEffectKinds`（`Api.Contracts/AI` 或 `Application.AI` 共享常量，放 `Api.Contracts/AI` 便于契约与测试共同引用）定义 6 个取值：

- `read`：只读查询（**仅对逐一核实无外部副作用的工具显式标注**，如已确认只读的内置工具与只读检索工具）。
- `proposal`：生成写提案、需用户确认后才落业务数据（对应 FR-6.5 明确的提案类工具，在 `AiToolDescriptors` 按显式工具键集合集中标注，不散落 `StartsWith("propose_")` 猜测）。
- `code`：代码/命令执行（`sandbox:execute_code`）。
- `network`：外部网络出站访问（如明确的 Web 检索/抓取工具）。
- `external`：外部 MCP 工具、子智能体委托、技能外部能力等**副作用由外部定义**的工具，统一展示「外部能力」并配 tooltip 说明「具体读写副作用由外部服务/被调用智能体决定」，不伪造只读或写标签。
- `unspecified`：未显式归类；后端返回 `null`，前端不渲染效果标签。

**文案克制原则**：宁可对部分工具不显示效果徽章，也不能给出错误的「只读」安全暗示。所有 `EffectKind` 映射集中在 `AiToolDescriptors` 静态工厂中显式声明，并由单元测试锁定关键工具（如 `sandbox:execute_code` = `code`、FR-6.5 提案工具 = `proposal`、`mcp:*` = `external`）。

#### 3. 角色授权明细 `roleGrants` 替代 `roleIds`

`AiToolItem` 新定义（替换 `source` 与 `roleIds`，其余字段与 `JsonPropertyName` 保持原样）：

```csharp
public sealed record AiToolItem(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("displayName")] string DisplayName,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("categoryCode")] string CategoryCode,
    [property: JsonPropertyName("effectKind")] string? EffectKind,
    [property: JsonPropertyName("groupKey")] string? GroupKey,
    [property: JsonPropertyName("groupName")] string? GroupName,
    [property: JsonPropertyName("toolKey")] string ToolKey,
    [property: JsonPropertyName("requiresGrant")] bool RequiresGrant,
    [property: JsonPropertyName("roleGrants")] IReadOnlyList<AiToolRoleGrantItem> RoleGrants);

public sealed record AiToolRoleGrantItem(
    [property: JsonPropertyName("roleId")] long RoleId,
    [property: JsonPropertyName("roleName")] string? RoleName,
    [property: JsonPropertyName("state")] string State);
```

- `State` 取值：`enabled`（角色存在且启用）、`disabled`（角色存在但已停用）、`missing`（角色不存在或已软删的历史孤儿记录，`RoleName` 为 `null`）。
- `AiToolListResult` 简化为仅保留 `items`（删除 `roles` 字段，彻底移除 `RolePageSize = 200` 常量与首页角色预取耦合）：
  ```csharp
  public sealed record AiToolListResult(
      [property: JsonPropertyName("items")] IReadOnlyList<AiToolItem> Items);
  ```

`GetAiToolListQueryHandler.Handle` 改造步骤：

1. 调 `catalog.ListAsync(ct)` 获取全部工具描述符（保持原有目录顺序，前端排序可覆盖）。
2. 调 `grants.ListAsync(ct)` 获取全部授权行并按 `ToolKey` 分组（复用现有仓储方法）。
3. 汇总所有工具出现过的非空 `roleId` 集合 `allRoleIds`：
   - 若 `allRoleIds.Count > 0`，**串行**执行两次轻量目录查询：`GetRoleNamesAsync(allRoleIds, ct)` 与 `GetEnabledRoleIdsAsync(allRoleIds, ct)`（串行避免任何共享连接并发隐患；两次均为按主键 `IN` 查询，开销毫秒级）。
   - 按 `roleId` 映射生成 `RoleGrants`，并做稳定排序（`enabled` 在前、`disabled` 其次、`missing` 最后，同组内按 `roleId` 升序），保证前端快照稳定。
4. 投影为 `AiToolItem`，`CategoryCode` 调 `AiToolCategories.Resolve(d.ToolKey)`，`EffectKind` 取 `d.EffectKind == AiToolEffectKinds.Unspecified ? null : d.EffectKind`。

注意：`AiToolDescriptor.Source`（中文来源名）仍保留在后端内部描述符上（运行日志、其他内部诊断可能引用），但 `AiToolItem` 不再把它作为对外分类键；前端 `AiToolItem` 类型中的 `source` 同步删除。编排节点候选接口 `GET /ai/tool/options` 使用的 `AiToolOptionItem`（`AiToolDtos.cs:31-40`）**不在本次修改范围内**，避免影响智能体编排选择器。

### 4.3 角色搜索接口（摆脱 200 上限与 `system:role:list` 耦合）

1. **端口扩展**：在 `ISystemDirectory.cs` 新增方法（不修改现有 `ListRolesAsync` 签名，避免影响工作流/额度等既有调用方）：
   ```csharp
   Task<DirectoryPage> ListEnabledRolesAsync(string? keyword, int pageNum, int pageSize,
       CancellationToken ct = default);
   ```
   - `RoleDirectory` 实现（`RoleDirectory.cs`）：
     - 过滤 `a.Status == SystemConstants.Normal`（复用 FreeSql 全局软删过滤器，不手写 `IsDeleted`）。
     - `keyword` 非空时：`.Where(a => a.RoleName.Contains(keyword) || a.RoleKey.Contains(keyword))`（**必须加括号**，防止 OR 优先级冲掉状态过滤）。
     - 排序沿用 `OrderBy(a => a.RoleSort).ThenBy(a => a.RoleId)`，保证翻页无重复/漏项。
     - `pageNum = Math.Max(1, pageNum)`、`pageSize = Math.Clamp(pageSize, 1, 100)`，返回 `DirectoryPage`（内部 `Total` 为 `long`）。
   - `SystemDirectory.cs` 增加一行委托：`=> roles.ListEnabledRolesAsync(keyword, pageNum, pageSize, ct);`。
2. **Query 与 Handler**：
   - `AiToolQueries.cs` 新增 `public sealed record GetAiToolRoleOptionsQuery(string? Keyword, int PageNum, int PageSize) : IQuery<PageResult<AiToolRoleOption>>;`（该文件第 1-2 行已 `using MudAdmin.Api.Contracts.AI;` 和 `using MudAdmin.SharedKernel.Domain;`，`PageResult<T>` 可直接使用）。
   - 角色选项 DTO `AiToolRoleOption` 增加 `code` 字段以区分同名角色：
     ```csharp
     public sealed record AiToolRoleOption(
         [property: JsonPropertyName("id")] long Id,
         [property: JsonPropertyName("code")] string? Code,
         [property: JsonPropertyName("name")] string Name);
     ```
   - Handler（类名 `GetAiToolRoleOptionsQueryHandler : IQueryHandler<GetAiToolRoleOptionsQuery, PageResult<AiToolRoleOption>>`，放在宿主 `AiToolHandlers.cs`）：调 `directory.ListEnabledRolesAsync(query.Keyword, query.PageNum, query.PageSize, ct)`，把 `DirectoryItem`（`Id`、`Code` 即角色权限标识 `RoleKey`、`Name`）映射为 `new AiToolRoleOption(item.Id, item.Code, item.Name ?? string.Empty)`，用 `PageResult.Build(rows, page.Total)` 组装返回。
3. **控制器端点**（`AiToolController.cs`，完全对齐该文件 25-30 行的 `OperLog` / `R.Ok` 风格，所需 `BusinessType`、`PageResult` 的 using 该文件第 9-10 行已具备）：
   ```csharp
   [HttpGet("roles")]
   [OperLog("AI 工具", BusinessType.Query, Action = "分页查询可授权角色", Target = "AI 工具",
       IsSaveResponseData = false)]
   [RequirePermission("ai:tool:list")]
   public async Task<R<PageResult<AiToolRoleOption>>> Roles(
       [FromQuery] string? keyword, [FromQuery] int pageNum = 1, [FromQuery] int pageSize = 20,
       CancellationToken ct = default)
       => R.Ok(await mediator.Send(new GetAiToolRoleOptionsQuery(keyword, pageNum, pageSize), ct));
   ```
   - 采用显式 `pageNum` / `pageSize` 查询参数而非 `[FromQuery] PageQuery`，规避 `PageQuery`「默认查全部」的隐式语义；端点内部仍由仓储侧强制 `pageNum >= 1`、`1 <= pageSize <= 100`。

### 4.4 角色写前校验与批量差集授权

#### 1. 存量单工具保存接口补强（`PUT /ai/tool/grant`）

`SaveAiToolGrantCommand` 保持 `ICommand<bool>`（默认事务），`SaveAiToolGrantCommandHandler`（位于 `hosts/MudAdmin.Api/AI/AiToolHandlers.cs:14-44`）增加构造注入 `ISystemDirectory`：

1. 保留现有校验逻辑：`toolKey` 去空白后非空（空则抛 `DomainException`）、`catalog.ListAsync` 存在性（不存在抛 `ServiceException("工具不存在或已下线")`）、`tool.RequiresGrant` 校验（否则抛 `ServiceException("内置工具对所有登录用户开放，无需授权")`）（证据：`AiToolHandlers.cs:19-35`）。
2. 现有 `roleIds` 过滤只做了 `.Where(roleId => roleId > 0).Distinct()`（同文件 37-40 行），在此之后增加启用角色校验：
   - 若 `roleIds.Length > 0`，调用 `directory.GetEnabledRoleIdsAsync(roleIds, cancellationToken)`；
   - 计算差集 `invalid = roleIds.Except(enabledIds).ToArray()`，若不为空，抛出 `ServiceException("包含不存在或已停用的角色，请刷新后移除失效角色再保存")`（**拒绝而非静默丢弃**，防止管理员误以为停用角色已被授权）。
3. 校验通过后调用原 `grants.ReplaceAsync(tool.ToolKey, roleIds, cancellationToken)`。因默认事务管道已包裹整个 Handler，替换原子性由既有架构保证。

前端配合（与 §5.4 口径完全一致）：抽屉初始化时若发现 `row.roleGrants` 中存在 `disabled/missing` 项，不把它们混入正常多选 Select 的 `value`（避免提交即被后端拒绝的死锁），而是单独展示为琥珀色「停用/失效授权」提示框，明确告知「保存后上述停用/已删除角色的残留授权将被清理」；保存请求只提交 `enabled` 目标角色集合，前端不提供「保留失效角色」的假选项。

#### 2. 新增批量差集契约（唯一批量写入口，同时支撑多工具多角色与按角色两种模式）

**为什么不用「给多个工具设置同一组角色」的覆盖接口**：不同工具原本已授权的角色不同，若前端拿一组角色覆盖多个工具，会抹平它们原有的角色差异。因此后端只提供**增量集合语义**（加哪些角色、减哪些角色），按角色配置视图也由前端针对该角色计算每个工具的勾选差集后组装成同一结构提交。

在 `AiToolDtos.cs` 新增：

```csharp
public sealed record AiToolGrantDeltaItem(
    [property: JsonPropertyName("toolKey")] string ToolKey,
    [property: JsonPropertyName("addRoleIds")] IReadOnlyList<long>? AddRoleIds,
    [property: JsonPropertyName("removeRoleIds")] IReadOnlyList<long>? RemoveRoleIds);

public sealed record AiToolGrantDeltaRequest(
    [property: JsonPropertyName("items")] IReadOnlyList<AiToolGrantDeltaItem> Items);

public sealed record AiToolGrantDeltaResult(
    [property: JsonPropertyName("changedToolCount")] int ChangedToolCount,
    [property: JsonPropertyName("addedCount")] int AddedCount,
    [property: JsonPropertyName("removedCount")] int RemovedCount);
```

命令契约（放 `backend/framework/MudAdmin.Application/AI/AiToolCommands.cs`，`namespace MudAdmin.Application.AI`）：

```csharp
public sealed record ApplyAiToolGrantDeltaCommand(
    IReadOnlyList<AiToolGrantDeltaItem> Items) : ICommand<AiToolGrantDeltaResult>;
```

Handler `ApplyAiToolGrantDeltaCommandHandler`（`ICommandHandler<ApplyAiToolGrantDeltaCommand, AiToolGrantDeltaResult>`）放在 **`backend/hosts/MudAdmin.Api/AI/AiToolHandlers.cs`**，与 `SaveAiToolGrantCommandHandler` 同处，原因相同：只有 Web 宿主装配运行时工具目录，负责裁决 `toolKey` 是否存在、是否需授权。

**事务清单登记**：`CommandTransactionInventory.json` 的结构为顶层 `"Commands"` 对象数组（字段 `Command` / `Module` / `Category` / `Reason`，见该文件 1-15 行与 `SaveAiToolGrantCommand` 条目 161-165 行），**不是 `default` 字符串数组**。在 `"Commands"` 中按 `Command` 字母序插入：

```json
{
  "Command": "MudAdmin.Application.AI.ApplyAiToolGrantDeltaCommand",
  "Module": "MudAdmin.Application",
  "Category": "Transactional",
  "Reason": "批量差集写入工具角色授权，走默认事务保证原子性"
}
```

该命令**不实现** `INonTransactionalCommand`，由 `TransactionPipelineBehavior` 默认开启事务；`Category` 必须是 `Transactional`（非 Transactional 分类会被 `CommandTransactionInventoryTests` 要求同时实现 `INonTransactionalCommand`，见 `CommandTransactionInventoryTests.cs:13`）。

#### 3. 端口与仓储扩展（`IAiToolGrantProvider.cs` / `AiToolGrantRepository.cs`）

- **职责划分**：Handler 只做参数/边界/目录与角色有效性校验并调用仓储；仓储在管道已开启的同一事务内完成「读当前授权 → 算差集 → 串行删/插」，保证计算与写入之间无跨请求竞争，同时收敛 Handler 中的 SQL 细节。
- 在 `IAiToolGrantProvider`（`MudAdmin.Application.AI.Ports`）仅新增**一个**方法，内部差集与统计 record 定义在同文件 Ports 命名空间下（端口不引用 HTTP 请求 DTO，由 Handler 做映射）：

  ```csharp
  public sealed record AiToolGrantDelta(
      string ToolKey, IReadOnlyList<long> AddRoleIds, IReadOnlyList<long> RemoveRoleIds);

  public sealed record AiToolGrantDeltaSummary(
      int ChangedToolCount, int AddedCount, int RemovedCount);

  // IAiToolGrantProvider 接口新增：
  Task<AiToolGrantDeltaSummary> ApplyDeltasAsync(
      IReadOnlyCollection<AiToolGrantDelta> deltas, CancellationToken ct = default);
  ```

- **宿主 Handler（`AiToolHandlers.cs`）校验流程（全部通过后才调 `grants.ApplyDeltasAsync`）**：
  1. **规模护栏**：`Items` 非空、按规范化后 `ToolKey`（调用 `SysAiToolGrant.NormalizeToolKey` 做 Trim、非空与 200 字符上限校验，该工厂抛 `DomainException`，见 `SysAiToolGrant.cs:10-11,22-36`）合并后的数量在 `1..100` 之间；合并后每个 item 的 `Add` / `Remove` 各自 ≤ 200；单批 `add` 总数 + `remove` 总数 ≤ 10,000，超限抛 `ServiceException("批量操作数量超出上限，请分批提交")`。
  2. **净差与合法性**：同一 `ToolKey` 的多条请求先合并集合再计算 `add = addSet.Except(removeSet)`；若合并前同一 item 的原始 `add` 与 `remove` 出现交集直接抛 `ServiceException` 要求前端提交净差；出现 `roleId <= 0` 同样抛 `ServiceException`（不静默过滤，避免前端误传 ID 被悄悄吞掉）。
  3. **工具准入校验**：`catalog.ListAsync(ct)` 构建 `toolKey -> descriptor` 字典（沿用 `AiToolHandlers.cs:25-35` 的比对方式）；所有 `ToolKey` 必须存在且 `RequiresGrant == true`，内置工具混入直接抛 `ServiceException("内置工具对所有登录用户开放，无需授权")`。
  4. **角色有效性校验**：汇总全部非空 `addRoleIds`，调 `directory.GetEnabledRoleIdsAsync` 校验全部为存在且启用的角色，否则抛 `ServiceException("包含不存在或已停用的角色，请刷新后重试")`。`removeRoleIds` **不强制要求角色仍存在/启用**（允许清理已停用或已删除的孤儿授权）。
  5. 将全部 `ToolKey` 归入 Handler 映射生成的 `List<AiToolGrantDelta>` 调 `await grants.ApplyDeltasAsync(deltas, cancellationToken)`，把返回的 `AiToolGrantDeltaSummary` 映射为 `AiToolGrantDeltaResult` 返回。
- **仓储 `ApplyDeltasAsync` 实现（`AiToolGrantRepository.cs`，继续只用注入的 `IFreeSql fsql`，不注入 `IUnitOfWork`、不自行 BeginTransaction）**：
  1. 一次性查询受影响工具的现有行：`fsql.Select<SysAiToolGrant>().Where(g => toolKeys.Contains(g.ToolKey)).ToListAsync(ct)`，在内存按 `ToolKey` 分组为 `HashSet<long>`（自然去重）。
  2. 逐工具计算 `toRemove = removeSet.Where(existing.Contains)` 与 `toInsert = addSet.Where(id => !existing.Contains(id))`，统计实际 `addedCount`/`removedCount` 与有净变化的 `changedToolCount`。若全为 0，直接返回统计结果，不执行任何写 SQL。
  3. **串行删除**：对每个 `toRemove.Count > 0` 的工具**串行 `await`** 执行 `await fsql.Delete<SysAiToolGrant>().Where(g => g.ToolKey == toolKey && toRemove.Contains(g.RoleId)).ExecuteAffrowsAsync(ct)`（同时清除该 `(toolKey, roleId)` 可能存在的重复行）。
  4. **批量插入**：汇总全部 `toInsert`，用与 `ReplaceAsync` 完全一致的实体工厂 `SysAiToolGrant.Create(toolKey, roleId, 0)` 构造实体列表（第 3 个参数 `0` 为主键占位，由 `AuditAop` 在插入时统一分配雪花 ID，见 `AiToolGrantRepository.cs:52-53` 注释；审计字段亦由框架拦截器填充，不手写 `DateTime`），按每批 500 行分批**串行 `await`** 执行 `await fsql.Insert(batch).ExecuteAffrowsAsync(ct)`（与现有第 54 行 `fsql.Insert(entities)` 调用方式一致，不使用其它 ORM 的 `AppendData` API）。
  5. 任一步抛异常由外层 `TransactionPipelineBehavior` 回滚整个事务；`CompensationBehavior` 仅在本命令额外实现 `ICompensatingCommand` 时才介入（本命令纯数据库写入、无需外部副作用补偿，**不实现** `ICompensatingCommand`）。Handler 不做吞异常重试。
  6. **生效与缓存**：已核实 `IAiToolGrantProvider` 唯一生产实现是直读数据库的 `AiToolGrantRepository`（无内存授权缓存），事务提交后下一轮 AI 对话装配工具时立即读到新授权。
  7. **日志**：批量摘要日志用 `[LoggerMessage]` 源生成（宿主 Handler 所在类声明 `partial` 并内置 `private static partial class Log`，禁止 `logger.LogInformation(...)` 直调，遵循根 AGENTS 日志门禁；若类太多静态类可将日志放在已有 partial 日志宿主类中按现有模式补充）。日志内容只记计数摘要（变更工具数、新增行数、移除行数），不打印超长完整 ID 列表。`[OperLog]` 注解仍按控制器统一记录。同时消除现有日志门禁 `CA1848` 风险。

#### 4. 批量端点（`AiToolController.cs`）

- 路由：`PUT /ai/tool/grants`（差集添加/移除均为幂等运算，使用 `PUT` 与既有 `PUT /ai/tool/grant` 风格一致）。
- 声明（沿用 `AiToolController.cs:41-48` 的写法）：

  ```csharp
  [HttpPut("grants")]
  [OperLog("AI 工具", BusinessType.Update, Action = "批量调整工具授权", Target = "AI 工具")]
  [RequirePermission("ai:tool:edit")]
  public async Task<R<AiToolGrantDeltaResult>> GrantsBatch(
      [FromBody] AiToolGrantDeltaRequest body, CancellationToken ct)
      => R.Ok(await mediator.Send(new ApplyAiToolGrantDeltaCommand(body.Items), ct));
  ```

### 4.5 契约与基线更新流程

- 本方案删除/替换了 `AiToolItem.source`、`AiToolItem.roleIds`、`AiToolListResult.roles`，属于 **OpenAPI schema 破坏性变更**。普通 `./tools/contract-gate.ps1` 会按「只允许新增」规则拦截。
- 因项目未发布且已确认一步到位重构，实施流程必须为：
  1. 先完成后端代码与单元/集成测试；
  2. 执行 `./tools/contract-gate.ps1 -UpdateBaseline`（脚本内部设置 `MUDADMIN_CONTRACT_UPDATE=1` 重写 `openapi.baseline.json` 等基线）；
  3. **人工 `git diff` 审查 `backend/tests/MudAdmin.ContractTests/Baselines/`，确认删除项仅为上述预期字段、新增端点均在 `/ai/tool/*` 且归属 `resource` 组**（已核对 `golden-payloads.json` 不含 `/ai/tool` 条目，预期零 diff）；
  4. 再次运行不带 `-UpdateBaseline` 的 `./tools/contract-gate.ps1` 确认全绿，再跑前端 `pnpm check:api-drift`。
- `permissions.baseline.json` 不应产生任何 diff（未增删权限码），若出现 diff 说明误加了权限码或改了既有 `[RequirePermission]`，必须回查。

***

## 5. AI 工具授权页产品与交互方案（`views/ai/tool`）

### 5.1 术语与口径统一

| 概念       | 对应字段                               | 界面标签                          | 展示位置与规则                                                            |
| -------- | ---------------------------------- | ----------------------------- | ------------------------------------------------------------------ |
| 产品名称     | `displayName`                      | 工具名称                          | 卡片标题/列表首列主文本（15～16px 中黑），点击进入详情抽屉                                  |
| 运行时调用标识  | `name`                             | 工具标识（对齐 FR-6.16「工具标识（稳定调用名）」） | 卡片副标题（等宽字体 + 一键复制图标）；表格列 `field: 'name'` 渲染 `row.name`             |
| 内部授权主键   | `toolKey`                          | 授权键（不再叫易混淆的「授权标识」）            | 详情抽屉「基础信息」中展示并提供复制；默认不占用卡片主视觉                                      |
| 来源大类     | `categoryCode`                     | 来源                            | 8 类稳定代码，前端 `pages.ai.tool.category.<code>` 显示中文；卡片用弱文字或小标签，不做彩色大徽章 |
| 来源细分组    | `groupName`                        | 所属分组（如 MCP 服务名）               | MCP 卡标题旁/副标题弱文本与分组小标题，例如 `高德地图 MCP`                                |
| 授权策略     | `requiresGrant`                    | 授权策略                          | `false` -> 「免角色授权」；`true` -> 「按角色授权」                               |
| 有效角色授权   | `roleGrants` 中 `state==='enabled'` | 已授权角色                         | 卡片显示 `已授权 N 个角色`；仅统计 `enabled`，不再把停用/已删除角色算进数量                     |
| 失效角色授权   | `roleGrants` 中 `state!=='enabled'` | 失效授权                          | 若存在则显示琥珀色提醒 `含 X 项停用/已删除角色授权`，支持一键进入清理                             |
| 运行期有效可用性 | 非本页单一字段                            | 生效前提说明                        | 明确写「角色授权只是生效条件之一，实际调用还需智能体发布快照声明、模型支持工具调用及业务/数据权限满足」               |

### 5.2 页面信息架构与筛选栏

#### 整体布局

```text
┌──────────────────────────────────────────────────────────────────────────┐
│ AI 工具授权                                                [使用说明 ?] │
│ 管理角色可调用工具的授权范围；实际生效还需智能体发布声明与模型能力满足     │
├──────────────────────────────────────────────────────────────────────────┤
│ [按工具配置]  [按角色批量配置]                                           │
├──────────────────────────────────────────────────────────────────────────┤
│ 按工具配置：                                                             │
│ 来源: (全部 86) (内置 2) (业务 32) (MCP 28) (技能 …) (知识检索 …) [更多 5]│
│ [搜索名称 / 工具标识 / 说明… ×] [授权状态 ▾] [效果 ▾] [排序 ▾] [卡片|列表]│
│ 已选筛选标签…                              共 N 项 · 仅超管可用 X 项      │
│ ┌────────┐ ┌────────┐ ┌────────┐ ┌────────┐                            │
│ │ 工具卡 │ │ 工具卡 │ │ 工具卡 │ │ 工具卡 │  …（分组小标题可选）        │
│ └────────┘ └────────┘ └────────┘ └────────┘                            │
│ [已选 K 个工具：批量添加到角色… | 从角色移除… | 取消选择] （浮动条/吸底条） │
│                                                     标准分页器（吸底）   │
└──────────────────────────────────────────────────────────────────────────┘
```

#### 筛选交互（弃用默认折叠的高级 `SearchForm`）

工具清单已在本地内存中，筛选目标是**快速浏览与缩小范围**，而不是提交复杂报表查询。新建 `tool-filter-bar.vue` 作为纯受控组件（所有值由父组件 `v-model` 驱动），不再使用 `SearchForm` 把核心筛选藏进「展开」：

1. **来源快捷项（带实时计数）**：第一排平铺 `全部`、`内置`、`业务`、`MCP`、`技能`、`知识检索` 6 个高频项，其余（`子智能体`、`信息检索`、`代码沙箱`）放进「更多来源（N）」下拉，下拉内同样显示计数。点击立即筛选，再次点击已选项回到「全部」。
   - 计数口径：来源计数基于「其他筛选条件已生效但忽略来源维度」的集合（facet 计数惯例），让管理员知道点了之后能出来几条，而不是点了才发现 0 条。
2. **即时关键词框**：`placeholder` 用「搜索工具名称、工具标识或说明」；输入经 150ms 防抖即时过滤（本地过滤无网络开销，也可直接即时 computed，防抖仅为减少输入长句时的重算），点击清除图标立即恢复。匹配字段：`displayName`、`name`、`toolKey`、`description`（统一 `toLowerCase()` 后包含匹配）。
3. **授权状态下拉（替代原「类型」）**，选项互斥：
   - `all`：全部授权状态
   - `superAdminOnly`：仅超级管理员（`requiresGrant && activeRoleCount === 0`）
   - `granted`：已授权角色（`requiresGrant && activeRoleCount > 0`）
   - `invalidOnly`：含停用/已删除角色授权（`roleGrants.some(r => r.state !== 'enabled')`）——专为治理清理设计
   - `grantFree`：免角色授权（`!requiresGrant`）
4. **效果筛选下拉**（按 `effectKind` 精确匹配，默认「全部效果」，仅当对应类型在数据中至少存在 1 项时显示该选项，减少空选项噪声）。
5. **排序下拉**：
   - `default`：目录默认顺序（按来源优先级与服务/名称自然排列）
   - `pendingFirst`：待处理优先（含失效授权 > 仅超管可用 > 已授权 > 免授权，同级按 `displayName`）
   - `nameAsc`：按工具名称排序（`localeCompare(..., 'zh-CN')`）
6. **已生效筛选摘要**：非默认筛选项以可关闭 Tag 形式显示在结果栏（如 `来源：MCP ×`），并提供「清空筛选」文字按钮。
7. **分组开关**：来源为「全部」时，卡片视图支持按来源大类显示分组小标题（如 `业务工具（32）`、`MCP（28）`）；选择具体来源后自动取消分组头。MCP 来源下可进一步按 `groupName` 折叠/分组展示（MCP 服务名分组）。
8. **URL 深链**：将 `keyword`、`category`、`grantState` 同步到路由 query，进入页面时仅初始化一次并校验合法枚举值（非法值回落默认）；后续状态变化用 `router.replace` 写回（仅写非默认值、保留无关 query 键，不污染浏览器后退栈）。严格以单一筛选状态源驱动 URL，避免此前调度页「预筛标签与表单状态互相复活」的缺陷。

### 5.3 工具卡片与列表行设计

#### 卡片结构（基于重构后的 `EntityCard`）

```text
┌────────────────────────────────────────────────────────────┐
│ [源图标] 文档检索                            ● 仅超管可用  │
│          search_documents                        [复制]    │
│  来源：业务工具 · 只读（效果标签，确定时显示）               │
│  在系统文档库中检索当前用户有权查看的文档，最多返回…         │
│ ────────────────────────────────────────────────────────── │
│ 已授权 0 个角色                            [去授权 →]      │
└────────────────────────────────────────────────────────────┘
```

- **去掉装饰光晕**；图标容器采用统一浅灰底或克制的来源色相浅底，图标本身按 `categoryCode` 区分（内置/业务/MCP/技能/知识/沙箱/子智能体各有固定语义图标，不再全部兜底成扳手）。
- **单状态徽章（右上角，互斥三态 + 内置态）**：
  - `!requiresGrant`：`免角色授权`（中性/绿色小圆点），tooltip：「登录用户均可免角色授权使用；实际调用仍需智能体发布声明与模型支持」。
  - `requiresGrant && activeRoleCount === 0`：`仅超管可用`（琥珀点）。
  - `requiresGrant && activeRoleCount > 0`：`已授权 N 角色`（品牌色/蓝点）。
  - 若 `hasInvalidGrants`：状态徽章旁或 meta 区显示一个琥珀色小警示图标 + `含失效授权`（避免右上角堆叠两个彩色标签）。
- **标识行**：`name` 等宽显示，旁边放复制按钮（点击复制 `name` 并 toast `已复制工具标识`；`toolKey` 不进卡片主区域，放进详情抽屉「授权键」）。
- **描述**：固定最多 2 行 `line-clamp-2`，保证同行卡片高度一致；点击标题打开详情抽屉查看完整描述与元数据。
- **底部吸底行（meta 与操作合为一行，消灭中间错位空白）**：
  - 左侧：
    - 内置工具：弱文本 `登录用户免角色授权`（不再写误导性的「可见范围：所有登录用户」）。
    - 可授权工具：若 `activeRoleCount === 0` 显示 `已授权 0 个角色`；若 `> 0` 显示 `已授权 N 个角色`，后附最多 1 个角色胶囊与 `+N` 按钮（点击弹出 Popover 完整列出角色名，停用/失效角色在 Popover 内带对应状态标识）；存在失效授权时追加可点击的琥珀色小字 `清理失效`。
  - 右侧：
    - 内置工具：**不渲染任何授权按钮**；卡片本身可点击打开详情抽屉。
    - 可授权工具：主行动文字按钮 `配置授权`（0 角色时可用品牌色强调为 `去授权`），点击打开抽屉并定位到「角色授权」页签。
  - 多选模式：左上角或标题右侧提供卡片勾选框（仅在用户进入「批量选择」模式或悬停/已勾选时显示，避免常态视觉杂乱；表格切换时共享勾选集合）。

#### 列表（表格）列设计

1. `工具名称`：`displayName` + 下方弱色小字 `groupName`（MCP 服务名，可空）。
2. `工具标识`：`field: 'name'`，等宽字体 + 复制按钮（修复原 `field: 'toolKey'` 不一致）。
3. `来源`：`field: 'categoryCode'`，用 i18n 文本渲染，列宽 110。
4. `授权策略`：`!requiresGrant ? '免角色授权' : '按角色授权'`（替代重复的「类型」列）。
5. `已授权角色`：渲染 `已授权 N 个角色` + 前 1~2 个角色名摘要 + `+N` Popover；内置显示 `—`；存在失效授权时同行显示琥珀色小 Tag `失效 X`。
6. `说明`：`description`，`showOverflow: true`（表格悬浮提示查看全文）。
7. `操作`：固定右侧，仅可授权工具显示 `配置授权`；内置工具该格显示 `—`（空白优于置灰假按钮）。

### 5.4 工具详情与授权抽屉（替代 560px 弹窗）

- 组件：`tool-grant-drawer.vue`（宽度 `600px`，标题 `工具名称` + 副标题 `name`），使用项目既有抽屉/弹窗封装模式（若 `BasicDrawer` 可用则用 `BasicDrawer`，否则用 antdv `Drawer`，不另起样式体系）。
- **页签一：角色授权（默认）**
  - **开放策略单选**（仅针对 `requiresGrant=true` 的工具）：
    - `指定角色`（选中后展示角色选择器）
    - `仅超级管理员`（选择后角色选择器清空/禁用，并显示说明：「除超级管理员外，任何角色均不可调用该工具」）
    - 该设计消灭了「多选框清空保存到底代表没选还是全关」的歧义；切到 `仅超级管理员` 且原有 `activeRoleCount > 0` 时，下方差异摘要显示醒目的琥珀色撤销警告。
  - **角色选择器**：antdv `Select`（`mode="multiple"`、`show-search`、`:filter-option="false"`），滚动到底或输入关键字触发 `GET /ai/tool/roles?keyword=...&pageNum=...&pageSize=20` 分页加载（请求竞态用递增序号或 AbortController 保证后发出的请求才生效）。
    - 选项 label 显示 `角色名称` + 右侧灰色等宽小字 `角色编码`；已选 Tag 显示 `角色名称`。
    - 本地缓存已加载过的角色选项 `Map<ID, AiToolRoleOption>`，翻页/搜索清空选项列表时不会把已选角色标签变成裸 ID。
  - **失效授权清理区**：若原始 `row.roleGrants` 含 `disabled/missing` 项，单独渲染告警框列出 `角色名（已停用）` / `已删除角色（ID: xxx）`，勾选框默认选中「保存时移除上述失效授权」（默认 true 但显式可见），用户可取消保留（取消保留时若包含 `disabled` 角色会触发后端拒绝？——**为避免用户勾了保留却被后端拒绝的矛盾，规则收敛为：停用/失效角色在保存时统一由前端自动从提交集合剔除，UI 以不可关闭的提示条明确告知“保存后，N 个已停用或已删除角色的残留授权将被一并清理”，不提供保留失效角色的假选项**。这样语义最干净且绝不会保存失败）。
  - **变更摘要（保存按钮上方吸底）**：实时对比 `originalRoleIds`（仅 `enabled` 角色）与 `targetRoleIds`，展示 `新增 X 个角色：...`、`移除 Y 个角色：...`（超过 3 个折叠为 `+X / -Y` 计数，Popover 看明细）；无净变更时「保存」按钮禁用。
- **页签二：工具详情与生效条件**
  - 基础信息：`工具名称`、`工具标识（name，复制）`、`授权键（toolKey，复制）`、`来源大类`、`所属服务/分组`、`效果类型`、完整说明。
  - 生效链路卡片（纯静态说明清单，不假装实时探测）：按顺序列出 5 个环节及本页所处位置：
    1. 模型支持工具调用（模型配置页维护）
    2. 智能体已发布快照声明包含该工具（智能体编排与发布维护）
    3. **用户角色授权（当前页配置项）**
    4. 业务功能权限与数据范围（如文档 ACL、调度权限）
    5. 单轮工具挂载预算与运行模式限制（如 ask 模式剔除写提案、自动任务白名单）
  - 提供两个文字链接：`前往智能体管理`、`前往 MCP 服务`（跳既有路由，路由路径引用项目既有路由表常量或已存在路径，不写臆造路径；若通过菜单名跳转不便，可用 router 路由 name 常量，实施时从路由表核对真实 name）。
- **关闭保护**：存在未保存的角色变更时，点击关闭/切换页签外部遮罩弹出确认「当前授权修改尚未保存，确定放弃吗？」；保存中锁定关闭按钮防重复提交。
- **保存成功后行为**：
  - 调原 `PUT /ai/tool/grant`（单工具）或 `PUT /ai/tool/grants`（若未来合并入口；本抽屉单工具沿用原接口即可，减少后端重复路径）。
  - 成功后关闭抽屉（或留在抽屉内更新基线并 toast `授权已保存`，**推荐关闭抽屉回列表看结果**），父页面执行 `refresh({ silent: true, keepPosition: true })`：保留当前筛选、页码和滚动位置，不显示全屏骨架屏，后台拉取最新清单对账；同时对账期间列表数据照常可浏览。
  - 若对账失败，弹出轻提示「授权已保存，但列表刷新失败」并提供手动「刷新」重试，**不回滚已保存的后端事实、不显示「暂无工具」**。

### 5.5 按角色批量配置视图（解决批量配角色的核心痛点）

顶部工作模式切换为「按角色批量配置」时，渲染 `role-tool-assignment.vue`（建议拆分为子组件以控制 `index.vue` 行数预算）：

```text
┌────────────────────┬───────────────────────────────────────────────────┐
│ 搜索角色…          │ 当前角色：运营专员（role_ops）                      │
│ [角色列表，分页]   │ 已选 X 项（较初始 +A / -B） [放弃更改] [保存变更]   │
│ ● 运营专员  24 项  ├───────────────────────────────────────────────────┤
│   研发工程师 ...   │ [搜索工具名称/标识] [来源筛选] [只看已选/未选 ▾]     │
│                    │ [v] 业务工具 (已选 5 / 共 32)        [全选本组]      │
│                    │   [v] 文档检索   search_documents      只读        │
│                    │   [ ] 发起流程提案 start_process_proposal 写提案    │
│                    │ [v] MCP · 文档服务 (已选 3 / 共 12)  [全选本组]      │
└────────────────────┴───────────────────────────────────────────────────┘
```

- **角色列表**：调 `GET /ai/tool/roles` 分页加载（每页 20，支持关键字即时远程搜索，搜索防抖 250ms；滚动加载更多或底部简单分页），无 200 上限。切换角色时若有未保存勾选变更，弹确认框。
- **工具集合范围**：只列出 `requiresGrant === true` 的可授权工具；内置免授权工具不进入勾选列表（可在顶部折叠说明「另有 N 个内置工具默认对所有登录用户免角色授权」）。避免把内置工具传进后端批量差集触发拒绝。
- **初始化**：根据当前工具列表 `roleGrants` 计算该 `roleId` 已出现在哪些工具上，作为 `initialCheckedKeys` 与 `checkedKeys`。
- **勾选交互**：支持单选、来源组全选/半选（只作用于当前过滤后可见的组内项或明确标注「全选本组全部 N 项」，默认采用「当前筛选可见项」，文案写清避免误勾隐藏项）、关键词/来源过滤、「只看已选」快速复查。
- **保存差集计算**：前端遍历全部可授权工具，仅对该 `roleId` 计算：
  - 新勾选了但原本没有 -> 加入该工具的 `addRoleIds: [roleId]`；
  - 原本有但这次取消勾选 -> 加入该工具的 `removeRoleIds: [roleId]`。
  - 仅把有差集的项组装进 `items` 调 `PUT /ai/tool/grants`。**绝不把该角色集合覆盖到其他角色身上**。
- **确认弹窗**：保存前弹出汇总确认「将为角色「运营专员」新增 N 个工具权限，移除 M 个工具权限。移除后该角色下用户将无法继续调用被移除工具（其已开启的对话按下一轮装配生效）。」确认后一次请求提交；保存中按钮 loading 防重复点击。
- **保存结果**：成功 toast 展示服务端返回的 `新增授权 addedCount / 移除授权 removedCount`，更新 `initialCheckedKeys = checkedKeys`，并触发一次静默全量对账（若后台有目录变化则刷新工具缓存）。部分失败语义为**全成全败**（事务回滚，失败时提示具体错误原因，`checkedKeys` 保持用户已勾选状态供修正重试）。

### 5.6 多工具增量批量授权（卡片/列表勾选后）

- 在按工具模式下，勾选多个工具后出现批量操作条：`已选 K 个工具` + `添加到角色…` + `从角色移除…` + `取消选择`。
- 动作打开的弹窗只需选一个或多个目标角色（复用 `/ai/tool/roles` 远程搜索选择器），提交时把选中的 K 个 `toolKey` 各自展开为 `{ toolKey, addRoleIds: selectedRoleIds }` 或 `{ toolKey, removeRoleIds: selectedRoleIds }`（纯增量，不动每个工具上其他已有角色）。
- 若一次勾选超过 100 个工具（共享分页保护上限），前端提示「单次批量最多处理 100 个工具，当前已选 K 个，请减少选择后重试」并在提交前本地拦截，同时由后端 §4.4 的护栏兜底。
- 若勾选项中包含不可授权工具（未来误操作），前端提交前自动剔除 `!requiresGrant` 项并提示已跳过内置工具（正常情况下复选框本身只对可授权工具开放）。

### 5.7 加载、空态、错误与反馈规范

| 场景         | 展示                                                                | 禁止行为                            |
| ---------- | ----------------------------------------------------------------- | ------------------------------- |
| 首次加载       | 卡片骨架屏（6～8 个）或表格加载态；顶部筛选禁用或可用但不触发请求                                | 全屏 Spin 遮挡已缓存的筛选栏；骨架屏高度与真实卡差异过大 |
| 保存后静默对账    | 保留现有卡片/表格快照，刷新图标旋转；对账完成无感替换                                       | 闪全屏 loading、页码跳回第 1 页、勾选集合被清空   |
| 首次加载失败     | 面板内错误插画/图标 + 专用文案「AI 工具清单加载失败」+「重试」按钮；同时 `message.error` 提示后端错误摘要 | toast 提示「暂无工具」；渲染「暂无工具」空态       |
| 刷新失败（已有快照） | 保留旧快照，顶部/右上轻提示「刷新失败，当前展示上次数据」+ 手动重试                               | 清空旧数据；频繁弹模态框打断操作                |
| 筛选无结果      | 「未找到符合筛选条件的工具」+「清空筛选」按钮                                           | 与初始无数据共用同一句「暂无工具」               |
| 初始无工具      | 「当前环境尚未注册 AI 工具」说明（极端部署场景）                                        | 给「新建工具」假按钮（本页不支持手工新建工具）         |

### 5.8 路由、字典、权限与组件预算约束

- **权限**：页面读 `ai:tool:list`（菜单既有权限），所有「配置授权 / 去授权 / 批量授权 / 保存」按钮与操作项统一受 `ai:tool:edit` 控制（复用现有 `v-access:code` 与权限常量模式）。无权限时隐藏写入口，只读浏览角色授权详情（抽屉可只读打开查看详情页签）。
- **i18n**：
  - 先写词条再写引用（`check:i18n-keys` 按 diff 校验）。
  - 工具页专用文案放 `frontend/packages/foundation/src/i18n/langs/zh-CN/pages/ai/tool.json` 与 `en-US` 同名文件，命名空间 `pages.ai.tool.*`。
  - `@mud/ui` 共享组件**严禁**引用 `pages.ai.tool.*`：共享组件通用词优先复用 `pages.common.*` 与 `component.*`（均属于 `core` 命名空间），确需新增的通用词（如 `clearFilters`、`noFilteredResults`、`loadFailedRetry` 等）先补入 `pages/common.json` / `component.json` 的中英文文件，并用 `pnpm check:i18n-namespaces` 验证归属 `core`。
  - 清理本方案不再使用的旧词条（`sourceBuiltin/sourceBusiness/sourceMcp/sourceMcp`、`type`、`grantRequired`、`visibleScope`、`allLoggedInUsers`、`roleSeparator`、`grantHint` 等），删除前全局 Grep 确认无其他页面引用（语言包 key 若被其它包引用不得误删），保持 `check:i18n` 无冗余报错。
- **字典硬编码门禁**：`categoryCode` 为后端固定枚举代码，不是后端可配置字典。选项数组通过 `t()` 生成 label（不在 TS 数组里写死中文），避免 `*Options` 变量命名触发硬编码扫描；若 `check:dict-hardcode` 仍拦截，必须在 `frontend/scripts/dict-hardcode-allowlist.json` 登记具体文件与理由（「AI 工具目录来源为后端代码固定枚举 categoryCode，非数据库字典」）并跑脚本验证通过。
- **组件预算**：`ai/tool/` 目录纳入 `frontend/scripts/component-budgets.json` 的 `watchedRoots` 并按默认预算约束（SFC ≤ 600 行、`<script setup>` ≤ 250 行、TS ≤ 350 行），不新增 exempt/baseline 规避；`ai/tool/index.vue` 仅保留视图编排与子组件接线（当前 212 行 / 脚本 67 行，目标 SFC < 400 行、`<script setup>` < 180 行），拆出 `use-tool-page.ts` + `use-tool-batch.ts` + `tool-query-sync.ts`（状态、批量与筛选 URL 同步）、`tool-table.vue`、`tool-card-grid.vue`、`tool-filter-bar.vue`、`tool-grant-drawer.vue`、`role-tool-assignment.vue` + `use-role-tool-assignment.ts`、`tool-detail-panel.vue`，纯函数按领域拆入 `tool-filter.ts`、`role-assignment-model.ts`、`tool-labels.ts` 便于单测。不把大段 CSS 或按钮分支堆进 `index.vue`。共享 `@mud/ui` 新文件同样控制在默认预算内。

***

## 6. 共享卡片基座与事务文档治理方案（`@mud/ui`）

### 6.1 `EntityCard` 重构（`packages/ui/src/ui/business/entity-card/`）

#### 1. 文件与导出边界（尊重现有插槽型 API，不做无用参数化改写）

核对 `entity-card.vue:11-54`：当前 `EntityCard` 是**插槽型组件**（`#tags`、`#corner`、`#identity`、`#subtitle`、`#preview`、`#meta`、`#actions`），Props 为 `accent / description / icon(string) / selected / subtitle / title / tone`。其中 `#tags` 在模型卡等页面承载交互控件（如 Checkbox 标签），**不能强行改成纯文本 `tags` 数组 prop**。

因此：

- 目录内新增 `card-actions.vue`、`card-action-types.ts`（以及纯文本标签截断助手 `tag-overflow-group.vue`），统一从 `entity-card/index.ts` 导出，并核对 `ui/business/index.ts` 与 `packages/ui/package.json` 现有 `./business/entity-card`、`./business` 子路径导出覆盖情况（按既有导出模式追加，不改 `exports` 映射结构、不新增子路径 key）。
- **删除光晕三件套**：删除 `entity-card.vue` 中的 `accent` prop、`tone` prop、`TONE_CLASS`/`surface` 计算属性与两个 `<span aria-hidden="true">` 光晕节点（第 57-68、80-90 行）；删除 `entity-card/index.ts:3` 对 `EntityCardTone` 的导出并删除 `types.ts`（若该文件只定义 `EntityCardTone`），同步清理全部传 `tone`/`accent` 的调用方。Grep 全仓库确认 `EntityCardTone` 无残留。
- **保留 `selected` prop**（勾选边框高亮，用于跨卡片/列表共享勾选态）与现有 `icon?: string`（iconify 名称字符串）、`title` / `subtitle` / `description` 类型不变，避免无意义迁移字符串图标调用方式。

#### 2. 布局顺序与字段对齐（一步到位）

`EntityCard` 新模板结构：

1. **身份行（置顶）**：`<slot name="identity">` 默认渲染图标块（`icon`）+ 标题（`title`）/ 副标题（`subtitle` 或 `#subtitle`）+ 右侧 `<slot name="corner">`（用 `ml-auto shrink-0` 吸右）。原来与 `tags` 同排且压在身份区上方的 `#corner` 移到这里，让工具名/模型名第一时间被看到。
2. **标签行（可选，位于身份行之下）**：`<div v-if="$slots.tags" class="flex flex-wrap items-center gap-1.5"> <slot name="tags" /> </div>`。
   - 纯文本标签列表统一使用新助手 `TagOverflowGroup`（Props：`items: { key: string; label: string; color?: string }[]`、`max?: number` 默认 3；超出渲染 `+N` 标签并挂 antdv `Popover` 展示剩余项）。文档卡等纯标签场景直接改用它控制上限。
   - 交互式标签场景（如模型卡勾选框）保留自定义 `#tags` 插槽，但业务需自行控制展开行数或放折叠 Popover，不得无界平铺撑高卡片。
3. **描述或预览**：`description`（保持 `line-clamp-2 text-xs leading-5`）或 `<slot name="preview">`，二者二选一逻辑保持现状。
4. **底部吸底组（meta + actions 一起吸底，消灭中间错位空白）**：外层包 `<div v-if="$slots.meta || $slots.actions" class="mt-auto flex flex-col gap-2.5">`：
   - `#meta` 容器改为 `<div class="flex flex-col gap-1.5 border-t pt-2 text-xs" :style="metaStyle">`，通过 CSS 变量 `--entity-card-label-width`（来自可选新 prop `metaLabelWidth?: string`，默认 `'72px'`）控制标签列宽，替换死写的 `grid-cols-[64px_minmax(0,1fr)]`（原第 139 行）。
   - 同步微调 `entity-card-field.vue` 根布局为 `grid`，`grid-template-columns: var(--entity-card-label-width, 72px) minmax(0, 1fr)`，标签列 `whitespace-nowrap`，值列保持原截断/tooltip 行为。因为 `EntityCardField` 根节点自行使用相同 CSS 变量分列，多行 `EntityCardField` 在 flex 纵向容器中依然严格对齐（改动仅限 `entity-card-field.vue` 根 class/style，不影响其 Props 与插槽）。
   - `#actions` 容器为 `<div class="flex items-center justify-end border-t pt-1.5"> <slot name="actions" /> </div>`（去掉原容器多余的 `mt-auto` 由外层组统一控制）。
- 卡片根样式保持 `Card` 包裹与 `body` flex column `height: 100%`，保留 `:class="selected ? 'border-primary' : ''"` 选中态；悬浮只保留边框色过渡，无光晕放大动画。

#### 3. 动作组件 `CardActions` 与动作单一来源

- 数据结构：
  ```ts
  export interface CardActionItem {
    key: string;
    label: string;
    icon?: Component;
    danger?: boolean;
    disabled?: boolean;
    loading?: boolean;
    hidden?: boolean;
    confirmTitle?: string; // 有值时点击先弹 Modal.confirm 确认再执行 onClick
    confirmContent?: string; // 确认弹窗正文，缺省复用 confirmTitle
    onClick: () => void | Promise<void>;
  }
  ```
- `CardActions` Props：`items: CardActionItem[]`、`maxInline?: number`（默认 `3`，含义为平铺按钮最大数量，超出收进「更多」）、`moreText?: string`（默认 `t('pages.common.more')`）。
- 行为规则：
  1. 先过滤 `!hidden`，保留 `disabled` 项在可见区（禁用态有信息意义；但业务侧对内置工具的「配置授权」直接传 `hidden: true`）。
  2. 前 `maxInline - 1` 项平铺为链接型/小按钮（复用 `ActionButton` 或统一样式的 antdv Button `type="link" size="small"`，全系统选定一种避免混用），**最后一项平铺位优先留给最后一个非危险主操作（如「配置授权」「编辑」）或按声明顺序**——为简单可预期，采用**固定按声明顺序取前 `maxInline - 1` 个平铺，其余全部进「更多」**，调用方把最重要动作放数组前部。这样规则完全确定、测试易写。
  3. 「更多」按钮使用 antdv `Dropdown` + `Menu`，菜单项支持 `danger`、图标与 `disabled`；点击菜单项若配置了 `confirmTitle` 则打开确认弹窗（确认按钮红色 `okType: 'danger'` 当 `danger=true`），确认后才执行 `onClick`。删除类动作通过工厂函数设置 `key: 'delete'` 或显式传 `confirmTitle`。
  4. 容器样式 `display: flex; align-items: center; justify-content: flex-end; flex-wrap: nowrap; min-width: 0; overflow: hidden`，但按钮区有平铺数量硬上限，在 320px 宽度 + 常见中文 2～4 字按钮标签下数学上不会溢出（`maxInline` 默认 3，即 2 个平铺按钮 + 「更多」，宽度约 `64 + 64 + 56 + gaps ≈ 200px`）；若标签超长，按钮 label 自身 `max-width: 96px` 省略并由 `title` 兜底。相比 `ResizeObserver` 动态测宽隐藏，**固定槽位数上限更稳定、无闪烁、无测试环境不可测问题**。因此共享 `CardActions` 不引入 ResizeObserver 测宽逻辑，文档本地 `use-toolbar-overflow.ts` 直接删除（其调用方改用 `CardActions`）。
- **动作定义单一来源（消除卡片/表格模板重复）**：各业务页在 `data.ts` / `actions.ts` 中导出 `createXxxActions(row, handlers): CardActionItem[]`（结合权限常量或页面传入的 `canEdit/canDelete` 布尔计算 `hidden`），表格操作列插槽同样遍历/复用该数组渲染（表格可用现有操作渲染函数适配 `CardActionItem`）。模型、智能体、自动任务等目前卡片和表格各写一份按钮模板的页面，迁移时同步收敛到同一工厂函数。

### 6.2 `CardViewPanel` 重构（`card-view-panel.vue`）

#### Props 与事件（新签名）

```ts
interface CardViewPanelProps {
  rows: unknown[];
  total?: number;              // 默认 rows.length；local/server 分页均传真实总数
  pageNum?: number;            // v-model:page-num
  pageSize?: number;           // v-model:page-size
  pageSizeOptions?: number[];  // 默认 [12, 24, 48]
  rowKey?: string;             // 默认 'id'，供批量勾选定位主键
  hideOnSinglePage?: boolean;  // 默认 false；数据治理列表建议始终显示总数与分页器
  status?: 'loading' | 'success' | 'error'; // 默认 success；刷新保留快照用 refreshing prop
  refreshing?: boolean;        // 后台静默刷新中，保留快照并显示细进度/图标旋转
  errorMessage?: string;
  filtered?: boolean;          // true 时显示「筛选无结果 + 清空筛选」，false 显示默认空态
  emptyText?: string;
  gridMinWidth?: number;       // 默认 300（px）
}
// emits:
// 'update:pageNum' | 'update:pageSize' | 'retry' | 'clearFilters' | 'cellClick'（可选，不强制卡片点击走 panel）
```

#### 布局与行为

- 面板根：`display: flex; flex-direction: column; min-height: 0; flex: 1; overflow: hidden`（与外层 `Page auto-content-height` 配合）。
- 顶部：可选 `#header` 插槽（放结果计数/分组切换/批量条）与顶部 2px 细加载进度条（`refreshing` 时显示，无跳变）。
- 中部滚动区：唯一的滚动容器 `min-height: 0; flex: 1; overflow-y: auto; padding: 12px`：
  - `status === 'loading' && rows.length === 0`：渲染 `pageSize`（上限取 12）个卡片骨架屏（`Skeleton` 组件）。
  - `status === 'error' && rows.length === 0`：渲染错误态块（图标 + `errorMessage` + 「重试」按钮 emit `retry`）。若 `status === 'error' && rows.length > 0`（快照后刷新失败），保留卡片并在顶部显示可关闭警示条「刷新失败，当前展示上次结果 \[重试]」。
  - 正常且有数据：卡片容器 `<div class="card-grid"> <slot v-for="(row, i) in rows" :key="getRowKey(row)" name="default" :record="row" :index="i" /> </div>`。为减少 7 个消费方模板改动，**保留现有默认插槽名 `default` 与插槽参数名 `record`**（现有 `card-view-panel.vue:43-47` 即 `default(props: { record: T })`，并保留 `#empty` 插槽覆盖默认空态）。栅格 CSS 用 `grid-template-columns: repeat(auto-fill, minmax(min(100%, v-bind(computedGridMinWidth)), 1fr))`，不再写死 `grid-cols-1 sm:grid-cols-2 lg:grid-cols-3 2xl:grid-cols-4`（原 `card-view-panel.vue:30`）。原 `gridClass` prop 移除并迁移消费方。
  - 正常但 `rows.length === 0`：优先渲染 `<slot name="empty" />`（保留现有扩展点），未提供时渲染 antdv `Empty` + 文案；当 `filtered` 为 true 时在 Empty 下方额外显示「清空筛选」按钮并 emit `clearFilters`。
- 底部固定分页（**移出滚动区**）：当 `!hideOnSinglePage || computedTotal > pageSize` 时渲染 `shrink-0 border-t px-3 py-2` 容器，内嵌 antdv `Pagination`：
  - `:current="pageNum"`、`:page-size="pageSize"`、`:total="computedTotal"`、`:page-size-options="pageSizeOptions.map(String)"`、`show-size-changer`、`show-quick-jumper`、`:show-total="total => t('pages.common.totalCount', { total })"`（`totalCount` 词条若 `pages/common.json` 没有则先补中英文再加入；`component.json` 若已有分页总条数词条优先复用）。
  - `@change` 与 `@show-size-change` 统一回调：页大小变化时 emit `update:pageSize` 与 `update:pageNum(1)`（先更新 pageSize 再归一 pageNum 至 1），翻页时 emit `update:pageNum`。
  - 删除原手写 `<Space><Button>上一页...{{cardPage}}/{{totalPages}}...下一页` 模板、`totalPages` prop（原 `card-view-panel.vue:24-25,34`）以及 `next`/`prev` emits（原 38-41 行），全部改由标准 `Pagination` 与 `v-model:pageNum` / `v-model:pageSize` 承担；`loading?: boolean` prop 移除并改用 `status` / `refreshing`（同步迁移所有消费方传入的 `:loading`）。

### 6.3 `useDualViewList` 重构（`packages/ui/src/ui/grid/use-dual-view-list.ts`）

#### 设计目标

单一查询/分页/排序/选中状态源；受控视图切换（先快照后切）；支持本地全量模式消除重复全量请求；保留 vxe `proxyConfig` 适配能力；显式错误状态。

#### 接口签名（复用既有类型名，禁止在共享包引用应用的 `ID` 别名）

核对现有 `use-dual-view-list.ts:6-45` 已导出：`DualViewMode = 'card' | 'table'`、`DualViewPage<T>`（分页结果 `{ rows?, total? }`，**不能同名复用为页码参数类型**）、`DualViewPageParams`（页码参数 `{ pageNum, pageSize }`）、`DualViewTableActions`（`{ refresh, search? }`）、`UseDualViewListOptions<T>`（卡片取数函数名是 `fetch(query)`，配合 `buildQuery(values, page)`）。新签名在此基础上演进，键类型用包内局部 `RowKey = string | number`（`@mud/ui` 严禁 import 应用 `@/api/common` 的 `ID`）：

```ts
export type RowKey = string | number;

// 扩展既有 DualViewTableActions，保留原 refresh / search 签名
export interface DualViewTableBridge extends DualViewTableActions {
  /** 按指定筛选与页码驱动 vxe 查询（内部设置 pager 当前页/条数后 commitProxy） */
  queryAtPage?: (
    values: Record<string, unknown>,
    page: DualViewPageParams,
  ) => Promise<void> | void;
  /** 切视图前读取表格当前页码/条数（在表格 DOM 销毁前调用） */
  getPage?: () => DualViewPageParams | undefined;
  /** 读取表格当前勾选行主键 */
  getCheckedKeys?: () => RowKey[];
}

interface DualViewBaseOptions<T> {
  defaultView?: DualViewMode;
  persistKey?: string;
  pageSize?: number;            // 默认 12，卡片与表格共用同一页大小与 pageSizeOptions
  pageSizeOptions?: number[];   // 默认 [12, 24, 48]，同步合并进表格 pagerConfig
  localFilter?: (rows: T[], query: Record<string, unknown>) => T[];
  onError?: (error: unknown) => void;
  onViewChange?: (mode: DualViewMode) => void;
  table?: DualViewTableBridge;
  buildQuery?: (
    values: Record<string, unknown>,
    page: DualViewPageParams,
  ) => Record<string, unknown>;
}

// 判别联合强制二选一：本地全量模式传 listAll（不带 fetch），远端分页模式传 fetch（不带 listAll）
export type UseDualViewListOptions<T> = DualViewBaseOptions<T> &
  (
    | { fetch: (query: Record<string, unknown>) => DualViewPage<T> | Promise<DualViewPage<T> | undefined> | undefined; listAll?: never }
    | { listAll: () => Promise<T[]>; fetch?: never }
  );
```

#### 状态与核心行为

- **统一状态**：`viewMode`（内部 ref，组件模板通过 `:model-value` + `setViewMode` 使用）、`page = reactive<DualViewPageParams>({ pageNum: 1, pageSize: options.pageSize ?? 12 })`、`currentValues = ref<Record<string, unknown>>({})`、`cardRows`、`cardTotal`、`status = ref<'idle'|'loading'|'success'|'error'>('idle')`、`refreshing = ref(false)`、`error = ref<unknown>(null)`、`selectedKeys = ref<RowKey[]>([])`。
  - 删除独立 `cardPage`；`loading` 改为 `computed(() => status.value === 'loading')` 只读计算属性供兼容调用点读取（并在迁移中直接改用 `status`）。`pageSize` 初始值同时同步给表格 `pagerConfig`（页面展开合并 composable 导出的 `tablePagerDefaults`）。
- **本地全量模式（提供 `listAll` 时）**：
  - 内部 `allRows = shallowRef<T[]>([])` 与 `loadedOnce = false`。
  - `ensureLoaded(force = false)`：仅当 `!loadedOnce || force` 时调用 `await options.listAll()` 拉全量写入 `allRows` 并置 `loadedOnce = true`。初始进入页面或首次需要数据时调用它，后续**筛选变化、翻页、改页大小、切视图一律只走内存切片，不调用 `listAll`**。
  - `computeLocalSlice()`：调用 `options.localFilter?.(allRows.value, currentValues.value)`（未传则原样）做筛选/排序，得到 `filtered`；当 `total > 0` 且 `page.pageNum > Math.ceil(total / page.pageSize)` 时自动将 `page.pageNum` 收敛到末页；切片后写入 `cardRows` 与 `cardTotal`。
  - 表格在本地模式下的数据加载：页面 `gridOptions.proxyConfig.ajax.query`（沿用现有 vxe proxy 包装结构）改为先 `await ensureLoaded()` 再返回 `computeLocalSlice()` 对应页数据——**即便 vxe proxy 因分页器事件自行触发 query，也只是内存切片，不会发出 HTTP 请求**。这样无需推翻 vxe proxy 就能保证本地模式零冗余网络请求。
- **`setViewMode(next: DualViewMode)`**（受控唯一入口，删除原 `watch(viewMode, ...)` 的取数副作用）：
  1. 若 `next === viewMode.value` 直接返回。
  2. **在修改 `viewMode.value` 之前**调用 `options.table?.getPage?.()`（若当前为 table 模式且提供），把返回的真实页码/页大小写回 `page`；同时若提供 `getCheckedKeys` 则同步 `selectedKeys`（解决 `v-if` 已销毁表格后再从 `tableRef` 读值得到 `undefined` 的时序缺陷）。
  3. 赋值 `viewMode.value = next` 并触发 `options.onViewChange?.(next)`（保留原回调用于非状态类通知；各页原用于清空 `checkedRows` 的逻辑全部删除）：
     - 目标为 `card`：本地模式直接 `computeLocalSlice()`；远端模式调用一次 `loadCards()`（用 `fetch(buildQuery(currentValues, page))`）。
     - 目标为 `table`：本地模式通过 `nextTick` 后触发表格内存刷新或直接由挂载的 proxy `ajax.query` 读取 `computeLocalSlice()`；远端模式调 `options.table?.queryAtPage?.(currentValues.value, { ...page }) ?? options.table?.refresh()`（在 `nextTick` 表格重挂载后执行，保证页码与筛选按共享 `page` 应用一次）。
  4. 所有页面的 `<ViewModeSwitch v-model="viewMode" />` 改为 `<ViewModeSwitch :model-value="viewMode" @update:model-value="setViewMode" />`（`ViewModeSwitch` 自身保持标准 `modelValue` / `update:modelValue` 契约不改）。
- **搜索与重置**：`handleSearchSubmit(values)` 更新 `currentValues`、重置 `page.pageNum = 1`；本地模式 `computeLocalSlice()`（表格在 table 模式时用 `search` 触发一次内存 proxy 刷新）不发远端请求；远端模式按当前视图触发一次查询。`resetSearch` 同理。
- **选中状态共享**：导出 `selectedKeys`、`toggleSelection(key, checked)`、`setSelection(keys)`、`clearSelection()`、`isSelected(key)`，替代原本各页各自维护的 `checkedRows` 裸数组；卡片以 `:selected="isSelected(rowKey)"` 传给 `EntityCard`（保留其原有 `selected` prop），勾选框点击调 `toggleSelection`；表格勾选事件同步到 `selectedKeys`。
- **分页事件**：`handleCardPageChange`（供 `CardViewPanel` `v-model:pageNum` / `v-model:pageSize` 更新后调用，或直接用统一 `setPage(pageNum, pageSize)` 方法）：更新 `page`，本地模式 `computeLocalSlice()`，远端模式加载当前视图数据；`handleTablePageChange(page)` 只负责把表格自身分页事件写回共享 `page`（不重复请求，vxe 自身已发起查询）。
- **加载、静默刷新与错误**：
  - `refresh(options?: { silent?: boolean })`：非静默且无快照时 `status = 'loading'`；`silent: true` 时只置 `refreshing = true` 保留 `cardRows` 快照。
  - 本地模式调用 `ensureLoaded(force: true)` 强制重拉全量（手动刷新或保存授权后静默对账）后 `computeLocalSlice()`；远端模式按当前视图重查（若当前为 table 视图则调用 `table.refresh` 并在表格数据回调里同步快照，或工具页这类本地模式主导页面无需处理远端双分支细节）。
  - 成功：`status = 'success'`、`error = null`；失败：`status = 'error'`、`error = e` 并调用 `options.onError?.(e)`（由业务页用专用 `loadFailed` 词条提示），`finally` 复位 `refreshing = false`。`CardViewPanel` 根据 `status` 与 `rows.length` 自动决定显示骨架屏、错误块还是保留快照警示条。

### 6.4 事务与工程文档同步修正（消除文档漂移）

同一次提交中修改以下文档（不新增代码接口）：

1. 根 `AGENTS.md:88` CQRS/事务条款中事务子句改为：
   - 「`ICommand` 命令默认由 `TransactionPipelineBehavior` 开启数据库事务（`BeginAsync`→`next`→`CommitAsync`，异常回滚；无需事务的命令实现 `INonTransactionalCommand` 退出，仅允许纯内存或外部 I/O 用途）；所有 `ICommand<>` 具体类型必须在 `backend/tests/MudAdmin.ArchTests/CommandTransactionInventory.json` 的 `Commands` 中登记 `Category`（`Transactional`/`PureMemory`/`ExternalIo`/`PerItemTransaction`）与 `Reason`，`INonTransactionalCommand` 实现集合必须与非 `Transactional` 条目精确一致，且旧 `ITransactionalCommand` 类型禁止残留（`CommandTransactionInventoryTests` 守护）。事务作用域内禁止对同一 UoW 并发执行 SQL（`FreeSqlUnitOfWork` 抛 `ConcurrentUowUsageException`）。」
2. `backend/AGENTS.md:92`「事务命令」条目同步改为上述事实描述（补充 `BeginAsync`/`CommitAsync`/`RollbackAsync` 由 `IUnitOfWork` 端口执行、回滚失败只记录日志不覆盖原异常，见 `TransactionPipelineBehavior.cs:40-57`），并把第 52 行括号列表中的 `ITransactionalCommand` 替换为 `INonTransactionalCommand`、`ICompensatingCommand` 等真实存在的接口。
3. `backend/AGENTS.md:92` 补偿描述保留并精确化：`ICompensatingCommand` 真实存在，语义为「事务回滚后由外层 `CompensationBehavior` 调用 `CompensateAsync(CancellationToken.None)`，补偿失败只记录日志、不替换原始异常」（证据：`backend/framework/MudAdmin.Application/Behaviors/CompensationBehavior.cs:9-12,28-35`；管道外层注册顺序见 `ApplicationExtensions.cs:88-90`）。只需删除「必须实现 `ITransactionalCommand` 才开事务」的错误前提。
4. `docs/需求说明-05-AI.md` 修改 `FR-6.16` 并新增需求条目（见 §6.5）。根 `AGENTS.md` 修订属于项目根协作文档维护规则明确要求的「子文档与代码不一致时在同次改动修正」。

### 6.5 需求基线修订（`docs/需求说明-05-AI.md`）

- **修订 `FR-6.16`（保留编号，更新正文）**：
  - 保留卡片/表格双视图与内置工具无可用授权入口的规则；明确「首次进入默认卡片视图，记住用户上次选择的视图偏好」；卡片与表格共享同一筛选条件、排序、分页页码、页大小与勾选集合。
  - 「工具标识」明确对应稳定运行时调用名 `name`；内部授权键 `toolKey` 标注为「授权键」仅在详情展示。
  - 内置卡不显示授权按钮；其他来源显示统一授权状态（免角色授权 / 仅超级管理员 / 已授权 N 个角色）与失效角色授权提示。
- **新增需求条目**（接在现有 `FR-6.17` 之后）：
  - `FR-6.18`（来源与筛选完备性）：工具目录按 `categoryCode` 提供 8 类来源筛选与计数，支持即时关键词搜索、互斥授权状态筛选（全部/仅超管/已授权角色/含失效授权/免角色授权）、效果筛选与排序；筛选变化对本地全量数据即时生效，不得要求点击「查询」或重新请求全量接口。
  - `FR-6.19`（角色目录与批量授权契约）：角色授权选择支持按名称/编码服务端搜索与分页，不依赖 `system:role:list` 权限，无固定前 200 个角色上限；写授权前服务端必须校验新增角色存在且启用；提供事务内原子执行的批量差集授权接口，支持增量添加/移除角色，禁止跨工具覆盖式抹平既有角色授权；清理已停用/已删除角色的残留授权不纳入有效角色计数。
  - `FR-6.20`（按角色批量配置与变更预览）：授权页支持「按角色批量配置」视角，展示目标角色已有授权工具的勾选态与差异摘要（新增/移除数量与明细），一次保存原子提交；单工具授权抽屉展示角色增删 diff、明确「仅超级管理员」选项与未保存关闭确认，并展示生效链路前提说明。
  - `FR-6.21`（共享卡片规模化交互基线）：业务卡片不得使用无信息装饰光晕；标签默认最多显示 3 个并提供 `+N` 展开，操作按钮平铺超过上限必须收纳至「更多」菜单且危险操作需确认；卡片面板必须具备加载骨架、错误重试、初始空与筛选空区分、标准分页器（总数/页大小/页码跳转）及唯一内部滚动区。
- **更新验收口径（对应原第 295 行附近验收清单）**：
  - 把「内置工具不出现可用的授权入口」补充明确为「内置工具卡片与表格均不渲染授权按钮（包括置灰态）」；
  - 增加全 8 来源可筛、`roleGrants` 三态与 >200 角色搜索、批量授权回滚原子性、双视图切换零重复请求与选中保持、320px 卡宽动作不溢出的验收条目。

### 6.6 消费方迁移清单（全量一次改完，不留孤儿）

| 消费方文件                                                                                                                              | 当前用法与问题                                                                        | 迁移要求                                                                                                                                                  |
| ---------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------ | ----------------------------------------------------------------------------------------------------------------------------------------------------- |
| `frontend/admin/src/views/ai/tool/*`                                                                                               | 本方案主战场                                                                         | 按 §5 全量重写；`listAll` 本地模式；`persistKey: 'ai-tool'`；共享 `selectedKeys`                                                                                    |
| `frontend/admin/src/views/ai/model/index.vue` + `ai-model-card.vue`                                                                | 已有 `persistKey`；卡片内 4 按钮 + 勾选框 + 开关；与表格操作重复维护                                  | 改用 `setViewMode`；动作数组 `createModelActions(row)` 与表格共享；保留模型状态开关与连通测试入口（可放卡片右上次级区或平铺首动作，确保卡片/表格动作一致）                                                    |
| `frontend/admin/src/views/ai/agent/index.vue` + `ai-agent-card.vue`                                                                | 6 个操作按钮（编辑配置/编排/版本记录/发布/启停/删除）横向溢出                                             | 改用 `CardActions`（`maxInline=3`，「编辑配置/发布」优先平铺，其余进「更多」并带确认）；收敛 `createAgentActions`                                                                     |
| `frontend/admin/src/views/ai/skill/index.vue` + `ai-skill-card.vue`                                                                | 全量拉取再 slice 却每次翻页重拉；`onViewChange` 清空 `checkedRows`（`skill/index.vue:122-126`） | 启用 `listAll` 本地缓存模式；移除清空勾选逻辑；共享分页 `page` 与 `selectedKeys`                                                                                             |
| `frontend/admin/src/views/ai/prompt/index.vue` + `ai-prompt-card.vue`                                                              | `onViewChange` 清空勾选（`prompt/index.vue:144-148`）；4 行预览撑高度差；4 个操作按钮              | 移除清空勾选逻辑；预览保留但 meta 吸底；动作收敛为 `CardActions`                                                                                                            |
| `frontend/admin/src/views/ai/auto-task/index.vue` + `auto-task-card.vue`                                                           | 全量拉取再 slice（`index.vue:148-153`）；5 个操作按钮不换行                                    | 启用 `listAll` 本地缓存模式；5 个动作收敛 `CardActions`（保留立即执行/启停等核心动作语义与确认弹窗）                                                                                      |
| `frontend/admin/src/views/ai/agent/composables/use-agent-options.ts` + `agent/__tests__/agent-edit-page.test.ts`                  | 读取 `getAiToolList()` 的 `item.roleIds` 判断 `granted` 与 `grantedSkillToolKeys`（评审补充，原清单遗漏） | 改为 `roleGrants.some((g) => g.state === 'enabled')`；同步测试夹具为新字段结构                                                                                    |
| `frontend/admin/src/views/document/list/components/DocumentCardGrid.vue`、`document/list/document-card-actions.vue`、`document/list/use-toolbar-overflow.ts` 及 `document/list/__tests__/document-card-actions.test.ts` | 文档卡自定义卡片壳带装饰光斑（未用 `EntityCard`）；全量渲染所有标签；本地 `use-toolbar-overflow.ts` 溢出逻辑（位于 `views/document/list/` 而非 `components/`） | 标签渲染限制为最多 3 个 + `+N` Popover（含知识库导入标签合并计数或分两行且各自设上限，保持卡片总高度稳定）；动作区改接共享 `CardActions`；**删除 `use-toolbar-overflow.ts` 及对应专属单测**，删除前 Grep 确认所有引用方已迁移 |

**删除演练核对项（执行者交付前必须逐项自查）**：

- Grep `EntityCardTone`、`TONE_CLASS`、`tone` 与 `accent`（仅限 `EntityCard` 相关上下文）确认类型、`types.ts`、Props 及全部传参方无残留引用导致 `vue-tsc` 失败。
- Grep `useToolbarOverflow` 确认函数文件与测试已删除且无 import。
- Grep `useDualViewList` 所有调用方均已改为 `setViewMode` 与新选项签名，没有残留直接写 `viewMode.value =` 绕过状态桥接的地方。
- Grep `AiToolListResult` / `roleIds`（在 `views/ai/tool` 范围）确认不再读已删除字段；旧 i18n key 清理无孤儿引用。
- 更新 `frontend/scripts/component-budgets.json` 基线条目时遵循既有流程（优先拆分文件满足默认预算，不靠放宽基线逃避）。

***

## 7. 实施顺序与分批提交建议（不提交代号到 Git 日志）

项目未发布、推荐一次性完整交付；按以下依赖顺序编码（不要按阶段留半截接口上线）。若代码提交需要分批以保持评审可读性，遵循用户既有偏好：**分批 commit、提交日志不写 PRD 编号/开发代号**，且按依赖先后推送/合入，最后一批之后全量门禁必须通过（中间批只提交后端或独立基座时确保该批自身 `dotnet build` 可通过，避免把前端引用未合并字段的代码拆进同一批之前）。

1. **批次 A（后端契约、角色端口与批量授权）**
   - 改 `AiToolKeys`/`AiToolCategories`、`AiToolDescriptors`（`EffectKind`/`GroupKey`/`GroupName` 属性）、`McpToolSource`、`AiToolDtos`、`AiToolCommands`、`AiToolQueries`、`IAiToolGrantProvider`、`AiToolGrantRepository`、`ISystemDirectory`/`RoleDirectory`/`SystemDirectory`、`AiToolHandlers.cs`、`AiToolController.cs`。
   - 更新 `CommandTransactionInventory.json`；补后端单元/集成测试；执行 `-UpdateBaseline` 更新并审查 OpenAPI 契约基线。
   - 提交说明示例（中文、无代号）：`feat: 完善AI工具授权来源与角色批量授权接口`。
2. **批次 B（共享卡片组件与双视图状态机 + 全量业务迁移）**
   - 改 `@mud/ui` 的 `EntityCard`、`CardActions`、`CardViewPanel`、`useDualViewList` 及导出；补齐 `core` 命名空间通用词条。
   - 一次性迁移 model / agent / skill / prompt / auto-task / document 卡片，删除旧光晕、旧动作模板与文档本地 `useToolbarOverflow`。
   - 补充/更新共享包测试与各页测试。
   - 提交说明示例：`refactor: 统一卡片信息层级、动作收纳与双视图状态管理`。
3. **批次 C（AI 工具授权页产品交互重构 + 文档与语言包收口）**
   - 重写 `views/ai/tool`（筛选栏、卡片、授权抽屉、按角色配置、增量批量弹窗、详情面板、纯函数过滤模块），更新 `model.d.ts` 与 `api/ai/tool/index.ts` 新增接口函数。
   - 更新 `zh-CN` / `en-US` 的 `pages/ai/tool.json`（并在 `check:dict-hardcode` 需要时登记豁免理由）。
   - 修订 `docs/需求说明-05-AI.md`（FR-6.16、FR-6.18～FR-6.21 与验收条目）、根 `AGENTS.md` 与 `backend/AGENTS.md` 事务条款。
   - 更新工具页测试并运行全部门禁。
   - 提交说明示例：`feat: 重构AI工具授权视图并支持按角色批量配置`。

***

## 8. 测试设计与门禁清单

### 8.1 后端测试（全部要求可离线执行的标 `Category=Component`）

1. **既有测试更新**：`backend/tests/MudAdmin.IntegrationTests/AI/AiToolCatalogTests.cs`（当前 `[Trait("Category", "Component")]`，NSubstitute 桩测 `SaveAiToolGrantCommand`）：
   - Handler 新增 `ISystemDirectory` 构造参数后同步更新桩构造；为 `GetEnabledRoleIdsAsync` 设置默认返回传入 ID（或按用例返回子集）。
   - 新增用例：保存不存在的角色 ID / 停用角色 ID 抛 `ServiceException` 且**不调用** `grants.ReplaceAsync`；合法角色正常保存。
2. **批量 Handler 校验测试（离线 `Category=Component`，放 `AiToolCatalogTests.cs` 或同目录新测试类，NSubstitute 桩 `IAiToolCatalog`、`IAiToolGrantProvider`、`ISystemDirectory`）**：
   - 同一 item 原始 `add` 与 `remove` 含交集、含 `roleId <= 0`、空 `Items`、超过 100 个工具或超总行数护栏 -> 抛 `ServiceException` 且**完全不调用** `grants.ApplyDeltasAsync`。
   - 混入内置工具（`RequiresGrant=false`）、未知/已下线 `toolKey` -> 抛异常且不调用仓储写方法。
   - `addRoleIds` 含停用/不存在角色 -> 拒绝且不调用仓储；`removeRoleIds` 含已删除/停用角色 -> Handler 放行并调用 `ApplyDeltasAsync`。
   - 多条相同 `toolKey` 合法请求在 Handler 内正确合并为一条 `AiToolGrantDelta` 传入仓储。
3. **仓储差集与事务原子性集成测试（SQLite 真实库，使用项目既有离线 SQLite 测试夹具并标 `[Trait("Category", "Component")]`，禁止用 `if (!ready) return;` 假装通过）**：
   - **差集幂等与计数**：预置工具 A（已授角色 1）、工具 B（已授角色 2），执行「A 移除 1 加 2、B 加 3」后，断言返回 `ChangedToolCount=2` 且数据库恰好剩 A:{2}、B:{2,3}；紧接着原样再执行一次，断言返回 `ChangedToolCount=0, AddedCount=0, RemovedCount=0` 且不产生重复行。
   - **重复行自愈与孤儿清理**：直接向表插入同 `(toolKey, roleId)` 重复行及孤儿 `roleId` 行，调用 `ApplyDeltasAsync` 的 `removeRoleIds` 后全部物理删除。
   - **事务回滚验证（测默认事务管道真实回滚）**：在测试 DI 容器内包装 `IAiToolGrantProvider` 装饰器，先调用真实仓储 `ApplyDeltasAsync` 完成删除与插入，随后故意抛出 `InvalidOperationException`；通过注入的 Mediator 发送 `ApplyAiToolGrantDeltaCommand`（走完整 `TransactionPipelineBehavior`），断言捕获到该异常且数据库中 A、B 的授权行与事务开始前**逐行一致**（既证明删除被回滚，也证明插入被回滚）。
4. **角色目录与来源映射测试**：
   - `ListEnabledRolesAsync`：过滤停用角色；`keyword` 匹配中文角色名或英文 `RoleKey`；关键字含特殊字符时括号条件正确（不因 OR 泄露停用角色）；`pageSize` 上限 100；排序稳定翻页无重项。
   - `GetAiToolListQueryHandler`：构造一个角色 ID 排在 200 名之外且存在已删除角色授权的夹具，断言返回的 `RoleGrants` 包含正确 `roleName`（不出现 `#id` 裸键）且已删除角色 `state='missing'`、停用角色 `state='disabled'`、启用角色 `state='enabled'`；`activeRoleCount` 前端只统计 `enabled`。
   - `AiToolCategories.Resolve`：遍历 `AiToolCatalog.ListAsync` 全部已注册真实目录工具，断言每个 `toolKey` 都能解析到 8 个合法 `categoryCode` 之一（特别是 `web:`、`sql:query`、`skill:read-resource`、子智能体等易漏项）。
5. **契约与架构测试**：
   - 更新 OpenAPI 基线后，`./tools/contract-gate.ps1`（含 ContractTests 与 ArchTests）全绿；新端点出现在 `resource` 组；权限基线无变化；`OperLogDeclarationArchitectureTests`、`AuthorizationArchitectureTests`、`CommandTransactionInventoryTests`、`TransactionArchitectureTests`、`DateTimeArchitectureTests`、`UsingAliasArchitectureTests`、注释门禁全部通过。

### 8.2 前端测试

1. **`@mud/ui` 共享组件单测**（`frontend/packages/ui/src/ui/business/entity-card/__tests__/`、`card-view-panel/__tests__/`、`ui/grid/__tests__/use-dual-view-list.test.ts`）：
   - `EntityCard` 与 `TagOverflowGroup`：`TagOverflowGroup` 在 `max=3` 时只渲染 3 个标签并显示 `+N` Popover；`EntityCard` 身份行（`title`/`icon`）位于 `#tags` 插槽之前，`#corner` 在身份行右侧；meta 与 actions 包在 `mt-auto` 吸底组内；DOM 中不存在 `aria-hidden="true"` 的光晕圆环节点。
   - `CardActions`：传入 6 个动作时平铺数不超过 `maxInline` 剩余位，其余进入下拉菜单；`hidden` 项不出现；配置 `confirmTitle` 的危险动作未确认前不调用 `onClick`；下拉菜单项同样保持 DOM 可达或事件可触发（测试挂载下验证触发逻辑）。
   - `CardViewPanel`：`status='loading'` 且无快照时渲染骨架；首屏 `status='error'` 渲染错误文案与重试按钮（点击 emit `retry`）；`status='error' + 已有 rows` 保留卡片并显示轻提示；`filtered=true` 空态点击「清空筛选」emit `clearFilters`；分页器包含总数与页大小选择，翻页/改页大小 emit 正确（改页大小同时把页码归 1）。
   - `use-dual-view-list.test.ts`（重写原第 129～158 行「切回卡片重新拉取」的旧断言）：
     - `listAll` 本地模式下：初次加载调用 `listAll` 1 次；连续翻页、改页大小、修改筛选、在卡片/表格间来回切换 5 次，`listAll` 调用次数**始终为 1**。
     - 先快照后切换：模拟 `table.getPage()` 返回 `{ pageNum: 3, pageSize: 12 }`，从表格调 `setViewMode('card')` 后卡片数据落在第 3 页且 `getPage` 在表格引用销毁前被调用（测试用可置空 ref 模拟 DOM 卸载顺序）。
     - 勾选共享：`toggleSelection` 后切换视图，`selectedKeys` 保持不变；搜索提交使页码归 1。
     - 错误状态：加载 reject 时 `status === 'error'` 且保留上次快照，调用 `refresh()` 成功后恢复 `success`。
2. **工具页纯函数与组件测试**（更新 `frontend/admin/src/views/ai/tool/__tests__/index.test.ts` 并新增 `tool-filter.test.ts`、`tool-grant-drawer.test.ts`、`role-tool-assignment.test.ts`）：
   - `tool-filter.ts`：8 个 `categoryCode` 均可筛出；互斥授权状态各分支正确；`invalidOnly` 只命中含 `disabled/missing` 的工具；facet 来源计数忽略来源自身筛选但保留关键词/状态筛选；`pendingFirst` 排序中失效授权排在最前；`name` 与 `toolKey` 均可被关键词命中。
   - 卡片渲染：内置卡 DOM 中只有「免角色授权」状态、无授权按钮（也无 disabled 按钮）；`roleGrants` 只有 `disabled/missing` 时显示 `已授权 0 个角色` 与失效提醒，不显示 `#id`；卡片副标题显示 `name` 并提供复制。
   - 角色选择抽屉：模拟 `roleGrants` 含停用角色，保存请求体 `roleIds` 自动剔除停用/缺失角色；切到「仅超级管理员」显示角色移除 diff 警告；未做变更时保存按钮禁用；有未保存修改关闭时弹出确认。
   - 按角色批量配置：取消勾选原有工具 + 勾选新工具后，提交给 `applyAiToolGrantDeltas` 的 `items` 只包含发生变化的工具，且 `addRoleIds`/`removeRoleIds` 只含当前角色 ID（**用例必须断言不会包含其他角色 ID，不会覆盖其他工具原角色**）。
   - 失败提示：mock `getAiToolList` reject，断言出现专用加载失败文案与重试入口，且不出现「暂无工具」文案。
   - 权限断言：无 `ai:tool:edit` 权限时批量授权与配置写入口不渲染（沿用项目测试权限注入方式）。

### 8.3 交付门禁命令（必须本地全绿）

后端（`cwd = backend/`）：

```powershell
dotnet test tests/MudAdmin.ArchTests --filter "FullyQualifiedName~Transaction|FullyQualifiedName~DateTime|FullyQualifiedName~Authorization"
./tools/contract-gate.ps1 -UpdateBaseline   # 首次更新基线用；随后必须人工审查 Baselines diff
./tools/contract-gate.ps1                   # 复核正式契约门禁（不再重写基线）
./tools/gate.ps1                            # Fast 交付门禁（构建 + 全部测试 + Category=Component）
```

前端（`cwd = frontend/`）：

```powershell
pnpm --filter @mud/ui test:unit
pnpm --dir admin test:unit src/views/ai/tool/__tests__ src/views/ai/model src/views/ai/skill src/views/ai/auto-task
pnpm lint && pnpm typecheck && pnpm test:unit
pnpm gate   # 修改了共享包组件与批量迁移消费方，追加全量构建/产物/体积检查；执行前确保 VITE_API_BASE_URL 为完整 HTTPS 地址
```

> 注意：`pnpm gate` 中的 `build:app:native` 要求预先注入完整 HTTPS 的 `VITE_API_BASE_URL`（如 `https://localhost:5001`），避免因缺少环境变量误报失败。

***

## 9. 风险清单与回退边界

| 风险                                                    | 影响                    | 缓解措施                                                                                                       |
| ----------------------------------------------------- | --------------------- | ---------------------------------------------------------------------------------------------------------- |
| 共享组件签名一次改透涉及 7 个页面，改动面大                               | 漏改某消费方导致 TS 编译失败或行为退化 | 以 `pnpm typecheck` + `pnpm check:boundaries` 强制收口；按 §6.6 清单逐文件勾选并执行删除演练 Grep；每个迁移页保留/更新原有单测                |
| `AiToolItem` 与 `AiToolListResult` 删除字段触发 OpenAPI 门禁拦截 | CI/本地契约测试红灯           | 严格走 `-UpdateBaseline` 并人工审查 diff，确认仅预期 schema 变动；不在未审 diff 情况下盲目覆盖基线                                       |
| 角色停用/已删除残留授权策略处理不当导致管理员困惑                             | 保存报错或清理范围不透明          | 采用本方案确定的唯一口径：抽屉显式提示「保存将清理 N 项失效角色授权」，提交时自动剔除失效项；后端只对合法 `enabled` 角色放行，逻辑闭环无死锁                              |
| `effectKind` 标错导致用户误判工具安全性                            | 误以为有副作用的工具是只读         | 默认 `unspecified`（不显示徽章），只对显式核实过的工具打 `read/proposal/code/network` 标签，MCP/子智能体统一 `external`；单元测试锁定映射         |
| 批量差集并发写共享 UoW 触发 `ConcurrentUowUsageException`        | 批量保存偶发失败              | 架构约束写入代码注释（仅写非显然约束）与单测：Handler 与仓储内所有数据库写操作**严格串行 `await`**，代码评审禁止 `Task.WhenAll` 包裹写库调用                   |
| 本地全量模式在 MCP 工具极多（如数千个）时全量返回变慢                         | 首屏网络/序列化压力            | 本阶段工具目录本身受注册源与 MCP 启用服务数限制（百级为主），配合 `pageSize` 本地分页渲染 DOM 节点有界；若实测全量超过 5000 条，再单独立项服务端分页，不在本期混做两套本地/远端分页逻辑 |
| 路由 query 同步导致预筛/筛选状态回环                                | 返回页面筛选被旧值覆盖           | 单一 `reactive` 筛选源 + 初始化只读一次 URL + `router.replace` 单向写回（不监听 query 反写表单）；单测覆盖路由初始化与重复导航                     |
