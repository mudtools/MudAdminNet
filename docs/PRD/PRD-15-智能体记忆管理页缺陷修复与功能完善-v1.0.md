# PRD-15 · 智能体记忆管理页缺陷修复与功能完善

| 项 | 内容 |
|---|---|
| 文档版本 | **v1.1（评审通过，已修订并落地）** |
| 编制角色 | 高级程序员 + 系统架构师（联合视角） |
| 编制日期 | 2026-12-07 |
| 适用代码 | `frontend/admin/src/views/ai/memory/index.vue`；`frontend/admin/src/api/ai/memory/index.ts`；`frontend/packages/contracts/src/ai/index.ts`；`frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/ai/memory.json`；`backend/hosts/MudAdmin.Api/Controllers/Ai/AiMemoryController.cs`；`backend/framework/MudAdmin.Application/Ai/{AiMemoryCommands,AiMemoryQueries}.cs`、`Ports/IAiAgentMemoryStore.cs`；`backend/framework/MudAdmin.Persistence.FreeSql/{ReadModels/System/AiMemoryQueryHandlers.cs, Persistence/Repositories/AiAgentMemoryStore.cs}`；`backend/framework/MudAdmin.Api.Contracts/Ai/AiMemoryDtos.cs`；`backend/framework/MudAdmin.Domain/System/SysAiAgentMemory.cs`；`backend/framework/MudAdmin.Infrastructure/Install/InstallSeedData.cs` |
| 上游依据 | `docs/PRD/AI能力完善方案.md` FR-1；《需求说明 05 · AI》长期记忆与上下文用量；本页功能评审报告（2026-12-07） |
| 文档定位 | 记忆治理页的**口径对齐、交互闭环、契约补充、测试补齐**；承接评审确认的 P0/P1/P2 共 12 项，含细粒度落地步骤与验收口径 |
| 不在本文 | 记忆抽取 / 召回算法本体（`AiAgentMemoryRetriever`、Embedding 通道）；记忆工具（`AiMemoryToolService`）的能力设计；移动端（APP）记忆管理；对话侧上下文压缩（`AiContextSummarizer`） |

**变更记录**

| 版本 | 日期 | 变更内容 | 作者 |
|---|---|---|---|
| v1.0 | 2026-12-07 | 首版：基于记忆页评审结论，结合现有 CQRS / FreeSql / VxeGrid / contracts / 种子权限架构能力，沉淀 FIX-01~FIX-12（P0×1、P1×5、P2×6）与前后端测试补齐方案；明确"零表结构迁移（仅派生字段）+ 未发布可改契约"的落地方针 | 架构/前端 |
| v1.1 | 2026-12-07 | 四角色（产品/架构/高级程序员/测试）复核通过并修订：E1~E13 逐条源码复现属实；补齐架构链条缺口（`CreateAiMemoryCommand` 返回结构变更波及 `AiMemoryToolService`、`ListAsync` 派生字段由 store 内 `TimeProvider` 取 `nowUtc` 不改端口签名、配额/批量删除 Handler 落位与 `OperLog` 要求、命令签名更正为 `ICommand<int>, ITransactionalCommand`、契约/权限基线更新步骤）；修正"有效集=召回可用集"等验收口径；补全测试矩阵缺口 | 架构/前端 |

> **行号说明**：文中 `file:line` 为评审时源码快照，实施以符号（类型 / 函数 / 常量名）为准。本项目**未发布**（见记忆《项目未发布无需兼容老数据》），契约与 DTO 变更无需老数据兼容与迁移脚本。

---

## 0. 先读：结论、边界与决策记录

### 0.1 一句话结论

记忆页功能骨架完整、前后端契约已对齐，但**它作为"治理入口"没有与"召回口径"闭合**：列表把停用 / 过期记忆当成正常项展示；"同类型同关键词自动转更新"对用户不可见且关键词去重形同虚设；过期时间的提交、校验、展示三处均不规范；内容无法看全；类型筛选后端已具备却未接入。**本次不改召回算法与记忆抽取，只把治理页补齐到"所见即所得、所改即所存"的水平。**

### 0.2 关键决策记录（后续评审勿重开）

1. **D1 治理视图采用"全量 + 状态标识"而非"仅有效"**（取代"列表直接过滤掉过期/停用"的思路）：治理页的职责是让用户**清理**失效记忆；若直接隐藏过期/停用项，用户将永远无法删除它们，`aiAgentMemoryClean` 物理删除前也会"看不见却占额度"。故后端**不裁剪**列表，而是新增**派生状态字段** `IsEnabled` / `IsExpired`（不落列），前端展示"有效 / 已过期 / 已停用"三态并支持按状态筛选；排序上让有效项优先、失效项沉底。这样既满足"口径可辨"，又保留可治理性。
2. **D2 去重提示改返回值结构而非前端猜测**：`POST /ai/memory` 返回 `AiMemorySaveResult(long Id, bool Merged)`（原 `long`）。前端据此区分"已新增 / 已合并到既有记忆"，`Merged=true` 时给出明确提示。项目未发布，直接改返回契约，不做兼容层。
3. **D3 关键词去重先"规范化后存储"**：在 `SysAiAgentMemory.NormalizeKeywords` 内统一分隔符（`,` `，` `;` `；` `、` 及空白 → 单一分隔），去空项、去重、**排序后拼接为稳定串**再落库。这样 `FindDuplicateAsync` 的 SQL 精确比较即实现"顺序无关、分隔符无关"的近似去重，**零新增列**。展示顺序变化对用户无影响（关键词无序）。
4. **D4 时间提交统一 UTC**：前端 `DatePicker` 绑定 `Dayjs`，提交前用 `@mud/foundation` 的 `toIsoString()`（UTC ISO 8601 带 `Z`），回填用 `parseDate()`；禁止再用 `value-format` 直接吐无时区字符串。校验 `expireTime > now`。
5. **D5 类型 / 关键词筛选复用既有 `SearchForm` + `useTableQuery` 范式**（同 `views/ai/prompt`），后端 `ListAsync` 增补 `keyword` 与 `status` 过滤参数；不引入新的表格框架。
6. **D6 配额查询新增轻量只读端点**：`GET /ai/memory/quota` 返回 `AiMemoryQuotaVo(long Used, long Limit)`，复用 `CountActiveAsync` + `Ai:Memory:MaxItemsPerUser`，避免把配额塞进分页契约。
7. **D7 批量遗忘**：新增 `DELETE /ai/memory/batch`（body: `ids`），后端新增 `DeleteAiMemoriesCommand` + `DeleteManyAsync`；不采用前端 N 次单删（N 次请求、N 次审计、易半途失败）。
8. **D8 权限粒度（P2，可选）**：现状"新增 / 编辑 / 删除"共用 `ai:memory:edit`。若需将"遗忘"独立管控，新增 `ai:memory:remove` 权限码（种子 `Btn` id `1761400000000001694`），后端删除端点改用之。默认**沿用 `edit`**，只有运维确需分离时才落地。
9. **D9 零表结构迁移**：本方案所有后端字段均为 **DTO 派生字段**或**查询参数**，`sys_ai_agent_memory` 表**不新增列**；不写迁移脚本（FreeSql `UseAutoSyncStructure` 仅同步显式映射，而本次不映射新列）。

### 0.3 明确不做（决策记录）

1. **不改召回算法**：`LoadActiveAsync`、余弦 / 关键词融合、`MinScore`、`MaxRecall` 一律不动，召回行为零变化（避免把"治理页修复"误扩为"召回调优"）。
2. **不建记忆历史 / 版本表**：记忆是"当前有效事实"，无版本语义诉求；审计由 `UpdateTime` / `Version`（CAS）承担即可。
3. **不做记忆导入 / 导出**：个人记忆量级小（默认上限 500），无批量运维场景。
4. **不开放到业务端 / APP**：记忆页维持 `admin` 端（`ClientAccess("admin,biz","pc,app")` 接口层沿用，但 UI 只在管理端提供）。
5. **不重构 `SearchForm` / `VxeGrid` 共享组件**：仅按既有 props 使用，避免牵动三端。

### 0.4 评审验证结论（v1.1 复核）

> 复核方式：对 §1.2 的每条证据回到最新源码逐条比对（`AiAgentMemoryStore`、`SysAiAgentMemory`、`AiMemoryCommands/Queries`、`AiMemoryQueryHandlers`、`AiMemoryController`、`AiMemoryDtos`、`memory/index.vue`、`api/ai/memory/index.ts`、`contracts/ai/index.ts`、`InstallSeedData`、既有测试），并从产品 / 架构 / 高级程序员 / 测试四视角判定。

**① 产品经理视角——问题属实性、方案必要性与逻辑链**

- **问题属实**：§1.2 的 E1~E13 全部复核属实，无夸大或误报（关键点：`ListAsync` 仅 `UserId + MemoryType` 两条件、DTO 无派生状态；`Create` 命中 `duplicate` 直接 `UpdateAsync` 并 `return duplicate.Id`；`NormalizeKeywords` 仅 `Trim`、`FindDuplicateAsync` 用 `a.Keywords == keywords` 精确比较；`DatePicker value-format` 无时区；过期列直接渲染原串；内容列 `showOverflow:true` 无 tooltip；接口层暴露 `memoryType` 但页面 `proxyConfig.ajax.query` 未透传；`ai:memory:query/edit` 仅两条种子；`MaxItemsPerUser=500` 无配额端点；`memory` 目录无 `__tests__`；`GetAiMemoryPageQueryHandler` 仅转发）。
- **方案必要且可行**：FIX-01 是真实 P0（治理口径与召回口径断裂，失效记忆不可辨、不可清理）；FIX-02/03/04/05 是真实 P1 交互缺陷；FIX-06~10 为合理 P2。无需引入新框架，全部在现有能力内落地。
- **逻辑链口径修正**（原 §3.1 验收过强，予以澄清）：
  1. 原"引擎可召回集恒等于列表'有效'集"不成立——召回 `LoadActiveAsync` 还叠加 **agentId 维度**（全局 `AgentId==null` 或当前 agent）、query 长度、`MinScore`、`MaxRecall` 过滤。正确表述应为：**"列表'有效'集（启用且未过期，不分智能体）是任一查询场景召回候选的合法超集；'有效'集与各智能体召回候选的并集一致"**。
  2. **配额"已用"口径 = 活跃条数**（`CountActiveAsync`：启用且未过期），与列表总行数（含失效项）不同；UI 文案应写"活跃 N / 上限 M"，避免与"全量"混淆。
  3. 合并分支 `duplicate.UpdateDetails(content, keywords, request.Importance, request.ExpireTime)`：`Importance` 为空时归一为默认 5，会覆盖旧值。治理页新增恒提交当前 `importance`，影响可忽略；文档保留"合并以提交值为准"的既有语义。
- **最优性**：D1（全量+状态标识）、D2（返回 `Merged` 结构）、D3（关键词规范化零列）、D7（批量删除端点）均为当前架构下最优解，无更优替代；D8（独立 `remove` 权限）默认不落地合理。

**② 系统架构师视角——前后端链条完整性与架构一致性**

原方案链条总体正确，复核补出以下**必须闭合的缺口**（已同步修订至 §5/§6/§7）：

1. **【关键遗漏】`CreateAiMemoryCommand` 返回类型 `long → AiMemorySaveResult` 波及 `AiMemoryToolService.SaveMemoryJsonAsync`**（`MudAdmin.Ai/Memory/AiMemoryToolService.cs` 第 46-49 行 `var id = await mediator.Send(...)` → `new { saved = true, id }`）。若不同步改为 `result.Id`，会话侧 `save_memory` 工具将编译失败。**必须一并修改**，并补单测。
2. **`ListAsync` 不新增 `nowUtc` 端口参数**：`AiAgentMemoryStore` 已注入 `TimeProvider`，派生状态（`IsEnabled` / `IsExpired`）与 `status` 过滤所需的 `nowUtc` 在 store 内部 `timeProvider.GetUtcNow().UtcDateTime` 取；`ToItem` 改为**实例方法**（用 `this.timeProvider`）。这样 `GetAiMemoryPageQueryHandler` 签名与调用点零改动。
3. **配额 Handler 落位**：`GetAiMemoryQuotaQueryHandler` 与分页 Handler 同放 `Persistence.FreeSql/ReadModels/System/AiMemoryQueryHandlers.cs`，注入 `IAiAgentMemoryStore` + `IOptionsMonitor<AiOptions>` + `ICurrentUser` + `TimeProvider`。
4. **命令签名更正**：`DeleteAiMemoriesCommand(IReadOnlyList<long> Ids) : ICommand<int>, ITransactionalCommand`（原 §5.3 的 `ITransaction` 为笔误；正确标记接口为 `MudAdmin.Api.Contracts.Commands.ITransactionalCommand`）。`GetAiMemoryPageQuery` 增 `Keyword` / `Status`。
5. **`[OperLog]` 门禁**：新增 `GET /ai/memory/quota` 必须动作级 `[OperLog(..., BusinessType.Query, Action = "查询记忆配额", IsSaveResponseData = false)]`；`DELETE /ai/memory/batch` 必须 `[OperLog(..., BusinessType.Delete, ...)]`（AGENTS：写操作与业务 GET 均须动作级 `OperLog`）。二者继承类级 `[Authorize]/[ClientAccess("admin,biz","pc,app")]/[SkipXss]`。
6. **路由不冲突**：`DELETE /ai/memory/batch` 与 `DELETE /ai/memory/{id:long}` 因 `{id:long}` 约束不会误配（`batch` 非 `long`），可共存。
7. **契约与权限基线**：DTO/端点变更后执行 `MUDADMIN_CONTRACT_UPDATE=1 dotnet test tests/MudAdmin.ContractTests`（等价 `contract-gate.ps1 -UpdateBaseline`）重写 `docs/contracts` OpenAPI 基线与 `Baselines/permissions.baseline.json`（后者仅落 FIX-10 时受影响），人工审查 diff 后提交。
8. **与现有架构无冲突**：全部沿用 CQRS + 端口 + ReadModel + 派生字段 + `PageResult<T>` 范式；D9"零表结构迁移"成立（`UseAutoSyncStructure` 仅同步显式映射，本次不映射新列）。排序注意：FreeSql 对 `OrderBy` 布尔/条件表达式的生成需在集成用例中验证（若个别方言不支持则退化为 `Status`、`ExpireTime` 多键排序 + 内存稳定化，见 §8 风险）。

**③ 高级程序员视角——功能重复与冗余代码**

- **无功能重复**：`memory-search.vue` 复用 `SearchForm`（`prompt-search.vue` 同构先例），`memory-detail.vue` 复用 `useVbenDrawer`（`prompt-detail-drawer.vue` 同构先例），不新建表格/抽屉框架。
- **冗余规避**：`AiAgentMemoryStore.DeleteAsync` 内部复用 `DeleteManyAsync(userId, [id])`，避免两份删除 SQL；前端把 `trim / 格式化 / payload 归一 / 合并文案` 下沉 `helpers.ts` 纯函数，组件只渲染（同时降低 `FIX-11` 组件测试的 mock 成本）；`memoryStatusTag` 对缺失派生字段以 `status` 兜底，防止旧响应/降级导致误判。
- **确认项**：`FIX-08` 用 antdv `Progress`、`FIX-09` 单删行内改 `Popconfirm`（与 prompt 一致），均无额外依赖。

**④ 测试方案视角**

- §7 矩阵结构合理；本次**补入缺口**：`AiMemoryToolService` 返回结构适配用例、批量删除（空 ids / 越权仅删本人 / 返回行数）用例、`GetAiMemoryQuotaQueryHandler`（CountActive + Limit）用例、`ListAsync` 的 `status/keyword/排序/分页` 集成用例（`Requires=MySQL`、缺环境 `Skip.If`）、契约基线更新步骤，详见 §7。
- 门禁命令补 `MUDADMIN_CONTRACT_UPDATE=1`（仅更新基线时）与前端 `typecheck`，见 §7.3。

---

## 1. 背景与复核方法

### 1.1 触发输入

以产品经理视角对智能体记忆页做功能梳理，验证逻辑链条完整性、交互心智、排版与单测覆盖；本方案承接该结论，给出工程落地。

### 1.2 代码事实盘点（评审证据，逐条可复现）

| # | 事实 | 证据（符号） |
|---|---|---|
| E1 | 召回只取"启用且未过期" | `AiAgentMemoryStore.LoadActiveAsync`（`Status==Normal && (ExpireTime==null||ExpireTime>nowUtc)`） |
| E2 | 治理列表**不过滤**状态/过期，且 DTO 的 `status` 前端未展示 | `AiAgentMemoryStore.ListAsync`（仅 `UserId + MemoryType`）；`AiMemoryItem` 无派生状态 |
| E3 | 新增"同类型同关键词"命中即**更新旧记录**，无返回标识 | `CreateAiMemoryCommandHandler`（`FindDuplicateAsync` 分支 `return duplicate.Id`） |
| E4 | 关键词去重为**字符串精确比较**，未归一分隔符 / 顺序 | `SysAiAgentMemory.NormalizeKeywords`（仅 `Trim`）；`AiAgentMemoryStore.FindDuplicateAsync`（`a.Keywords == keywords`） |
| E5 | 过期时间用 `value-format="YYYY-MM-DDTHH:mm:ss"` 提交**无时区**本地串 | `views/ai/memory/index.vue:352-358` |
| E6 | 过期时间列直接渲染后端原始 ISO 串，未 `dateCell` 格式化 | `views/ai/memory/index.vue:97-104`（对比 `columnUpdateTime` 用了 `formatter: dateCell`） |
| E7 | 过期时间无"晚于当前"校验 | `handleSave`（`views/ai/memory/index.vue:184-215`） |
| E8 | 内容列 `showOverflow:true`，无 tooltip / 详情，正文上限 2000 字 | `views/ai/memory/index.vue:80-84` |
| E9 | 列表接口支持 `memoryType`，接口层亦暴露，但页面未接筛选 | `AiMemoryController.List`；`api/ai/memory/index.ts:15-23`；`index.vue` proxy 未传 `memoryType` |
| E10 | 新增 / 更正 / 删除均复用 `ai:memory:edit`；种子仅 query/edit | `index.vue:250,270,278`；`InstallSeedData.cs:392-393` |
| E11 | 后端 `MaxItemsPerUser` 默认 500，触顶拒绝但页面无配额感知 | `AiMemoryCommands.cs:45-49`；`AiMemoryOptions.MaxItemsPerUser` |
| E12 | `views/ai/memory`、`api/ai/memory` 均无 `__tests__`（同目录 agent/mcp-server/tool/prompt 均有） | 目录不存在测试 |
| E13 | 后端领域 / 写命令测试充分，查询分页无单测 | `AiAgentMemoryTests`、`AiMemoryCommandTests` 存在；`GetAiMemoryPageQueryHandler` 仅转发 |

### 1.3 复核方法

沿"治理页 ↔ 召回引擎"两条链路取证：对每条记忆，比对"引擎认为有效"与"页面认为正常"是否同集；沿 CRUD 逐跳核对"前端入参 → 契约 → 应用层 → 仓储"。缺哪一跳即登记问题。分级沿用 PRD-07/11/12：**P0** 逻辑口径断裂 / 严重误解；**P1** 明显体验或健壮性缺陷；**P2** 可观察改进。

---

## 2. 问题清单与分级

| 编号 | 等级 | 问题 | 影响（可复现） |
|---|---|---|---|
| **FIX-01** | P0 | 治理列表口径 ≠ 召回口径：停用 / 过期项被当正常展示且不可辨（E1/E2） | 用户以为失效记忆仍在生效；过期项无法被识别与清理 |
| **FIX-02** | P1 | "自动转更新"不可见、关键词去重失真（E3/E4） | 新增后看不到变化误判失败；分隔符 / 顺序不同产生重复记忆 |
| **FIX-03** | P1 | 过期时间提交非 UTC、无未来校验、展示未格式化、无过期标识（E5/E6/E7） | 跨时区偏移；可存"立即过期"项；列表显示 `...T..Z` 机器串 |
| **FIX-04** | P1 | 正文超长仅省略、无全文查看（E8） | 2000 字记忆无法核对 / 更正，治理价值打折 |
| **FIX-05** | P1 | 缺类型 / 关键词筛选（E9） | 记忆一多只能逐页翻找 |
| **FIX-06** | P2 | 无配额 / 已用条数展示（E11） | 触顶才报错，事后被动 |
| **FIX-07** | P2 | 增删后未收敛页码 | 删除末条或新增后落在空页 / 看不到新记录 |
| **FIX-08** | P2 | 重要度纯数字无可视化 / 排序 | 抽象难比较 |
| **FIX-09** | P2 | 无批量遗忘；操作列偏挤；危险确认样式不统一（E10） | 清理效率低，易误触 |
| **FIX-10** | P2 | 删除复用 `edit` 权限，粒度粗（E10，可选） | 无法把"遗忘"单独授权 |
| **FIX-11** | P1 | 前端核心交互零测试（E12） | 缺陷修复无回归保护 |
| **FIX-12** | P1 | 后端查询 / 去重 / 批量缺测试（E13） | 口径与去重逻辑无护栏 |

---

## 3. 目标与非目标

### 3.1 目标（可衡量）

| 目标 | 可衡量口径 |
|---|---|
| 口径可辨 | 列表每行明确标注"有效 / 已过期 / 已停用"；支持按状态筛选；有效项排序优先 |
| 操作可见 | 新增命中近似重复时，前端提示"已合并到既有记忆（#{id}）"；同义关键词（顺序 / 分隔符不同）不再新增重复项 |
| 时间正确 | 过期时间以 UTC 提交；过去时间被前端拦截；列表过期时间与更新时间同格式（`YYYY-MM-DD HH:mm:ss`） |
| 内容可读 | 任意记忆可查看完整正文（≤2000 字），≤1 次交互 |
| 检索可用 | 支持按类型、关键词筛选，与分页联动不丢条件 |
| 配额可见 | 列表标题旁展示"已用 N / 上限 M" |
| 批量可清 | 支持勾选多条一次性遗忘 |
| 可回归 | 前端核心纯逻辑与接口、后端查询 / 去重 / 批量均有单测，`pnpm test:unit` 与 `dotnet test tests/MudAdmin.UnitTests` 全绿 |
| 零迁移 | `sys_ai_agent_memory` 不新增列；仅 DTO 派生字段与查询参数 |

### 3.2 非目标

- 不改召回权重 / 阈值 / 记忆抽取（见 §0.3-1）。
- 不引入记忆版本历史、导入导出。
- 不改造 `@mud/ui` 的 `SearchForm` / `VxeGrid` 底层。
- 不新增第三方依赖；前端复用 `dayjs`（已通过 `@mud/foundation` 暴露 `toIsoString/parseDate/dateCell`）。

---

## 4. 总体方案

### 4.1 现有架构能力盘点（复用什么）

| 能力 | 现有实现 | 本次如何复用 |
|---|---|---|
| CQRS / 写事务 | Mediator `ICommandHandler` + `ITransactionalCommand` 管道 | `CreateAiMemoryCommand` 已可标事务；批量删除新增命令沿用同一范式 |
| 仓储 + 乐观锁 CAS | `AiAgentMemoryStore.UpdateAsync`（`Version` CAS） | 不改并发路径，仅扩展 `ListAsync` 查询条件与新增 `DeleteManyAsync` |
| 派生字段零迁移 | DTO 投影即出（`ToItem`） | `AiMemoryItem` 增 `IsEnabled` / `IsExpired`，由 `TimeProvider` 计算，不落列 |
| 统一时间 | `TimeProvider` 注入（禁 `DateTime.Now`） | 列表派生过期、去重 `nowUtc`、配额统计全部用 `TimeProvider` |
| 分页契约 | `PageResult<T>{ total, rows }` + VxeGrid `proxyConfig.response{rows,total}` | 直接复用，不新增分页机制 |
| 搜索范式 | `SearchForm`（`select` / `input` 字段）+ `useTableQuery` + `resolveQueryFormValues` | 类型 / 关键词筛选直接复用，与分页 / 刷新共享表单真相源 |
| 契约集中 | 后端 `MudAdmin.Api.Contracts` ↔ 前端 `@mud/contracts/ai` | 双向同步 `AiMemorySaveResult` / `AiMemoryQuotaVo` / `AiMemoryItem` 派生字段 |
| 状态派生纯函数 | `SysAiAgentMemory.IsExpired(nowUtc)` / `IsEnabled` | DTO 派生与前端状态映射同源语义 |
| 种子 + 权限门禁 | `InstallSeedData.Btn(...)` + `SeedPermissionCoverageTests` | 若做 FIX-10，按 ID 段新增 `ai:memory:remove` 并登记覆盖率 |
| 契约门禁 | `ContractTests` OpenAPI schema diff + 黄金报文 | DTO / 端点变更后更新基线（`contract-gate.ps1 -UpdateBaseline`） |
| 前端纯函数单测 | `views/ai/*/__tests__` 先例 + vitest | 逻辑下沉 `helpers.ts` 后纯单测，降低挂载成本 |

### 4.2 设计原则

1. **口径单一真相**：状态派生统一用 Domain 的 `IsEnabled` / `IsExpired(nowUtc)` 语义；后端 DTO 与前端 Tag 同源，避免前后端各算一套。
2. **纯逻辑下沉**：把"状态映射 / 过期展示 / 入参归一 / 合并提示"抽到 `views/ai/memory/helpers.ts` 纯函数，组件只渲染，便于纯单测（解决 FIX-11 的 mock 成本）。
3. **前端为主、后端最小增强**：能前端解决的（时间、格式化、全文、页码、可视化）不碰后端；必须动后端的（口径过滤、keyword 搜索、合并标识、配额、批量）按 CQRS 范式最小新增。
4. **零表结构迁移**：坚持 §0.2-D9，所有新增字段为派生字段或请求参数。

### 4.3 目标接口与权限矩阵

| 能力 | 端点 | 权限码 | 变更 |
|---|---|---|---|
| 列表（分页 / 类型 / 关键词 / 状态筛选） | `GET /ai/memory/list` | `ai:memory:query` | 增 query：`keyword`、`status`；返回项增 `isEnabled`/`isExpired` |
| 配额 | `GET /ai/memory/quota`（新增） | `ai:memory:query` | 新增只读端点 |
| 新增 | `POST /ai/memory` | `ai:memory:edit` | 返回 `AiMemorySaveResult{id,merged}` |
| 更正 | `PUT /ai/memory/{id}` | `ai:memory:edit` | 不变 |
| 遗忘（单条） | `DELETE /ai/memory/{id}` | `ai:memory:edit`（可选 `ai:memory:remove`） | 不变 / FIX-10 改码 |
| 批量遗忘（新增） | `DELETE /ai/memory/batch` | `ai:memory:edit`（可选 `ai:memory:remove`） | 新增端点 |

### 4.4 交付里程碑

| 批次 | 内容 | 目标 |
|---|---|---|
| B1（P0） | FIX-01 | 口径对齐、状态可辨 |
| B2（P1） | FIX-02、FIX-03、FIX-04、FIX-05、FIX-11、FIX-12 | 交互闭环 + 测试补齐 |
| B3（P2） | FIX-06、FIX-07、FIX-08、FIX-09、FIX-10 | 治理效率 + 权限细化 |

---

## 5. 数据与契约变更

### 5.1 后端 DTO（`MudAdmin.Api.Contracts/Ai/AiMemoryDtos.cs`）

```csharp
// AiMemoryItem 增加两个派生字段（不落库，由 TimeProvider 计算）
public sealed record AiMemoryItem(
    long Id, long? AgentId, string MemoryType, string Content, string? Keywords,
    int Importance, DateTime? ExpireTime, string Status, DateTime? CreateTime, DateTime? UpdateTime,
    bool IsEnabled, bool IsExpired);

// 新增：新增/合并结果
public sealed record AiMemorySaveResult(long Id, bool Merged);

// 新增：配额
public sealed record AiMemoryQuotaVo(long Used, long Limit);
```

> `AiMemoryItem` 为位置参数 record，`ToItem` 需同步补两个实参（`IsEnabled = memory.IsEnabled`，`IsExpired = memory.IsExpired(nowUtc)`）。`nowUtc` 由 `AiAgentMemoryStore` 已注入的 `TimeProvider` 在**实例方法** `ToItem` 内取（`timeProvider.GetUtcNow().UtcDateTime`），**不新增 `ListAsync` 端口参数**（避免 Handler 传播 `nowUtc`）。

### 5.2 前端契约（`frontend/packages/contracts/src/ai/index.ts`）

```ts
export interface AiMemoryItem {
  id: AiChatId; agentId?: AiChatId | null; memoryType: AiMemoryType;
  content: string; keywords?: null | string; importance: number;
  expireTime?: null | string; status: string;
  createTime?: null | string; updateTime?: null | string;
  /** 派生：是否启用 */
  isEnabled: boolean;
  /** 派生：是否已过期 */
  isExpired: boolean;
}
export interface AiMemorySaveResult { id: AiChatId; merged: boolean; }
export interface AiMemoryQuotaVo { used: number; limit: number; }
```

### 5.3 应用层与端口

```csharp
// AiMemoryQueries.cs
public sealed record GetAiMemoryPageQuery(int PageNum, int PageSize, string? MemoryType, string? Keyword, string? Status)
    : IQuery<PageResult<AiMemoryItem>>;
public sealed record GetAiMemoryQuotaQuery : IQuery<AiMemoryQuotaVo>;
public sealed record CreateAiMemoryCommand(AiMemoryCreateRequest Request) : ICommand<AiMemorySaveResult>; // 原 ICommand<long>
public sealed record DeleteAiMemoriesCommand(IReadOnlyList<long> Ids) : ICommand<int>, ITransactionalCommand; // 批量遗忘
// 说明：ITransactionalCommand 全名 MudAdmin.Api.Contracts.Commands.ITransactionalCommand；单表逻辑删除标事务与 DocumentCommands 一致。

// IAiAgentMemoryStore.cs（ListAsync 签名仅新增 keyword/status，不新增 nowUtc；nowUtc 由实现内 TimeProvider 取）
Task<PageResult<AiMemoryItem>> ListAsync(long userId, int pageNum, int pageSize, string? memoryType, string? keyword, string? status, CancellationToken ct = default);
Task<int> DeleteManyAsync(long userId, IReadOnlyList<long> ids, CancellationToken ct = default);
```

> **连带改动（原方案遗漏，必须同步）**：`CreateAiMemoryCommand` 泛型由 `long` 改为 `AiMemorySaveResult` 后，`MudAdmin.Ai/Memory/AiMemoryToolService.SaveMemoryJsonAsync` 的 `var id = await mediator.Send(...)` 与 `new { saved = true, id }` 必须改为读取 `result.Id`；`AiMemoryCommandTests.同一用户同类型同关键词应更新而非新增` 的断言同步为 `result.Id == 123 && result.Merged`。否则工具链路编译失败。
>
> **Handler 落位**：`GetAiMemoryQuotaQueryHandler` 与 `GetAiMemoryPageQueryHandler` 同放 `Persistence.FreeSql/ReadModels/System/AiMemoryQueryHandlers.cs`；`DeleteAiMemoriesCommandHandler` 放 `Application/Ai/AiMemoryCommands.cs`，经端口 `DeleteManyAsync` 落库。

### 5.4 种子与权限

- 默认路径（FIX-10 不落地）：沿用 `ai:memory:query` / `ai:memory:edit`，**无需改种子**。
- 若落地 FIX-10：`InstallSeedData.cs:392-393` 后追加
  `Btn(1761400000000001694L, AiMemoryMenu, "记忆遗忘", "ai:memory:remove", 3)`，同步 `SeedPermissionCoverageTests` 的权限目录，并跑 `ArchTests.SeedDataArchitectureTests` 校验 ID 段。

### 5.5 契约基线

DTO / 端点变更后，必须执行 `./tools/contract-gate.ps1 -UpdateBaseline` 更新 `docs/contracts` 下的 OpenAPI 基线并人工审查 diff；`ContractTests` 全绿方可交付。

---

## 6. 详细修复方案

### 6.1 P0

#### FIX-01 治理口径对齐（状态派生 + 状态筛选 + 有效优先）

- **根因**：`ListAsync` 只按 `UserId + MemoryType` 过滤，DTO 无派生状态，前端无状态列，导致"页面所见集" ⊋ "召回可用集"。
- **后端改法**：
  1. `AiAgentMemoryStore.ListAsync`：
     - 新增 `keyword`：`WhereIf(!string.IsNullOrWhiteSpace(keyword), a => a.Content.Contains(keyword!) || (a.Keywords != null && a.Keywords.Contains(keyword!)))`。
     - 新增 `status`（`all`/`active`/`expired`/`disabled`，空=all）：
       - `active` → `a.Status == Normal && (a.ExpireTime == null || a.ExpireTime > nowUtc)`
       - `expired` → `a.ExpireTime != null && a.ExpireTime <= nowUtc`
       - `disabled` → `a.Status != Normal`
     - 排序：有效优先（`a.Status == Normal && (a.ExpireTime == null || a.ExpireTime > nowUtc)` 生效者置前），再 `Importance DESC`、`CreateTime DESC`。FreeSql 条件/布尔排序表达式需在集成用例中验证，个别方言不支持时退化为 `Status, ExpireTime` 多键排序 + 稳定化（见 §8）。
     - `ToItem` 补 `IsEnabled` / `IsExpired`，`nowUtc` 由 store 内 `TimeProvider` 在实例方法中取（不改端口签名）。
     - `nowUtc` 统一 `timeProvider.GetUtcNow().UtcDateTime`；`status` 过滤与派生字段同源，保证"列表有效集"与状态筛选口径一致。
  2. `GetAiMemoryPageQuery` 增 `Keyword` / `Status`；`AiMemoryController.List` 增 `[FromQuery] string? keyword = null, [FromQuery] string? status = null` 并透传。
- **前端改法**：
  1. 表格新增"状态"列 `slots:{default:'status'}`，`helpers.memoryStatusTag(row)` 返回 `{text,color}`：`isExpired`→`expired`(orange)、`!isEnabled`→`disabled`(default)、否则 `active`(green)。
  2. 过期时间列改 `formatter: dateCell`（未设置过期时间仍回落"长期"）；已过期行可加淡化样式（可选）。
  3. 顶部搜索区（见 FIX-05）提供"状态"下拉（全部/有效/已过期/已停用）。
- **验收**：Given 存在停用 / 过期记忆，When 打开列表，Then 每行显示正确状态 Tag；选择"有效"筛选后仅剩 `active` 项；列表"有效"集（启用且未过期、不分智能体）为任一 agent 召回候选的合法超集（召回另受 agentId/query 长度/MinScore/MaxRecall 约束，见 §0.4-①）。

### 6.2 P1

#### FIX-02 合并结果可见 + 关键词规范化

- **后端改法**：
  1. `CreateAiMemoryCommandHandler`：命中 `duplicate` 时 `return new AiMemorySaveResult(duplicate.Id, true)`；新增时 `return new AiMemorySaveResult(memory.Id, false)`。`CreateAiMemoryCommand` 泛型改 `AiMemorySaveResult`；Controller 返回 `R<AiMemorySaveResult>`。
  2. `SysAiAgentMemory.NormalizeKeywords`：`[,，;；、\s]+` 切分 → 去空 → 忽略大小写去重（保留首次大小写）→ 排序 → `", "` 拼接；空集合归一为 `null`。保持 `MaxKeywordsLength` 校验（对归一后结果）。
  3. 移除/调整 `FindDuplicateAsync` 对空关键词提前返回（保持空关键词不参与去重，避免"无关键词"互撞）。
  4. **连带（原方案遗漏）**：`AiMemoryToolService.SaveMemoryJsonAsync` 同步取 `result.Id`（详见 §5.3）；`AiMemoryCommandTests.同一用户同类型同关键词应更新而非新增` 断言改为 `result.Id == 123 && result.Merged`。
- **前端改法**：`aiMemoryCreate` 返回 `AiMemorySaveResult`；`handleSave` 新增分支：`merged ? window.message.info(t('pages.ai.memory.mergedHint',{id:result.id})) : 成功提示`；合并时同样 `reload()`。
- **验收**：Given 已存在"回答风格, 结论先行"（fact），When 再新增"答案风格/结论先行"的等价关键词（分隔符不同、顺序不同），Then **不新增**且提示"已合并到 #{id}"；Given 首次新增，Then 提示"已新增"。

> 注：`AiAgentMemoryTests.创建时应归一空白并默认重要度` 断言 `"风格, 语气"` 会因排序规则变化而需同步调整（属预期变更）。

#### FIX-03 过期时间三处修复

- **前端改法**：
  1. `form.expireTime` 类型改 `Dayjs | null`；`DatePicker` 去掉 `value-format`（返回 Dayjs）；`openEdit` 用 `parseDate(row.expireTime)` 回填。
  2. `handleSave` 提交时 `expireTime: toIsoString(form.expireTime)`；若 `form.expireTime && !form.expireTime.isAfter(dayjs())` → 阻断并提示 `expireTimeMustBeFuture`。
  3. 列表过期时间列 `formatter: dateCell`（配合 FIX-01）；`isExpired` 行状态 Tag 标"已过期"。
- **后端**：`UpdateDetails` / `Create` 已接受 `DateTime?`，`UtcAop` 写前归一 UTC，无需改；可加 `EnsureExpireTime(expireTime, nowUtc)` 领域校验（可选，前端已拦）。
- **验收**：Given 用户选择过期时间 2027-01-01 08:00（本地），Then 提交为 `2027-01-01T00:00:00Z`（UTC）且回显为本地 08:00；Given 选择过去时间，Then 保存被拦截并提示；列表过期时间显示 `YYYY-MM-DD HH:mm:ss`。

#### FIX-04 内容全文查看

- **前端改法**：内容列 `showOverflow:'tooltip'` 或新增"查看"入口；新增轻量详情 Modal/Drawer（`memory-detail.vue`，复用 `useVbenDrawer` 或 antdv `Modal`），展示完整正文（`white-space: pre-wrap`）、类型、关键词、重要度、过期时间、创建/更新时间。
- **验收**：Given 正文 2000 字记忆，When 点击查看，Then 完整正文可读，无需横向拖动。

#### FIX-05 类型 / 关键词筛选

- **前端改法**：新增 `views/ai/memory/memory-search.vue`（`SearchForm`，字段：`memoryType`(select, options=`memoryTypeOptions`)、内置 `keyword`）；页面引入 `ref` + `useTableQuery`，`proxyConfig.ajax.query` 内 `const values = await resolveQueryFormValues(searchFormRef, formValues)` 并透传 `memoryType/keyword/status`；搜索/重置走 `useTableQuery`。
- **后端**：见 FIX-01 的 `keyword/status` 参数。
- **验收**：Given 列表有 30 条，When 输入关键词并搜索，Then 结果包含该词（内容或关键词命中）、分页总数同步更新；切换分页/刷新条件不丢失。

#### FIX-11 前端单元测试补齐

- **改法**：抽 `views/ai/memory/helpers.ts`：`memoryStatusTag(row)`、`formatExpireTime(row,t)`、`buildCreatePayload(form)`、`buildUpdatePayload(form)`、`memoryMergeMessage(result,t)`。新增：
  - `views/ai/memory/__tests__/helpers.test.ts`（纯函数，覆盖三态映射、过期格式化、payload 归一、合并提示）。
  - `api/ai/memory/__tests__/index.test.ts`（mock `runtime.http`，校验 URL / 方法 / 查询参数 / 返回类型）。
  - （可选）`views/ai/memory/__tests__/index.test.ts` 组件测试，覆盖 `handleSave` 校验分支与 `merged` 提示。
- **验收**：`pnpm --dir admin test:unit` 全绿；新增用例覆盖 FIX-02/03/04/05 的关键分支。

#### FIX-12 后端测试补齐

- **改法**：
  - `AiMemoryCommandTests`：新增"合并返回 `Merged=true` 且沿用原 id""新增返回 `Merged=false`""关键词顺序/分隔符不同判为重复""批量删除透传"。
  - `AiAgentMemoryTests`：新增 `NormalizeKeywords` 的归一 / 排序 / 去重 / 去重阈值用例；同步既有断言。
  - `ListAsync` 的过滤 / 分页 / 排序：属 FreeSql 仓储，建议新增 `Category=Component` 集成测试（`Requires=MySQL`，缺环境 `Skip.If`）覆盖 `status/keyword/分页`；或将"查询条件构造"抽成纯函数单测（如 `MemoryListFilter.Build(...)`）。
- **验收**：`dotnet test tests/MudAdmin.UnitTests` 全绿；集成用例在具备 MySQL 时通过、否则显式跳过。

### 6.3 P2

#### FIX-06 配额展示
- 后端：新增 `GetAiMemoryQuotaQuery` + Handler（`CountActiveAsync` + `options.CurrentValue.Memory.MaxItemsPerUser`），Handler 与分页 Handler 同放 `Persistence.FreeSql/ReadModels/System/AiMemoryQueryHandlers.cs`；Controller `GET /ai/memory/quota`（`ai:memory:query`，动作级 `[OperLog("AI 记忆", BusinessType.Query, Action = "查询记忆配额", IsSaveResponseData = false)]`）。
- 口径：`Used` 为**活跃条数**（启用且未过期，同 `CountActiveAsync`），与新增上限判定同源，不等同于列表总行数。
- 前端：标题旁展示"已用 N / 上限 M"，`reload` 成功后一并刷新。
- 验收：新增至上限前即看到配额；触顶报错文案与配额展示一致。

#### FIX-07 页码收敛
- 前端：`handleDelete` / `openCreate` 保存成功后，若当前页数据将空或需展示最新项，调用 `reload()`（回第一页）；删除后若当前页为空且非第一页，回退一页再查。
- 验收：删除末条不出现空页；新增后能立刻看到新记录。

#### FIX-08 重要度可视化
- 前端：重要度列改用 `Progress`（`percent=importance*10`，`showInfo` 显示数值）或星级；列配置 `sortable` 可前端排序（后端默认已按重要度）。
- 验收：重要度以图形 + 数字呈现，0–10 一目了然。

#### FIX-09 批量遗忘 + 操作列 + 确认样式
- 前端：`checkboxConfig:{highlight,reserve}`，工具栏"批量遗忘"按钮（选中数 > 0 可用），调用 `DELETE /ai/memory/batch`；操作列加宽（≥160）或改图标按钮；危险确认统一 `Popconfirm` 风格（与 prompt 页一致）。
- 后端：`DeleteAiMemoriesCommand(IReadOnlyList<long> Ids) : ICommand<int>, ITransactionalCommand` + `DeleteManyAsync`（按 `UserId + Id in ids` 逻辑删除，返回删除行数）；`DeleteAsync` 内部复用 `DeleteManyAsync(userId, [id])`；Controller `DELETE /ai/memory/batch` 挂动作级 `[OperLog(..., BusinessType.Delete, Action = "批量遗忘记忆")]`；空 `ids` 直接返回 0 不发起 SQL。
- 验收：勾选 N 条一次性遗忘；操作列不再拥挤；确认交互与同模块一致。

#### FIX-10 权限粒度（可选）
- 按 §5.4 新增 `ai:memory:remove`，删除端点（单条 + 批量）改用之；同步种子、覆盖率测试、i18n 菜单无需改。
- 验收：仅有 `ai:memory:edit` 无 `remove` 的用户看不到遗忘入口且调用返回无权限；`remove` 用户可遗忘。

---

## 7. 单元测试方案（矩阵）

### 7.1 前端（vitest）

| 测试文件 | 覆盖点 |
|---|---|
| `views/ai/memory/__tests__/helpers.test.ts` | `memoryStatusTag`（有效/已过期/已停用）、`formatExpireTime`（长期/带 Z→本地）、`buildCreatePayload`/`buildUpdatePayload`（trim、null 归一、时间 `toIsoString`）、`memoryMergeMessage`（merged 文案） |
| `api/ai/memory/__tests__/index.test.ts` | `aiMemoryList`（GET `/ai/memory/list` + pageNum/pageSize/memoryType/keyword/status）、`aiMemoryCreate`（POST 返回 `{id,merged}`）、`aiMemoryUpdate`（PUT）、`aiMemoryRemove`（DELETE）、`aiMemoryQuota`、`aiMemoryBatchRemove` |
| （可选）`views/ai/memory/__tests__/index.test.ts` | `handleSave` 空内容阻断、合并提示分支、删除确认触发 |

### 7.2 后端（xUnit）

| 测试类 | 覆盖点 |
|---|---|
| `AiAgentMemoryTests` | 既有不变量 + `NormalizeKeywords` 归一/排序/去重 |
| `AiMemoryCommandTests` | 合并 `Merged=true`/沿用 id、新增 `Merged=false`、分隔符/顺序不同判重、批量删除透传、条数上限、超长、Embedding 降级、未登录、越权 |
| `AiMemoryStoreIntegrationTests`（新增，`Category=Component`+`Requires=MySQL`） | `ListAsync` 的 `status`/`keyword`/分页/排序；`DeleteManyAsync`（含空 ids、越权仅删本人）；`CountActiveAsync` |
| `AiMemoryToolServiceTests`（补充） | `SaveMemoryJsonAsync` 适配 `AiMemorySaveResult` 后返回 `{saved:true,id:result.Id}`；未启用返回"记忆功能未启用" |
| `GetAiMemoryQuotaQueryHandler`（补充） | `Used=CountActiveAsync`、`Limit=MaxItemsPerUser`；未登录抛 `NotLoginException` |

> **v1.1 补充缺口**（闭合 §0.4-④）：①工具服务适配返回结构；②批量删除空 ids / 越权（仅本人可删，他人 id 返回 0）/ 返回行数；③配额 Handler 活跃口径；④`ListAsync` 状态过滤与"有效优先"排序的集成用例（缺库 `Skip.If`，禁假绿）；⑤契约基线更新后 `ContractTests` 全绿。

### 7.3 门禁命令

```powershell
# 前端
pnpm --dir frontend/admin test:unit
pnpm --dir frontend typecheck
# 后端
dotnet test backend/tests/MudAdmin.UnitTests
dotnet test backend/tests/MudAdmin.ArchTests
# 变更 DTO/端点后先更新契约与权限基线（人工审查 Baselines/*.json diff 后提交）：
#   $env:MUDADMIN_CONTRACT_UPDATE='1'; dotnet test backend/tests/MudAdmin.ContractTests   （等价 ./tools/contract-gate.ps1 -UpdateBaseline）
dotnet test backend/tests/MudAdmin.ContractTests
```

---

## 8. 风险与回滚

| 风险 | 说明 | 缓解 |
|---|---|---|
| 契约变更扩散 | `AiMemoryItem` 加字段、`POST` 返回变结构可能影响未知消费方 | 全仓 grep 调用点；未发布无外部消费方；`ContractTests` 基线审查 |
| 关键词排序改变展示顺序 | `NormalizeKeywords` 排序后关键词顺序变化 | 关键词无序语义，可接受；同步既有单测断言 |
| 列表排序调整 | 有效优先 + 重要度可能改变既有预期序 | 属产品口径改进；后端测试同步；召回排序不受影响 |
| 全表 `Contains` 性能 | `keyword` LIKE 在极大数据量下有成本 | 个人记忆上限 500，且按 `UserId` 前置过滤，规模可控 |
| 集成测试依赖 MySQL | 无库环境无法执行 | `Skip.If` 显式跳过，不产假绿 |

**回滚**：按批次独立提交（B1/B2/B3）；若契约变更引发问题，仅回退对应批次提交；表结构零变更，无需数据回滚。

---

## 9. 交付验收清单

- [ ] 列表每行可辨"有效 / 已过期 / 已停用"；"有效"集（启用且未过期、不分智能体）为任一 agent 召回候选的合法超集（召回另受 agentId/query 长度/MinScore/MaxRecall 约束，见 §0.4-①）。
- [ ] 新增命中近似重复时提示"已合并到 #{id}"；同义关键词不再产生重复。
- [ ] 过期时间以 UTC 提交、过去时间被拦截、列表时间格式统一。
- [ ] 内容可查看全文（≤2000 字）。
- [ ] 支持类型 + 关键词 + 状态筛选，分页/刷新不丢条件。
- [ ] 展示"已用 / 上限"配额。
- [ ] 新增/删除后页码合理收敛。
- [ ] 支持批量遗忘；操作列不拥挤；危险确认样式统一。
- [ ] （可选）`ai:memory:remove` 权限生效。
- [ ] 前端 `test:unit` + `typecheck` 全绿；后端 `ArchTests` / `ContractTests` / `UnitTests` 全绿。
- [ ] `sys_ai_agent_memory` 无新增列（零迁移确认）。

---

## 附录 A · i18n 新增键（`pages/ai/memory.json`，中英同步）

| Key | zh-CN | en-US |
|---|---|---|
| `columnStatus` | 状态 | Status |
| `statusActive` | 有效 | Active |
| `statusExpired` | 已过期 | Expired |
| `statusDisabled` | 已停用 | Disabled |
| `filterTypeAll` | 全部类型 | All types |
| `filterStatusAll` | 全部状态 | All statuses |
| `keywordPlaceholder` | 搜索内容或关键词 | Search content or keywords |
| `mergedHint` | 已合并到既有记忆（#{id}） | Merged into existing memory (#{id}) |
| `createdHint` | 已新增记忆 | Memory created |
| `expireTimeMustBeFuture` | 过期时间必须晚于当前时间 | Expires At must be in the future |
| `quotaText` | 已用 {used} / 上限 {limit} | {used} / {limit} used |
| `detailTitle` | 记忆详情 | Memory Detail |
| `viewDetail` | 查看 | View |
| `batchForget` | 批量遗忘 | Forget Selected |
| `batchForgetConfirm` | 确认遗忘选中的 {count} 条记忆？ | Forget the {count} selected memories? |

> 记忆《i18n 中英双语包必须同步》：新增键必须同时改 `zh-CN` 与 `en-US`，`i18n.test.ts` 会校验键集合一致。

## 附录 B · 接口与 DTO 变更一览

| 类型 | 变更 |
|---|---|
| `AiMemoryItem` | +`bool IsEnabled`、+`bool IsExpired`（派生，不落列） |
| `AiMemorySaveResult` | 新增 `{ long Id, bool Merged }` |
| `AiMemoryQuotaVo` | 新增 `{ long Used, long Limit }` |
| `GET /ai/memory/list` | +query `keyword`、`status` |
| `POST /ai/memory` | 返回 `long` → `AiMemorySaveResult` |
| `GET /ai/memory/quota` | 新增 |
| `DELETE /ai/memory/batch` | 新增（body `ids`） |
| 权限 | 可选新增 `ai:memory:remove`（种子 `1761400000000001694`） |

## 附录 C · 关键文件清单

- 前端页面：`frontend/admin/src/views/ai/memory/{index.vue, memory-search.vue, memory-detail.vue, helpers.ts, __tests__/*}`
- 前端接口 / 契约：`frontend/admin/src/api/ai/memory/index.ts`、`frontend/packages/contracts/src/ai/index.ts`
- 前端 i18n：`frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/ai/memory.json`
- 后端控制器 / 应用 / 端口：`MudAdmin.Api/Controllers/Ai/AiMemoryController.cs`、`MudAdmin.Application/Ai/{AiMemoryCommands,AiMemoryQueries}.cs`、`Ports/IAiAgentMemoryStore.cs`
- 后端仓储 / 读模型 / DTO / 领域：`AiAgentMemoryStore.cs`、`AiMemoryQueryHandlers.cs`、`AiMemoryDtos.cs`、`SysAiAgentMemory.cs`
- 种子：`MudAdmin.Infrastructure/Install/InstallSeedData.cs`（仅 FIX-10）