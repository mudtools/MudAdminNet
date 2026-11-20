# 工作流模块链路修复与功能完善方案

- 版本：**v3.0（2026-11-20，复验补修 13 项缺陷 + 门禁重跑）**
- 变更记录：
  - v1.0：基于《工作流模块功能梳理与验收报告》产出 14 个链路修复任务（S1/S2/S3）。
  - v1.1：并入《在线表单设计模块技术评估》结论，新增 §9 在线表单专项（S4）；W-12 改为"止损收口 + 指向 §9"；新增附录 C/D。
  - **v2.0**：
    1. **新增 §2 四维评审**（产品/架构/程序员/QA），逐条核校 v1.1 的事实描述，修正 9 处错误（含 1 处会导致修复无效、1 处会导致跳转 404、1 处设计分支为死代码）。
    2. **新增 3 个任务**：W-15（事件投递端点越权）、W-16（种子/权限码一致性门禁）、W-17（种子双后缀缺陷）。任务总数 14 → **17（S1~S3）/ 25（含 S4）**。
    3. **S1~S3 全部落地**，逐任务回填「落地实现 + 验收结果」；附录 C 全部勾选。
    4. **S4 未启动**：POC 闸门（§10.2）未执行，按方案自身规则不进入 FB-02~FB-08；F-07 仍待业务立项。
    5. 门禁矩阵与基线 diff 口径按实测更新（diff 由 3 类扩为 5 类）。
  - **v3.0（本版）**：S1~S3 交付后复验（代码级 + 全门禁重跑），修复 13 项遗留缺陷，逐项见 §11：
    1. **功能失效 4 项**：经典设计器「已配置事件」提示条键名不匹配（永久不显示）；「我的已办」撤回后列表不刷新；`spel`/`category`/`leave` 的 `v-access` 落在 `Popconfirm` 子元素上（留下空触发器）；实例列表 `VxeGrid` 的 `id` 与流程定义页重复。
    2. **权限口径 3 项**：`getTask`/`currentTaskAllUser`/`getNextNodeList`/`getBackTaskNode` 仅需登录；`GET /workflow/event/wait/list` 借用 `workflow:instance:list`；前端撤回/催办/改派/撤销/删除按钮缺权限码门禁。
    3. **读模型 2 项**：`FormPath` 回退用 `??`（空串不回退）；已办/抄送投影未做定义级回退。
    4. **测试基础设施 1 项**：`WorkflowE2EHostFactory` 未注入 `Redis:Configuration`，干净机器上 7 例全红（v2.0 的"7/7"依赖外部环境变量）。
    5. **事件运维 2 项**：`MESSAGE_START` 行无法手动触发（后端支持）；运维页默认被 `timerOnly=true` 过滤掉消息类等待行。
    6. **文档漂移 1 项**：删除已不存在的 `db/seeds/*.sql` 引用、未落地的 `ActionName` 描述，门禁数字按实测回填。
    7. **S4 仍未启动**，§10 结论不变。
- 依据：《工作流模块功能梳理与验收报告》（2026-11-20）、《在线表单设计模块技术评估》（2026-11-20 实测）、本版 §2 的代码级复核（2026-11-20）。
- 上游承接：`workflow-remediation-plan.md`（后端正确性，已收口 v2.0）、`workflow-frontend-migration-plan.md`（设计器原生化，已收口 v2.0）。
- 定位：`dotnet10-milestone-plan.md` **M5（工作流切流）** 的前端链路收口；后端引擎正确性不再作为本方案内容。
- 前置约束：**项目尚未发布，不保留兼容层与过渡方案**。旧数据迁移、双写、灰度开关、静默降级一律不做，直接一次改到位；已声明不支持的能力保持"保存期显式拒绝"，不做静默降级。

---

## 0. 结论摘要

### 0.1 交付状态总览

| 批次 | 任务 | 状态 | 验收载体 |
|---|---|---|---|
| **S1 止血** | W-01 审批按钮默认兜底、W-02 演示流程对齐、W-03 权限码纠正 | ✅ 完成 | 后端 4 例 + 人工走查项见 §7.4 |
| **S2 能力补齐** | W-04 事件字段透传、W-05 业务表单对齐、W-06 拿回接入、W-07 催办接入、W-08 取消发布/挂起激活、W-09 事件等待运维页、W-10 全部待办权限收敛、W-11 通知选项收敛 | ✅ 完成 | 前端 6 例 + 后端 3 例 |
| **S2 评审增补** | W-15 事件投递越权、W-16 种子/权限码门禁、W-17 种子双后缀 | ✅ 完成 | 后端 2 例（门禁本身） |
| **S3 收尾** | W-12 表单引擎止损收口、W-13 前端卫生、W-14 能力边界提示面板 | ✅ 完成 | `pnpm lint`/`typecheck` + 代码审查 |
| **S4 在线表单**（可选） | FB-01 ~ FB-08 | ⛔ **未启动**（POC 闸门未执行，见 §10） | — |

**S1~S3 实测门禁结果（v3.0 复验后重跑，详见 §7.2）**：后端 `dotnet build` 0 error；ArchTests 38 ✅、ContractTests 36 ✅、UnitTests 412 ✅、Modules.Demo 22 ✅、Modules.Workflow 275 ✅、离线集成子集 131 ✅、**端到端（SQLite + 本机 Redis）8 ✅**；前端 `vue-tsc` 0 error、ESLint 0 problem（workflow 范围）、vitest 14 文件 89 例 ✅。

**端到端结论**（§7.5）：W-01/W-05/W-07/W-09/W-10/W-15 在真实 HTTP 管道 + SQLite + 真实 Redis 下全部按预期工作；v3.0 复验补修了 13 项遗留缺陷（§11），其中含 1 项端到端用例本身的环境依赖缺陷（`WorkflowE2EHostFactory` 未注入 Redis 连接串）。

### 0.2 关键判断（v2.0 修订后仍是四条）

1. **不改后端引擎语义**。验收发现的"逻辑漏洞"全部落在读模型/种子/前端；本次未触碰 `WarmFlowEngine`，`FlowEngineSqliteTests`(36) + `Remediation`(16) 行为基线未变。
2. **不实现子流程、不实现真汇聚、不实现顺签**。`workflow-remediation-plan.md` §8 已声明为能力边界，`ga-blockers-remediation-plan.md:200` 已判定源端同样未实现。本方案只做「在设计器内把这些边界明示出来」（W-14）。
3. **事件类节点只做"不丢失 + 只读可见"，不做编辑 UI**（ADR-12）——已落地为三层防护：模型透传 → 序列化写回 → 保存期按 `nodeCode` 通用合并兜底。
4. **在线表单不立项**（§10）。技术评估确认渲染适配包 `@form-create/antdv-next@3.3.6` 已可用，但官方设计器 `@form-create/designer@3.6.0` 强绑 Element Plus，且**当前无业务诉求**；POC 闸门未跑，按方案自身规则不启动。

### 0.3 评审修订摘要（v1.1 中被证伪/纠正的 9 条）

| # | v1.1 表述 | 核校结论 | 处置 |
|---|---|---|---|
| 1 | W-01「配置为空串 → 尊重刻意全关」 | **分支不可达**：前端两套设计器的 ext 序列化与后端 `WorkflowNodeEventConfig.ParseExt` **都会丢弃空值**，"全关"无法落库 | 语义改为「键缺失或值为空 → 默认集」；补 1 条用例锁定该语义；面板 `Desc` 说明 |
| 2 | W-01 根因只在后端 | MIMIC 面板确实未调用 `initExtDefaults`（经典设计器已调用），只做后端兜底会让"显式落库"永久缺失 | 后端兜底 + **MIMIC 面板补 `initExtDefaults`**（双层） |
| 3 | W-02「下拉改为拉取 `/workflow/definition/list`」 | 该端点要求 `workflow:definition:list`；请假页菜单只给 `workflow:leave:list`，**普通员工下拉恒空，等于没修** | 改为**业务页面编译期绑定 `flowCode='demo_leave'`**（与 `register.ts` 的 formPath 绑定同思路），删除 6 个不存在的 `leave1~leave6` 选项 |
| 4 | W-05/ADR-13「键 = `/workflow/leave/index`」 | 前端路由由菜单拼接：`workflow` + `leave` → **真实路由是 `/workflow/leave`**；写 `/index` 会让「重新编辑」跳 404 | 键与种子 `form_path` 均取 `/workflow/leave` |
| 5 | `FlowTaskQueryHandlers` 第二处投影"同改 FormCustom" | 该处（`LoadAsync`）`FormPath` 也**缺**定义级回退，v1.1 只提 FormCustom | 两处同时补齐 `FormCustom` 与 `FormPath` |
| 6 | W-06/W-07「在行操作列加按钮」 | 4 个任务页都是**卡片 + 右侧详情双栏**，没有行操作列；`flow-actions.vue` 只有 `myself/approve/admin` 三个分支 | 新增 `ApprovalType='finish'` 分支承载「撤回」；催办落在 `myself`（实例级）与 `admin`（任务级）分支 |
| 7 | 设计器路径 `views/workflow/designer/**` | 实际在 `views/workflow/components/designer/**` | 全部索引改正 |
| 8 | `serialize.ts:173` 是固定 `ext: '[]'` | L91 才是硬编码 `'[]'`（发起人节点），L173 是 `serializeExt(step.ext)` | 文档描述改正 |
| 9 | `leave-form.vue`「头注说用不上但仍被引用」 | 全仓**零引用**（唯一命中是自身） | 直接删除，无需先解引用 |

> 另有 2 条 v1.1 的判断经复核**成立**（不改）：ADR-08 后端兜底、ADR-10 实例 VO 增 `CurrentTaskIds`（一次 `IN` 查询，非 N+1）。

### 0.4 阅读指引

| 你要做什么 | 看哪一节 |
|---|---|
| 了解评审结论 | §2 四维评审 → §0.3 修订摘要 |
| 复核已落地的改动 | §4/§5 逐任务「落地实现」→ 附录 A 文件索引 |
| 复验补修的 13 项 | §11 缺陷清单（含证据与验证方式） |
| 动契约/权限码 | §2.6 落位表 → §6.2 基线重生成（5 类 diff 审查口径） |
| 验收 | §7.1 门禁矩阵 → §7.2 实测结果 → §7.4 待人工走查项 |
| 做在线表单 | §10 全章（**先过 POC 闸门**） |

---

## 1. 验收发现 → 任务映射

| # | 验收发现 | 严重度 | 任务 | 落位 | 状态 |
|---|---|---|---|---|---|
| 1 | 请假示例 `leave1~leave6` 与种子 `demo_leave` 不匹配，提交即失败 | P0 | **W-02** | 前端 + seed + 后端缺省码 | ✅ |
| 2 | MIMIC 设计器不写节点扩展默认值 → 审批页只剩「通过」 | P0 | **W-01** | 后端读模型 + 常量 + MIMIC 面板 | ✅ |
| 3 | 前端权限码错用 6 处、多个操作按钮无 `v-access` | P0 | **W-03** | 前端 | ✅ |
| 4 | 设计器保存丢弃 `eventType/eventName/attachedToNodeCode/interrupting` | P1 | **W-04** | 前端（模型 + 序列化 + 保存兜底） | ✅ |
| 5 | 业务表单 `flowComponentsMap` key 与 seed `form_path` 不对齐 | P1 | **W-05** | 前端 + seed + 读模型 | ✅ |
| 6 | 拿回（`takeBack`）无 api 无按钮 | P1 | **W-06** | 前端 + 新增 `finish` 面板类型 | ✅ |
| 7 | 催办（`urgeTask`）无 api 无按钮，且实例 VO 无 taskId | P1 | **W-07** | 前端 + DTO/读模型 | ✅ |
| 8 | 取消发布、实例挂起/激活 api 已封装但无按钮 | P1 | **W-08** | 前端 | ✅ |
| 9 | 事件等待行 8 个端点完全无前端 | P1 | **W-09** | 前端 + 种子 | ✅ |
| 10 | 「全部待办/全部已办」与个人待办同权限码，无范围 | P1 | **W-10** | 后端权限码 + 种子 + 基线 | ✅ |
| 11 | 通知方式可选邮件/短信但后端只发站内信 | P1 | **W-11** | 前端 | ✅ |
| 12 | 表单引擎 6 端点 + `flow_form` 表有名无实 | P2 | **W-12** | 前端 + 文档 | ✅ |
| 13 | console.log / 死代码 / `handleExportXml` 名不副实 | P2 | **W-13** | 前端 | ✅ |
| 14 | 8 条能力边界只有 2 条在设计器有提示 | P2 | **W-14** | 前端 | ✅ |
| **15** | **（评审新增）`POST /workflow/event/message/{eventName}` 无权限码，任何登录用户可投递事件启动/推进流程；`timer/scan` 借用 `workflow:instance:list`** | **P0（安全）** | **W-15** | 后端权限码 + 种子 | ✅ |
| **16** | **（评审新增）无「控制器权限码 ⊇ 种子」门禁，导致 `workflow:eventWait:*` 三码端点存在但普通角色无法授予** | **P1（治理）** | **W-16** | 测试 + 种子 | ✅ |
| **17** | **（评审新增）种子 `Add()` 双后缀缺陷：`workflow:definition:active:active`、`workflow:instance:currentList:currentList`、`monitor:cache:remove:remove`** | **P1（缺陷）** | **W-17** | 种子修正 | ✅ |

> S4（FB-01~FB-08，§10）不在本表内：它不是验收发现的缺陷，而是**能力增量**（在线表单设计）。第 12 项（表单引擎有名无实）的"止损"由 W-12 承接、"补齐"由 S4 承接。

**明确不做（本方案非范围）**

| 项 | 理由 |
|---|---|
| 子流程 / CallActivity | remediation §8-1 已声明；源端同缺 |
| 并行/包容网关中间汇聚（真汇聚） | §8-2 + ADR-02「业务暂无诉求」；保存期已拒绝，无误派办风险 |
| 顺签 `@sequence` | §8-3 + ADR-06「保存期拒绝」；需独立评审交互 |
| 邮件/短信通道接入 | 平台 P3 能力；本方案只做前端选项收敛（W-11） |
| 部门级「全部待办」数据范围 | 需 `flow_instance` 增 `CreateDept` 列 + 产品口径，单列 F-02 |
| 事件类节点编辑 UI | 3-4 人日且无业务诉求，单列 F-01 |
| `WarmFlowEngine`（1860 行）拆分 | remediation §6 已判「与业务迭代解耦」，本方案不触碰 |
| 4 个任务页 ~600 行重复抽取 | 纯整洁度、回归面大，登记技术债（§8.3） |

---

## 2. 多维评审记录（v2.0 新增）

### 2.1 产品经理视角

**问题真实性**：14 项验收发现中 **12 项属实**、2 项被高估或描述错误（§0.3 #1、#3）。

- 第 1 项（请假示例不可用）与第 2 项（审批只剩「通过」）是**真实且严重**的功能不可用，且都属于"演示链路跑不通"，直接影响 M5 切流验收。
- 第 3、5、6、7、8、9、10 项属"后端/接口已交付但前端不可达"，是真实的**能力交付不完整**（投入已花，收益为 0）。
- 第 4、11、12、13、14 项属实但业务影响有限，属"知情成本"类缺陷（用户/后续开发者会被误导）。

**方案必要性**：
- **必须做**：W-01、W-02、W-03（演示与安全底线）、W-04、W-05（数据丢失与呈现断链）、W-07（催办是审批场景的高频诉求）、W-10（越权可见是安全收紧）。
- **低成本高收益**：W-06、W-08、W-09、W-11、W-12、W-13（多为"已有后端补按钮"或纯清理）。
- **体验兜底**：W-14（把"看起来像缺陷"转成"已知限制"）。
- **暂不立项**：S4 在线表单。技术可行但**无业务诉求**，且是唯一需要新增前端运行时依赖的批次，收益/风险比不成立。

**业务逻辑完整性（评审补强）**：
- 审批按钮的默认集必须**单一来源**：设计器默认勾选与运行期兜底若各写一份，必然漂移 → 已改为共用 `WorkflowConstants.DefaultButtonPermissions`。
- "催办"的业务载体是**申请人催当前审批人**，因此 taskId 必须由实例侧下发（ADR-10），不能要求前端再发一次请求。
- 业务表单与流程定义的绑定关系应是**编译期绑定**（业务页知道自己是哪个流程），不该由用户在业务表单里选流程（否则可用请假数据发起报销流程）→ W-02 据此调整。

**是否最优解**：是。三条替代路线均被否决：
- ① 改引擎让节点自己写默认 ext —— 侵入引擎且无法覆盖手写 JSON；
- ② 前端兜底 —— 会分叉 MIMIC/CLASSIC 两套口径，且覆盖不了将来的 App/第三方客户端；
- ③ 为「演示流程」做一个通用的流程选择器 —— 引入权限依赖且业务语义错误（见 §0.3 #3）。

### 2.2 系统架构师视角

**前后端逻辑闭环**：所有断点都在"前端未接入 / 前端默认值 / 种子缺行"，没有一处需要改引擎语义 —— v1.1 的判断成立。清理后链路补全度从约 60% 提升到验收报告口径的 ~95%（剩余为 F 系列需求）。

**架构合理性（评审补强 3 条）**：

- **A1（安全，已修）**：`FlowEventController.Message` 原为"仅需登录"，`ScanTimers` 借用 `workflow:instance:list`。
  - 影响：任何登录用户可 `POST /workflow/event/message/{eventName}`，按事件名匹配"消息启动订阅"并**新建实例**，或唤醒实例上的消息捕获/边界事件推进流程。
  - 处置（W-15）：新增 `workflow:event:message` / `workflow:event:scan` 两码，种子补齐，基线重生成。
- **A2（治理，已修）**：`workflow:eventWait:list/query/trigger` 三码在控制器与 `permissions.baseline.json` 中**早已存在**，但 `InstallSeedData` 无对应按钮行 → 除超管外无人可被授予（端点永远 403）。
  - v1.1 把它描述为"新增权限码 + 重生成基线"是错的：**码已存在，缺的是种子行**。
  - 处置（W-09/W-16）：补 3 个按钮 + 1 个菜单；新增一致性门禁防复发。
- **A3（治理，已修）**：
  - 原种子 `Add(…, "workflow:definition:active", "active")` 等 3 处因 `Add` 内部 `$"{module}:{action}"` 拼接产生**双后缀**（`…:active:active`）→ 等价于这两个权限码从未被真正种下（W-17）。
  - 收紧 `pageByAllTask*` 到 `workflow:task:all` 后，`workflow:task:list` 从契约基线消失（无端点引用），会与 Java 源端对账产生 Java-only；且个人待办/已办/抄送三个端点原本**无权限码**、与菜单 `perms` 不一致。
  - 处置：给三个个人范围端点补 `workflow:task:list`（"菜单可见 = 接口可调用"），恢复该码；菜单 509「我的文档」的 `perms` 由 `workflow:task:list` 改为 `workflow:instance:currentList`（它实际调用 `pageByCurrent`）。

**与现有架构的兼容性**：
- 读取能力全部走既有 `IFreeSql` 读模型（模块 `ReadModels/`），Application 层零 FreeSql —— 符合 `backend/AGENTS.md` 硬约束。
- `CurrentTaskIds` 是 DTO 计算字段，**零 DDL**；`flow_form`/`flow_event_wait` 现有列满足需求。
- 权限码新增走既有"允许新增、禁止变更"的契约门禁；超管全通（`PermissionAuthorizationFilter`）不受影响。

**ADR 复核**：ADR-08/09/10/11/12/13/14/15/16 全部保留，其中 ADR-13 的取值被修正（§0.3 #4）。新增 3 条 ADR（§2.3）。

### 2.3 架构决策记录（含 v2.0 新增）

| 编号 | 决策点 | 结论 | 说明 |
|---|---|---|---|
| ADR-08 | 审批按钮可见性由谁决定 | **后端在读模型兜底，前端只消费** | 一处兜住所有客户端（含将来 App/第三方）。默认集只覆盖「驳回/抄送/终止/附件」4 项通用能力，「加签/转办/委托/pop」仍 opt-in |
| ADR-09 | 设计器未知字段丢失的兜底位置 | **前端为主（透传槽 + 原字段合并），后端不动** | 后端 `FlowDefinitionJson` 已双向映射四字段，缺口纯在前端 |
| ADR-10 | 催办所需 taskId 从哪来 | **实例 VO 增 `CurrentTaskIds`**，而非新增端点 | 按 instanceIds 一次 `IN` 查询，非 N+1 |
| ADR-11 | 「全部待办」如何收敛可见范围 | **新增独立权限码 `workflow:task:all`** | 数据范围（按部门）需新增列 + 产品口径，属需求变更 |
| ADR-12 | 事件类节点本期做到哪一步 | **只读展示 + 透传不丢失，不做编辑 UI** | 三层防护：模型透传 → 序列化写回 → 保存期按 nodeCode 合并 |
| ADR-13 | 业务表单映射键的约定 | **键 = 业务页面真实路由路径** | `/workflow/leave`（菜单 `workflow`+`leave` 拼接），同时服务"审批页渲染业务字段"与"重新编辑跳转" |
| **ADR-17**（v2.0） | 按钮权限"未配置"与"配置为空"是否区分 | **不区分：键缺失或值为空 → 默认集** | 双端序列化与 `ParseExt` 都丢弃空值，"全关"不可表达；硬做出"全关"会产生不可测分支 |
| **ADR-18**（v2.0） | 个人待办/已办/抄送端点是否要权限码 | **要，统一 `workflow:task:list`** | 与菜单 `perms` 对齐（菜单可见 ⇒ 接口可调用）；同时避免该码从契约基线消失 |
| **ADR-19**（v2.0） | 事件投递/扫描权限归属 | **独立 `workflow:event:message` / `workflow:event:scan`** | 不借用流程实例/任务权限；便于只授给集成账号与运维账号 |
| ADR-14 | 在线表单渲染引擎选型（S4） | `@form-create/antdv-next`（3.3.6）只做渲染，设计器自研 | 官方设计器强绑 Element Plus，违反"UI 层全 antdv-next"硬约束 |
| ADR-15 | rule JSON 存储格式归谁定（S4） | 前端自定义（含 `version` 外壳），后端只存字符串 | 换渲染引擎不需迁移数据 |
| ADR-16 | 在线表单与业务表单的关系（S4） | 双轨并存，按 `formCustom` 分流 | 提交路径不同（`execute/handle` vs `completeTask`） |

### 2.4 高级程序员视角（重复与冗余排查）

| # | 现象 | 结论 |
|---|---|---|
| D1 | 4 个任务页（`taskWaiting`/`taskFinish`/`taskCopyList`/`allTaskWaiting`）结构几乎一致，约 600 行重复 | **不重构**（回归面大、无测试护栏）→ 但**新按钮不得各页各写一份**：全部落在 `flow-actions.vue` 的分支里，页面只传 `type` |
| D2 | 三处 `messageTypeOptions` 完全重复（新宝/审批/驳回） | 收敛为单元素数组；**不抽公共模块**（5 行代码，抽象成本高于收益），加注释说明为何只有站内信 |
| D3 | `leave-form.vue`（0 引用）、`leaveEdit.vue`（仅被 register.ts 字符串引用） | 均删除；`startWorkFlow` 只保留 `leave-drawer` 一处调用 |
| D4 | 两套设计器各需一套"事件字段透传"逻辑 | 收敛到 `designer/property/property-format.ts` 的 `NODE_EVENT_FIELDS`/`pickNodeEvent`/`hasNodeEvent`/`mergeNodeEvents`，两套设计器只调不重写 |
| D5 | 设计器默认按钮表在 `GetNodeExtQueryHandler` 与运行期兜底各写一份 | 收敛到 `WorkflowConstants.DefaultButtonPermissions`，元数据侧改为 `Contains()` 推导 |
| D6 | `handleExportXml`（实际导出 JSON）、`approval-form.vue` 里 `variables?: any; // 这个干啥的` 等误导命名/注释 | 重命名 + 补真实注释 |
| D7 | `console.log` 残留 5 处 | 全清（保留 `use-logic-flow-canvas.ts` 的 `console.error`，那是错误日志） |
| D8 | 死代码/冗余 api 封装（6 个在线表单方法 0 调用） | **保留**并加「在线表单专用，无调用点属预期」注释，避免被当死代码清理后 S4 二次返工 |

### 2.5 质量保障视角（可落地性审查）

**v1.1 的测试方案有 3 个缺口，本轮已补齐**：

| 缺口 | 补齐方式 | 结果 |
|---|---|---|
| W-01 只有 4 条后端用例，未覆盖"MIMIC 新建节点不写 ext"的端到端语义差异，且有一条用例本身依赖了不可达的"全关"分支 | 4 条用例改为「未配置→默认集 / 显式配置→以配置为准 / 空值→等价未配置 / 设计器默认勾选与运行期同源」 | `FlowEngineSqliteTests.LinkRepair.cs` 4 例 ✅ |
| W-04 计划只有前端用例，但"保存兜底"这一层最难测 | 6 例：parse 保留 / serialize 往返 / merge 兜底 / merge 不覆盖不凭空补 / 空值忽略 / 无事件不凭空产生 | `event-passthrough.test.ts` 6 例 ✅ |
| 没有任何"种子 vs 控制器权限码"门禁，导致 A2 长期无人发现 | 新增 2 例门禁（双向校验，见 W-16） | `SeedPermissionCoverageTests` 2 例 ✅（**上线即抓出 A2 的 3 处双后缀 + eventWait 缺行**） |

**计划外的验收盲区（如实登记）**：§7.4 的 10 个人工端到端场景需要真实库 + 前端联调环境，本轮只完成代码级 + 自动化门禁验证；已按场景逐条给出可执行步骤，交给联调阶段执行。

### 2.6 逐任务落位表（层级 / 契约 / 基线 / DDL）

| 任务 | 后端层 | 新增契约 | 动 OpenAPI 基线 | 动权限基线 | 动 DDL |
|---|---|---|---|---|---|
| W-01 | Domain（常量）+ ReadModels（兜底） | 否 | 否 | 否 | 否 |
| W-02 | Application（缺省 flowCode） | 否 | 否 | 否 | 否 |
| W-03 | — | 否 | 否 | 否 | 否 |
| W-04 | —（后端双向映射已完整） | 否 | 否 | 否 | 否 |
| W-05 | ReadModels（FormCustom/FormPath 回退） | 否 | 否 | 否 | 否 |
| W-06 | — | 否 | 否 | 否 | 否 |
| W-07 | Dtos + ReadModels | 否（DTO 加字段） | **是**（schema 增 `currentTaskIds`） | 否 | 否 |
| W-08 | — | 否 | 否 | 否 | 否 |
| W-09 | Install 种子 | 否 | 否 | 否（码已存在） | 否 |
| W-10 | Controllers + Install 种子 | 否 | 否 | **是**（+`workflow:task:all`，`task:list` 改挂 3 个端点） | 否 |
| W-11 | — | 否 | 否 | 否 | 否 |
| W-12 | — | 否 | 否 | 否 | 否 |
| W-13 | — | 否 | 否 | 否 | 否 |
| W-14 | — | 否 | 否 | 否 | 否 |
| **W-15** | Controllers + Install 种子 | 否 | 否 | **是**（+`workflow:event:message`、`+workflow:event:scan`） | 否 |
| **W-16** | —（测试 + Infrastructure `InternalsVisibleTo`） | 否 | 否 | 否 | 否 |
| **W-17** | Install 种子 | 否 | 否 | 否 | 否 |
| **FB-01~FB-08** | 见 §10（未启动） | — | — | — | — |

> S1~S3 唯一涉及 DDL 的可能性是 F-02（部门级数据范围），本方案不做；S4 的 `flow_form` 表由 CodeFirst 早已建好，CRUD 不新增列。

---

## 3. 架构可行性评估：可直接复用的既有能力

| 能力 | 现状 | 本次如何用 |
|---|---|---|
| 模块纵向切片 + Ports | `WorkflowModule.cs` 装配仓储/引擎/责任链 | 新增读取能力全部走既有 `IFreeSql` 读模型，**未新增端口** |
| Mediator CQRS + 事务管道 | 写命令 `ITransactionalCommand`，读走 `IQueryHandler`（ReadModels 直出） | W-07 的 `CurrentTaskIds` 在 `FlowInstanceQueryHandlers` 批量填充，Application 层零 FreeSql |
| FreeSql CodeFirst 自动同步 | `UseAutoSyncStructure(true)` + 启动 Validate | **零 DDL**（`CurrentTaskIds` 是 DTO 计算字段） |
| Contracts 契约层 | `IMessageService`（站内信）、`ICurrentUser`、`ISystemDirectory` | W-07 催办复用既有 `WorkflowUrgeService`（`IMessageService` 通道），不改通道实现 |
| 权限目录基线 | `ContractTests/PermissionCatalogTests`：动作→权限码清单，精确一致 | W-10/W-15 改码 → 走 `RUOYI_CONTRACT_UPDATE=1` 重生成 + 人工审查 |
| 超管全通 | `PermissionAuthorizationFilter` `if (loginUser.IsSuperAdmin) return;` | 新增权限码对超管零影响；普通角色需在角色管理按需授予 |
| 前端动态路由 | `router/access.ts` 菜单接口 → `import.meta.glob('../views/**/*.vue')` | W-09 新页面只需加菜单种子 + 落地 vue 文件 |
| 前端权限指令 | `components/access/directive.ts` `v-access:code` → 无权限时 `el.remove()`（隐藏而非禁用） | W-03 全量改用 `workflow:*` 码；W-08 用同一指令 |
| 字典语义化键 | `wf_business_status`/`wf_task_status` 字符串键 | W-09 页面状态列复用同一口径，未引入数字键 |
| 消息通道 | `WarmFlowEngine.NotifyNextHandlersAsync` 仅站内信 | W-11 前端隐藏邮件/短信选项，**不动后端 messageType 契约** |

---

## 4. 缺陷修复任务明细（S1 / S2）

> 每个任务保留「现状（核校后）」+「落地实现」+「验收」。行号以 2026-11-20 提交前状态为准。

### W-01 审批按钮权限默认兜底 【P0 · 1.0 人日】✅

**现状（核校）**：审批按钮由节点 `ext.ButtonPermissionEnum` 驱动；`FlowTaskQueryHandlers` 未配置时返回空数组 → MIMIC 新建节点审批页只剩「通过」。MIMIC 的 `ApprovalNodePanel` 从不调用 `initExtDefaults`（经典设计器的 `between.vue` 调用了）。**且双端序列化都会丢弃空值**，"刻意全关"不可表达（§0.3 #1）。

**落地实现**：
1. `Domain/WorkflowConstants.cs` 新增 `EXT_BUTTON_PERMISSION` 与 `DefaultButtonPermissions = ["copy","back","termination","file"]`。
2. `ReadModels/FlowTaskQueryHandlers.cs` 改为「键缺失或值为空 → 默认集」。
3. `ReadModels/WarmFlowDesignerQueryHandlers.cs` 的按钮表去掉硬编码 `Selected`，改为 `DefaultButtonPermissions.Contains(...)` 推导，消除双份口径。
4. `designer/mimic/panels/ApprovalNodePanel.vue` 加载 node-ext 后调用 `initExtDefaults`（与经典设计器对齐）→ 新节点显式落库。

**验收**：`FlowEngineSqliteTests.LinkRepair.cs` 4 例（未配置→默认集 / 显式配置→以配置为准 / 空值→等同未配置 / 设计器默认勾选 == 运行期默认集）✅

### W-02 请假示例流程编码与办理人对齐 【P0 · 0.5 人日】✅

**现状（核校）**：`leave/data.tsx` 写死 `leave1~leave6`；实际种子只有 `demo_leave` → 提交 100% 失败；办理人 `userList:['1','3','4']` 与 `businessTitle` 均为硬编码。**后端 `SubmitTestLeaveCommandHandler` 同样缺省 `"leave1"`**（v1.1 漏记）。

**落地实现**：
1. `leave/data.tsx` 删除 `leaveFlowOptions`，改为导出 `LEAVE_FLOW_CODE = 'demo_leave'` 常量（含"业务页与流程定义是编译期绑定"的注释）。
2. `leave/leave-drawer.vue` 删除流程下拉，改为只读「绑定流程」展示；移除 `userList`/`businessTitle` 硬编码（标题取请假单自身起止日）。
3. 后端 `TestLeaveCommands.cs` 新增 `SubmitTestLeaveCommandHandler.DefaultFlowCode = "demo_leave"` 并替换 `"leave1"`。
4. 演示流程由 `WorkflowInstallSeedContributor` 代码种子写入（`DemoFlowCode = "demo_leave"`），本次只补定义级 `form_path`（见 W-05）；仓库已无种子 SQL。

**验收**：人工 §7.4-1（空白库 → 请假单提交并起流程 → 经理待办）。

### W-03 前端权限码纠正与按钮级权限补齐 【P0 · 0.5 人日】✅

**落地实现**（13 处，实际比计划多 3 处）：

| 文件 | 现状 | 改为 |
|---|---|---|
| `processDefinition/index.vue` 批量删除 | `system:user:remove` | `workflow:definition:remove` |
| 同上 部署 | `system:user:add` | `workflow:definition:import` |
| 同上 新增 | `system:user:add` | `workflow:definition:add` |
| 同上 编辑信息 / 设计流程 | 无 | `workflow:definition:edit` |
| 同上 删除流程 | 无 | `workflow:definition:remove` |
| 同上 发布/取消发布 | 无 | `workflow:definition:publish` |
| 同上 复制流程 | 无 | `workflow:definition:copy` |
| 同上 导出 JSON | 无 | `workflow:definition:export` |
| `processInstance/index.vue` 批量删除 | `system:user:remove` | `workflow:instance:remove` |
| 同上 作废流程 | 无 | `workflow:instance:invalid` |
| 同上 删除流程 | 无 | `workflow:instance:remove` |
| 同上 挂起/恢复（新增） | — | `workflow:instance:active` |
| 同上 **流程预览** | 无 | `workflow:instance:query`（该弹窗调 `flowHisTaskList`，就需要 query） |
| 同上 **变量查看** | 无 | `workflow:instance:variableQuery` |
| `spel/index.vue` ×4 | `system:config:*` | `workflow:spel:add/edit/remove` |

⚠️ `v-access` 是 `mounted` 时 `el.remove()`，只能落在具名元素上，不能落在 `<template>` 根。

### W-04 设计器事件字段透传（防数据丢失） 【P1 · 1.0 人日】✅

**落地实现（三层）**：
1. `designer/property/property-format.ts` 新增 `NODE_EVENT_FIELDS` / `pickNodeEvent` / `hasNodeEvent` / `mergeNodeEvents`（白名单合并，字段名与 DefJson 一致，避免两套命名映射）。
2. **MIMIC**：`model/types.ts` 的 `ApprovalStep` 增 `event?: NodeEventFields`；`parse.ts` 读取；`serialize.ts` 在 `buildApproval` 写回。
3. **CLASSIC**：`classic/core/tool.ts` 的 `json2LogicFlowJson` 把四字段放进 `node.properties.event`，`logicFlowJsonToWarmFlow` 反向写回。
4. **保存兜底**：`MimicDesigner.handleSave`（新增 `originalDef` ref）与 `flow-designer.handleSave`（用 `defData`）都调用 `mergeNodeEvents(原始定义, 序列化结果)`。
5. **只读可见**：`classic/property/between.vue` 与 `mimic/panels/ApprovalNodePanel.vue` 在节点带事件时显示只读提示条（"事件配置需在流程 JSON 中维护，设计器暂不提供编辑（保存不会丢弃该配置）"）。

**验收**：`event-passthrough.test.ts` 6 例 ✅ + 既有 80 例无回归。

### W-05 业务表单呈现链路对齐 【P1 · 0.5 人日】✅

**落地实现**：
1. `register.ts` 键改为 **`/workflow/leave`**（真实路由，见 §0.3 #4），并注释说明取值规则。
2. 代码种子 `WorkflowInstallSeedContributor` 的 `demo_leave` 定义 `FormPath` 改为 `/workflow/leave`。
3. 删除 `leave/leaveEdit.vue`（无路由中转页）与 `leave/leave-form.vue`（0 引用）。
4. `components/approval-details.vue` 重写：`formCustom==='Y'` 不查组件映射（避免把数字表单 id 当路由）；未命中时渲染明确空态文案（区分"未绑定""未注册""在线表单未启用"三种原因）。
5. **顺带修 `FlowTaskVo.FormCustom`/`FormPath` 回退**：`FlowTaskQueryHandlers` 两处投影（列表 + `LoadAsync`）都改为 `string.IsNullOrEmpty(t.FormCustom) ? d.FormCustom : t.FormCustom` 与 `t.FormPath ?? d.FormPath`。

**验收**：`W05_任务详情_定义级FormCustom应回退到定义`（同时断言列表投影与详情投影同口径）✅ + 人工 §7.4-2。

### W-06 拿回（takeBack）前端接入 【P1 · 0.5 人日】✅

**落地实现**：
1. `api/workflow/task/index.ts` 新增 `takeBack({ hisTaskId, message })`。
2. `components/type.d.ts` 新增 `ApprovalType='finish'`；`approval-panel.vue` 的 `showFooter` 对 `finish` 只在实例处于 `back/draft/waiting` 时渲染页脚。
3. `flow-actions.vue` 新增 `type === 'finish'` 分支：「撤回审批」→ 二次确认 → `takeBack` → `reload`。
4. `task/taskFinish.vue` 由 `type="readonly"` 改 `type="finish"`。

**验收**：人工 §7.4-4。失败文案（"后续节点已办理"）由统一 http 管线弹出，前端不特判。

### W-07 催办（urgeTask）前端接入 + 实例 VO 增量 【P1 · 1.5 人日】✅

**落地实现**：
1. `Dtos/FlowInstanceDtos.cs` 的 `FlowInstanceVo` 增 `IReadOnlyList<long>? CurrentTaskIds`。
2. `ReadModels/FlowInstanceQueryHandlers.cs` 新增 `FillCurrentTaskIdsAsync`：按运行态 instanceIds **一次 `IN`** 查 `flow_task`（`BETWEEN` + `PENDING` + 未删除），`GroupBy` 后回填。
3. 前端 `TaskInfo` 补 `currentTaskIds?: string[]`（说明仅 `pageByCurrent` 返回）。
4. `api/workflow/task/index.ts` 新增 `urgeTask({ taskIdList, message })`（返回通知人数）。
5. `flow-actions.vue`：`myself` 分支（实例级，`flowStatus==='waiting' && currentTaskIds.length`）与 `admin` 分支（任务级，`row.id`）各加「催办」，用 `approveWithReasonModal`（新增 `okDanger` 参数）收集催办说明，成功后 toast「已通知 N 人」。

**验收**：`W07_我发起的_运行态实例应回填当前待办任务id`、`W07_我发起的_已结束实例不应回填当前待办任务id` ✅ + 人工 §7.4-5。

### W-08 取消发布 / 实例挂起激活按钮 【P1 · 0.5 人日】✅

**落地实现**：
1. `processDefinition/index.vue`：发布/取消发布改成 `v-if="!row.isPublish" / v-else` 两个 `Popconfirm`（原实现用一个 `Popconfirm` + `v-else` 空 span，无法承载第二个动作），新增 `handleUnPublish`。
2. `processInstance/index.vue`：运行中行新增「挂起/恢复」（按 `activityStatus === 1` 切换文案与 `active` 入参），新增 `handleActive`。

**验收**：人工 §7.4-8。

### W-09 事件等待行运维页 【P1 · 2.0 人日】✅

**落地实现**：
1. 种子：`WorkflowInstallSeedContributor` 新增菜单 `…11661`「事件等待」（`workflow/eventWait/index`，perms `workflow:eventWait:list`）+ 按钮 `…11662/11663`（`workflow:eventWait:query/trigger`）。工作流菜单已迁出核心 `InstallSeedData`，ID 落在 Workflow 段 `[1761400000000011500, 1761400000000012000)`。
2. 前端 `api/workflow/eventWait/index.ts`：`list`/`summary`/`detail`/`trigger`/`revive` + `event/timer/scan`，含 `EventWaitItem` 类型。
3. 前端 `views/workflow/eventWait/index.vue`：4 张统计卡（WAITING/RUNNING/RETRY/DEAD，DEAD 红）、状态与事件类型多选筛选、VxeGrid 列表、行操作「手动触发（仅 TIMER_START）」「复活（仅 DEAD）」「详情」（Modal + Descriptions 展示 payload/lastError/重试与触发次数）、工具栏「立即扫描」。
4. **可观测补强无需新增**：`ScanEventTimersCommandHandler.MarkFailureAsync` 早已在置 DEAD 时打 `LogError`（v1.1 的"可选补强"实际已完成）。

**验收**：人工 §7.4-9。

### W-10 「全部待办/全部已办」权限收敛 【P1 · 1.0 人日】✅

**落地实现**：
1. `FlowTaskController`：`pageByAllTaskWait`/`pageByAllTaskFinish` 改 `workflow:task:all`；**同时** `pageByTaskWait`/`pageByTaskFinish`/`pageByTaskCopy` 补 `workflow:task:list`（ADR-18）。
2. 种子（`WorkflowInstallSeedContributor`）：新增按钮 `…11664` `workflow:task:all`；「全部待办」菜单（`…11631`，`allTaskWaiting`）perms 改 `workflow:task:all`；「我发起的」（原「我的文档」，`…11629`）perms 用 `workflow:instance:currentList`（对齐它实际调用的端点）。
3. 权限基线重生成（§6.2）。

**验收**：人工 §7.4-10。

### W-11 通知方式选项收敛 【P1 · 0.2 人日】✅

三处 `messageTypeOptions` 收敛为 `[{ disabled: true, label: '站内信', value: '1' }]`，保留 `messageType` 请求字段与后端契约不动。

### W-15 事件投递/扫描端点权限收紧 【P0 · 0.3 人日】✅（评审新增）

**现状**：`FlowEventController.Message`（`POST /workflow/event/message/{eventName}`）无 `[RequirePermission]`——任何登录用户可投递事件，按事件名匹配"消息启动订阅"**新建实例**，或唤醒实例上的消息捕获/边界事件推进流程；`ScanTimers` 借用 `workflow:instance:list`。

**落地实现**：新增 `workflow:event:message` / `workflow:event:scan` 两码，种子在 `WorkflowInstallSeedContributor` 的 `WorkflowDirId` 下补两个按钮行（`…11665/11666`），基线重生成。

### W-16 种子 / 权限码一致性门禁 【P1 · 0.3 人日】✅（评审新增）

**落地实现**：新增 `backend/tests/RuoYi.Modules.Workflow.Tests/SeedPermissionCoverageTests.cs` 2 例：
1. **控制器声明的权限码必须能在种子中找到**（双向门禁的正向）——否则线上除超管外无人可授予，端点永远 403。
2. **工作流按钮权限码必须至少被一个端点使用**——否则前端 `v-access` 永远失效（防"种了没用"的孤儿码）。

配套：`RuoYi.Infrastructure.csproj` 增加 `InternalsVisibleTo("RuoYi.Modules.Workflow.Tests")`（`InstallSeedData` 是 internal，这是唯一读取入口）。

**该门禁上线即抓出 2 类真实缺陷**：A2（eventWait 三码缺种子）与 W-17（3 处双后缀）——证明门禁有效。

### W-17 种子 `Add()` 双后缀缺陷 【P1 · 0.1 人日】✅（评审新增）

`Add(parentId, module, params actions)` 内部按 `$"{module}:{action}"` 拼接；原三处把动作也写进了 module，产生 `workflow:definition:active:active`、`workflow:instance:currentList:currentList`、`monitor:cache:remove:remove`。**等价于「激活/挂起」与「我发起的」两个权限从未真正可授予**。修正为 `workflow:definition`+`active`、`workflow:instance`+`currentList`、`monitor:cache`+`remove`，并在 `Add()` 调用处加注释警示。

---

## 5. 功能完善与收尾（S3）

### W-12 表单引擎止损收口 【P2 · 0.3 人日】✅

1. `api/workflow/designer/index.ts` 六个方法（`publishedForm`/`formContent`/`saveFormContent`/`executeLoad`/`executeHisLoad`/`executeHandle`）各补注释：「在线表单专用（见本方案 §10）；当前无调用点属预期」，并注明"在线表单必须走 `execute/handle`，业务表单走 `completeTask`"。
2. 两处 Tooltip 文案由"栈冲突"改为「在线表单设计待立项（S4）；当前请使用业务表单路径」。
3. `processDefinition/design.vue` 表单路径：`formPathList` 为空时给出明确空态文案（"表单库为空或在线表单未启用，请直接填写业务页面路由路径 + 需在 register.ts 登记"），不再静默降级为输入框。
4. 后端零改动（6 端点与 `flow_form` 表全保留）。
5. 三处旧文档结论已纠正（附录 B）。

### W-13 前端卫生清理 【P2 · 1.0 人日】✅

| 项 | 处理 |
|---|---|
| `console.log` 5 处（`allTaskWaiting.vue` ×2、`processInstance/index.vue`、`spel/spel-modal.vue`、`components/user-select-modal.vue`） | 全删 |
| 死代码 `leave-form.vue`（0 引用）、`leaveEdit.vue`（无路由中转页） | 删除 |
| `handleExportXml` 实际下载 JSON | 重命名 `handleExportJson`，按钮文案「导出 JSON」 |
| 导出 `postWithMsg` + blob 会弹成功提示 | 改 `post`（不弹 msg），失败仍由管线提示 |
| 模板 TODO 注释 | `category-tree.vue` 的「适配 antdv-next」已删；`approval-card.vue` 的「事件没有用到」改为真实注释；`apply-modal.vue` 的 `variables?: any; // 这个干啥的` 改为真实说明 |
| `activeStatus` 语义注释 | 补注释说明「1=激活，与系统其他 status 列方向相反，不是笔误」 |

**不执行**：4 个任务页约 600 行重复抽 composable（技术债，§8.3）。

### W-14 设计器能力边界提示面板 【P2 · 0.5 人日】✅

1. 新增 `designer/designer-capability-dialog.vue`（按钮 + Modal，10 条边界：子流程 / 网关中间汇聚 / 顺签 / 事件节点只读 / 在线表单待立项 / 开始结束唯一 / 驳回只能回前置 / 改编码事件失效 / 已发布不可原地编辑 / 编码唯一），每条带类型标签（不支持/保存期拒绝/只读透传/待立项/限制/注意事项）。
2. 接入两套设计器：`classic/designer-header.vue` 与 `MimicDesigner.vue` 工具栏。
3. 就地提示：MIMIC 分支已有「分支将在结束节点汇聚」；事件只读条随 W-04 落地；文案与 `WorkflowMessages.PARALLEL_JOIN_UNSUPPORTED` / `SEQUENCE_UNSUPPORTED` 的拒绝语义对齐。

---

## 6. 数据与迁移影响

### 6.1 表结构

**S1~S3 无 DDL**。`FlowInstanceVo.CurrentTaskIds` 是查询期计算字段；W-01/W-10/W-15 不涉及持久化变更；`flow_event_wait` 现有列已满足 W-09 展示需求。

### 6.2 基线变更（v2.0 为 5 类，v3.0 增 1 类）

```powershell
# 仅在确认 diff 符合预期后执行；生成结果必须人工逐行审查再提交
$env:RUOYI_CONTRACT_UPDATE=1
dotnet test backend/tests/RuoYi.ContractTests
Remove-Item Env:RUOYI_CONTRACT_UPDATE
```

**`permissions.baseline.json` 的允许 diff**：

1. `FlowTaskController.PageByAllTaskWait` / `PageByAllTaskFinish`：`workflow:task:list` → `workflow:task:all`；
2. `FlowTaskController.PageByTaskWait` / `PageByTaskFinish` / `PageByTaskCopy`：`<authenticated>` → `workflow:task:list`；
3. `FlowEventController.Message`：`<authenticated>` → `workflow:event:message`；`ScanTimers`：`workflow:instance:list` → `workflow:event:scan`；
4. `codes` 新增 `workflow:event:message`、`workflow:event:scan`、`workflow:task:all`（`workflow:task:list` 保留）；
5. OpenAPI schema → `FlowInstanceVo` 新增 `currentTaskIds`；
6. **（v3.0）**`FlowTaskController.GetTask` / `CurrentTaskAllUser` / `GetNextNodeList` / `GetBackTaskNode`：`<authenticated>` → `workflow:task:list`；`FlowEventController.List`：`workflow:instance:list` → `workflow:eventWait:list`。仅改权限归属，`codes` 无新增。

> v3.0 的 6 类 diff 均用手工精确编辑完成（未跑 `RUOYI_CONTRACT_UPDATE=1`），避免生成器把既有 `/mcp` 漂移混进提交；`RuoYi.ContractTests` 36 例通过即证明基线与代码一致。

> ⚠️ 生成器会把此前漏提交的 `/mcp`（`GET/DELETE /mcp`）一并写入；这两条与本次改动无关，已在提交前手工剔除，保持 diff 可审。下次重生成仍会出现，属既有基线滞后，建议单独提交一次。

### 6.3 种子与存量库

**项目未发布，不保留存量库迁移脚本。** 菜单/按钮/权限码全部以 `WorkflowInstallSeedContributor` 的 C# 声明为唯一来源，落库由 `InstallSeedWriter` 完成：

- 空白库：安装即得到正确菜单、按钮、权限码与演示定义 `form_path='/workflow/leave'`。
- 已装过的开发/联调库：重装或 `Seeds:AutoSync` 缺补即可；不要手工 `UPDATE sys_menu`。
- 角色授权：模块声明的 `SelfServiceMenuIds` 自动授予「仅本人」演示角色（含 `workflow:instance:cancel`，用于申请人撤销自己的申请）；其他角色在角色管理按需授予。

### 6.4 对既有数据的影响

项目未发布，无存量数据兼容问题；联调环境重置库即可。仅以下语义变化需在联调说明中告知：

1. 「全部待办」需要独立的 `workflow:task:all`，普通员工角色默认不可见。
2. 审批页的「驳回/终止/抄送/附件」对**未配置节点扩展**的流程默认出现（W-01 兜底），不再需要逐节点配置。
3. 撤回/催办/改派/流程干预按 `workflow:task:edit` 显隐，撤销申请按 `workflow:instance:cancel` 显隐 —— 无权限角色不再"点得到但 403"。

---

## 7. 验收标准与门禁

### 7.1 门禁矩阵

| 门禁 | 命令 | 触发批次 |
|---|---|---|
| 构建 | `dotnet build RuoYi.Net.slnx`（0 error） | 全部 |
| 架构 | `dotnet test tests/RuoYi.ArchTests` | W-01/W-07/W-10/W-15/W-16 |
| 契约 | `dotnet test tests/RuoYi.ContractTests` | W-07/W-10/W-15 |
| 模块 | `dotnet test tests/RuoYi.Modules.Workflow.Tests` | 全部（含 W-16 门禁） |
| 单元 | `dotnet test tests/RuoYi.UnitTests` | 全部 |
| 模块样板 | `dotnet test tests/RuoYi.Modules.Demo.Tests` | 全部 |
| 离线集成 | `backend/gate.ps1` 的离线子集（见 `AGENTS.md` 的 `--filter`） | 全部 |
| 前端类型 | `pnpm typecheck`（或 `node node_modules/vue-tsc/bin/vue-tsc.js --noEmit`） | 全部 |
| 前端规范 | `pnpm lint` | 全部 |
| 前端单测 | `pnpm vitest run src/views/workflow src/api/workflow` | S2/S3 |
| 权限对账 | `backend/tools/permission-diff.ps1 -Strict` | 需 Java 源端仓库在本地；**-Strict 只对"Java 有、.NET 缺"报红，本端新增码允许** —— v1.1 §2.4-1 的担忧不成立 |

### 7.2 实测结果（2026-11-20，v3.0 复验重跑）

| 门禁 | 结果 |
|---|---|
| `dotnet build RuoYi.Net.slnx` | **0 error**（1033 条既有 warning，`TreatWarningsAsErrors=false`） |
| `RuoYi.ArchTests` | **38 / 38 ✅** |
| `RuoYi.ContractTests` | **36 / 36 ✅**（基线按 §6.2 六类 diff 人工精确编辑） |
| `RuoYi.UnitTests` | **412 / 412 ✅** |
| `RuoYi.Modules.Demo.Tests` | **22 / 22 ✅** |
| `RuoYi.Modules.Workflow.Tests` | **275 / 275 ✅**（含 W-01/W-05/W-07 六例 + W-16 门禁二例） |
| 离线集成子集（13 个管线类 + DiSmoke） | **131 / 131 ✅** |
| **端到端（SQLite + 本机 Redis）** | **8 / 8 ✅** `WorkflowEndToEndTests`（§7.5）：真实组合根 + TestServer + SQLite 临时库 + `127.0.0.1:6379` 真实会话/防重；v3.0 新增 E2E-08 |
| `vue-tsc --noEmit`（admin） | **0 error** |
| ESLint（`src/views/workflow/**`、`src/api/workflow/**`） | **0 problem** |
| vitest（workflow 范围） | **14 文件 / 89 例 ✅**（v3.0 新增 3 例事件提示文案） |
| `permission-diff.ps1 -Strict` | 未执行（本机无 Java 源端仓库）；新增码均为本端增量，脚本对新增不报红 |

### 7.3 前端交互契约（易错点固化）

- `v-access:code` 是 `mounted` 时 `el.remove()`，只能落在具名元素上，不能落在 `<template>` 根；对 `vxe-grid` 的 `#action` 插槽内元素生效。
- long 主键在 JSON 中是字符串：`currentTaskIds` 前端类型必须是 `string[]`。
- 任务/实例列表共用一个 `TaskInfo` 类型（4 个任务页的既有约定），`currentTaskIds` 标为可选并注明仅 `pageByCurrent` 返回。

### 7.4 端到端验收脚本（人工，需真实库 + 前端联调）

| # | 场景 | 期望 | 状态 |
|---|---|---|---|
| 1 | 空白库装库 → 请假单「提交并起流程」 | 生成 `demo_leave` 实例；经理收到站内信与待办 | 后端链路 **✅ E2E-01**（不含安装向导）；前端渲染待联调 |
| 2 | 经理打开待办 | 显示请假字段；通过/驳回/终止/抄送可用；加签/转办不可见 | 接口 **✅ E2E-01**；前端渲染待联调 |
| 3 | 经理驳回 → 申请人重新提交 → 经理通过 | 实例 `finish`；时间线完整 | 单测覆盖（`Remediation` 驳回链）；端到端待联调 |
| 4 | 经理在「已办」撤回 | 任务回到经理待办，列表自动刷新；下一节点已办理时撤回失败并给后端文案 | 单测覆盖（`WorkflowTaskMaintenance`）；列表刷新已修（§11-D2），端到端待联调 |
| 5 | 申请人在「我发起的」催办 | toast「已通知 N 人」；经理收到站内信 | **✅ E2E-02**（含 `sys_message` 落库断言） |
| 6 | MIMIC 新建流程（不点开属性面板）→ 发布 → 发起 → 审批 | 审批页仍有驳回/终止/抄送（W-01 生效） | **✅ E2E-01**（断言 `buttonList` 四项）+ 单测 |
| 7 | 导入含 `eventType` 的定义 → 设计器打开保存 → 查库 | `flow_node.event_type` 未丢（W-04 生效） | **✅ 前端单测 6 例**（`event-passthrough.test.ts`，无浏览器环境） |
| 8 | 流程管理员打开「事件等待」页 | 统计卡 + 列表正常；DEAD 行可复活；手动触发可补发 | 列表/汇总 **✅ E2E-05**；UI 与复活/补发待联调 |
| 9 | 仅 `workflow:task:list` 角色登录 | 无「全部待办」菜单；直接调接口 403 | **✅ E2E-03**（接口 403）+ 种子门禁 |
| 10 | 仅 `workflow:definition:list` 角色打开流程定义页 | 无任何写操作按钮（不再"点得到但 403"） | 代码级（`hasAccessByCodes`）+ 待联调 |
| 11 | 仅登录（无任何 workflow 角色）POST `/workflow/event/message/{name}` | **403**（W-15 生效） | **✅ E2E-04** |
| 12 | 仅 `workflow:instance:list` 角色调 `getTask`/`currentTaskAllUser`/`getNextNodeList`/`getBackTaskNode` 与 `event/wait/list` | 全部 **403**（v3.0 收紧） | **✅ E2E-08** |
| 13 | 仅 `workflow:task:list`（无 `task:edit`）打开待办详情 | 不显示通过/驳回/终止/撤回/催办/改派（不再"点得到但 403"） | 代码级（`hasAccessByCodes`），待联调 |
| 14 | 经典设计器打开带 `eventType` 的定义 | 节点属性面板出现「本节点已配置事件：…」只读提示，保存后事件不丢 | 代码级（键名对齐 §11-D1）+ 新增 3 例文案单测 + 既有 6 例透传单测，待联调 |
| 15 | 事件等待页出现 `MESSAGE_START` 行 | 可「手动触发」；未选事件类型时也能看到消息类等待行 | 代码级（`canTrigger`/`timerOnly`），待联调 |

### 7.5 端到端验证结论（SQLite 临时库 + 本机 Redis，2026-11-20）

**做法**：`backend/tests/RuoYi.IntegrationTests/WorkflowEndToEndTests.cs` + `WorkflowE2EHostFactory.cs`
启动**真实组合根**（`WebApplicationFactory<Program>`，全量管道：`UseApiCrypto → Xss → 本地化 → Authentication(JwtBearer + Redis 会话) → ClientId → Authorization → CurrentUserScope → RateLimit → RepeatSubmit → OperLog → Controllers`），
数据库用 SQLite 临时文件（`FreeSql:Provider=sqlite` + CodeFirst 一次性建表），缓存用**本机真实 Redis**（`127.0.0.1:6379`，会话/防重/幂等均走 `RedisService`，无替身）。

| 用例 | 验证内容 |
|---|---|
| E2E-01 | 提交请假 → 申请节点办理 → 经理待办 → 任务详情 → 审批通过 → 实例 `finish`；同时断言 **W-05**（`formPath` 回退定义级 `/workflow/leave`）、**W-01**（未配置 ext 时 `buttonList` 含 `back/copy/termination/file`）、**W-07**（`pageByCurrent` 回填 `currentTaskIds`） |
| E2E-02 | 催办 → 返回通知人数 ≥1 → `sys_message.send_user_ids` 落库（`IMessageService` 真实通道） |
| E2E-03 | **W-10**：仅 `workflow:task:list` 调 `pageByAllTaskWait` → `code=403`；个人待办 200；补 `workflow:task:all` 后 200 |
| E2E-04 | **W-15**：无码调 `event/message`、`event/timer/scan` → 403；补码后进入业务校验（601「实例 id 与业务 id 不能同时为空」）/ 200 |
| E2E-05 | **W-09**：`eventWait/list`、`eventWait/summary` 可用；无 `workflow:eventWait:list` → 403 |
| E2E-06 | Redis 会话双重校验：无 token → `code=401`；有 token → 200；`RemoveSessionAsync` 后同一 token 立即 `code=401` |
| E2E-07 | 防重（Redis 固定窗口）：同用户同路径同请求体 5 秒内第二次提交被拒（`不允许重复提交`） |
| E2E-08 | **v3.0**：仅 `workflow:instance:list` 调四个任务元数据读端点与 `event/wait/list` → 全部 403；有 `workflow:task:list` 时进入业务逻辑 |

**结论：本次工作流链路修复的 6 个关键点（W-01/W-05/W-07/W-09/W-10/W-15）在真实 HTTP + SQLite + Redis 环境下全部按预期工作；v3.0 复验新增 E2E-08，锁住任务读端点的权限归属。**

**验证过程中修复的测试基础设施缺陷**：

| 编号 | 缺陷 | 根因 | 修复 |
|---|---|---|---|
| A1 | `DiSmokeTests` 4 例在无库环境恒红（`请配置 masterConnectionString`），与其"不连库冒烟"注释矛盾 | `appsettings.json` 按"首次安装向导写入"策略刻意不预置连接串，而 `AddRuoYiInfrastructure` 解析 `IFreeSql` 必须有连接串 | 冒烟宿主改为指向 **SQLite 临时库** + `AutoSyncStructure=false` + 关闭加密 AOP；用例仍不执行任何 SQL |
| A2 | 新增 E2E 与既有用例**并行**时随机 `no such table: flow_definition` | `EntityMappings.ConfigureEntityMappings` 是**进程级静态快照**（每次 Build 先 `Configured.Clear()` 再重填），多宿主并发构建会互相清空，导致后建宿主读到不完整映射清单 | 新增 `tests/RuoYi.IntegrationTests/xunit.runner.json`（`parallelizeTestCollections=false`）；串行后稳定全绿 |
| A3 | **（v3.0）** 干净机器上 `WorkflowEndToEndTests` 7 例全红：`尚未配置缓存连接（Redis:Configuration）` | `WorkflowE2EHostFactory` 只注入了 `FreeSql:*`，未注入 Redis；v2.0 的"7/7"依赖本机环境变量 `Redis__Configuration` | 工厂显式 `UseSetting("Redis:Configuration", RUOYI_TEST_REDIS ?? "127.0.0.1:6379,password=letmein,defaultDatabase=0")`（与 `TranslationSqliteTests` 同口径）；复跑 8/8 |

**产品侧缺口处置**：

| 编号 | 级别 | 描述 | 处置 |
|---|---|---|---|
| B1 | P3 | 「后端发起」模式 `POST /workflow/leave/submitAndFlowStart` 返回 `TestLeaveVo`（**无 taskId**），前端 `backend` 分支提交后不打开办理弹窗 → 请假单停在申请节点，用户须自行去「我的待办」办理 | **保留现状**：与源端行为一致（演示分支）；如需完善属需求变更（`TestLeaveVo` 增 `TaskId` + OpenAPI 基线重生成） |
| B2 | — | ~~`GET /workflow/event/wait/list` 与 `GET /workflow/eventWait/list` 权限码不一致~~ | **已修（v3.0）**：统一挂 `workflow:eventWait:list`（§11-D6） |
| B3 | — | ~~`getTask`/`currentTaskAllUser`/`getNextNodeList`/`getBackTaskNode` 仅需登录~~ | **已修（v3.0）**：统一补 `workflow:task:list`（§11-D5） |

**本轮 E2E 的覆盖边界（如实声明）**：
1. 会话由 `ITokenService` 直接签发（与登录端点同链路：`CreateAccessTokenAsync` + `SaveSessionAsync`），**未覆盖** `/auth/login` 之前的"用户 → 角色 → 菜单 → `LoginUser.MenuPermission`"装配（属系统模块，由 `PermissionCatalogTests` 契约基线 + `SeedPermissionCoverageTests` 门禁 + 角色管理单测覆盖）。
2. 数据库方言为 SQLite，MySQL 方言 DDL/索引行为未在端到端中验证（由 `ContractTests`/CodeFirst 映射自检 + 生产装库流程覆盖）。
3. Quartz 调度器触发链路未纳入（`event/timer/scan` 端点本身已验证，调度器→scan 的定时投递由 `JobScheduler` 相关测试覆盖）。

---

## 8. 排期、风险与技术债

### 8.1 实际执行（S1~S3 一次完成）

| 批次 | 任务 | 计划人日 | 与实际偏差 |
|---|---|---|---|
| S1 | W-01 / W-02 / W-03 | 2.0 | W-01 多改 MIMIC 面板（+0.2）；W-02 多改后端缺省码；W-03 多补 2 处 `v-access` |
| S2 | W-04 / W-05 / W-06 / W-07 / W-08 | 4.0 | W-04 三层防护收敛到共享纯函数，成本低于预估；W-06 新增 `finish` 面板类型 |
| S2 | W-09 / W-10 / W-11 | 3.2 | W-09 的"可观测补强"原本已实现（-0.2）；W-10 顺带修 `task:list` 归属与菜单 509 |
| S2 评审增补 | W-15 / W-16 / W-17 | —（新增 0.7） | 均属低成本高价值；W-16 门禁即时抓出 W-17 |
| S3 | W-12 / W-13 / W-14 | 1.8 | W-14 抽成共享组件，两套设计器复用 |

### 8.2 风险登记

| 风险 | 影响 | 缓解 |
|---|---|---|
| 默认放开 `termination` | 审批人可自行终止流程 | 审计已覆盖（`[OperLog]`）；如需收紧，从 `DefaultButtonPermissions` 移除单项即可 |
| W-10 收紧后既有用户"全部待办"消失 | 使用习惯断层 | 发布说明 + 角色管理一键授予（§6.3 核对 SQL） |
| 「全关按钮」不可表达（ADR-17） | 极端场景无法关闭全部可选按钮 | 属既定语义：至少保留一项；面板 `Desc` 已说明"未配置时按默认集生效" |
| W-04 兜底按 `nodeCode` 匹配，改编码即"新节点" | 改编码丢事件 | 符合"删旧建新"语义；已写入能力边界面板第 8 条 |
| 契约基线变更误带无关改动 | 掩盖其他模块变更 | §6.2 六类 diff 口径 + 优先手工精确编辑（v3.0 未跑生成器） |
| 权限码新增与 Java 源端不一致 | `permission-diff -Strict` 报红 | 脚本只对"Java 有、.NET 缺"报红；新增码安全 |
| 4 任务页未重构 | W-06/W-07 若按页面各写会重复 | 已统一落 `flow-actions.vue` 分支，页面只传 `type` |
| S4 引入新依赖 | 主题/版本双重风险 | POC 闸门未过不启动（§10.2） |

### 8.3 技术债登记（不做，留痕）

| 项 | 说明 |
|---|---|
| 4 个任务页 ~600 行重复 | 抽 `useTaskListState` 需覆盖 4 页回归，当前无测试护栏 |
| `WarmFlowEngine` 1860 行 God class | remediation §6 已判"与业务迭代解耦"，拆分需先建行为基线 |
| 表单引擎前端未启用 | 由 §10（S4）承接；渲染选型已定，剩余为表单库 CRUD + 自研设计器 + 审批端接入 |
| ~~`DiSmokeTests` 依赖外部 FreeSql 配置~~ | **已修复**（§7.5-A1）：改为注入 SQLite 临时库连接串，离线子集 138/138 |
| ~~IntegrationTests 集合并行导致 FreeSql 静态映射被并发清空~~ | **已修复**（§7.5-A2）：项目级 `xunit.runner.json` 关闭集合并行 |
| 「后端发起」模式不回传 taskId | B1（§7.5），演示分支、与源端一致，待产品确认是否完善 |
| 契约基线 `/mcp` 滞后 | 生成器会持续写入无关 `/mcp` 条目，建议单独提交一次对齐 |
| 事件类节点无可视化编辑 | F-01，待业务确认"定时发起流程"诉求 |
| 「全部待办」无部门级数据范围 | F-02，需 `flow_instance` 增 `CreateDept` 列 + 产品口径 |
| 通知仅站内信 | F-03，平台 P3 邮件/短信通道 |

---

## 9. 后续需求（F 系列，需业务决策后立项）

| 编号 | 需求 | 触发条件 | 预估 |
|---|---|---|---|
| F-01 | 事件类节点可视化编辑（定时启动/消息启动/定时·消息边界/中断语义） | 业务提出"定时自动发起流程"或"外部系统消息触发" | 3-4 人日 |
| F-02 | 「全部待办」部门级数据范围（主管看本部门） | 流程管理员反馈"不应该看全公司" | 2 人日（含 DDL + 读侧口径） |
| F-03 | 邮件/短信通知通道接入 | 平台通知中心能力就绪 | 2 人日（`IMessageService` 分流 + 模板） |
| F-04 | 业务表单注册表治理（字典 `wf_business_form` + 设计器下拉） | 业务表单超过 3 个，手填路径不可维护 | 1.5 人日 |
| F-05 | 真汇聚（并行分支中间节点汇聚） | 业务提出"并行审批后统一会签" | 8 人日 |
| F-06 | 顺签 `@sequence` 实现 | 业务提出"必须按顺序逐个审批" | 5 人日（需独立用例集） |
| F-07 | **在线表单设计模块** | 业务提出"流程要能自带表单，不想每次都开发业务页面" | **11.5 人日，方案见 §10** |

---

## 10. 在线表单设计模块专项方案（S4，未启动）

> 本章为**独立立项**内容，不属于 M5 切流前置。**本轮未执行**：POC 闸门（§10.2）要求"动业务代码前先实测 7 项"，而项目当前无该业务诉求，且新增运行时依赖需改 `pnpm-workspace.yaml` + 联网安装；按方案自身规则不进入 FB-02~FB-08。

### 10.1 事实基线（npm registry 实测 2026-11-20）

| 包 | 版本 | 关键字段实测 | 判定 |
|---|---|---|---|
| `@form-create/antdv-next`（渲染适配层） | 3.3.6 | `peerDependencies` 仅 `vue ^3.5.12`（本仓 vue 3.5.40 ✅）；`antdv-next` 仅在 `devDependencies: ^1.2.0` | ✅ 渲染可用 |
| `@form-create/component-antdv-frame` | 3.3.6 | `dependencies` 仅 `@form-create/utils`；antdv-next 既不在 deps 也不在 peer | ✅ 隐式由宿主提供，不会装两份 |
| `@form-create/designer`（可视化设计器） | 3.6.0 | `dependencies` 含 `element-plus ^2.11.1` 等；unpacked 4.82MB | ❌ 强绑 Element Plus |

**结论**：渲染层可行（JSON rule → antdv-next 组件），设计器层不可行（element-plus 在 `dependencies`，无法用宿主替换）→ **S4 形态 = 渲染复用官方适配包 + 设计器自研**。

**`antdv-next` 谱系**：Ant Design 6.x 设计体系的 Vue 3 重构库（CSS-in-JS + vc-* 无头组件），**不是** `ant-design-vue` 续写版。本仓锁 1.4.6，官方验证 1.2.0 —— **跨两个 minor**，成熟度是本方案最大不确定项，故设 POC 闸门。

### 10.2 决策点：POC 闸门（0.5 人日，不过则整批不做）

在 `frontend/admin/src/views/workflow/form/__poc__/`（临时目录，通过后删除）验证 7 项：

| # | 验证项 | 通过标准 | 失败影响 |
|---|---|---|---|
| 1 | 8 种核心控件渲染（input/textarea/inputNumber/select/radio/checkbox/date/upload） | props 正确传递、无控制台告警 | 直接否决 |
| 2 | `$required` + 自定义校验 | 校验触发、中文文案 | 可降级为"前端自校验" |
| 3 | 暗黑模式 | 控件跟随 | 可接受（补 CSS 覆盖） |
| 4 | 数据往返 | `fapi.formData()` → `execute/handle` → `hisLoad` 回显一致 | 直接否决 |
| 5 | 子表单 `subForm` / 分组 `group` | 渲染与取值正常 | 可降级为不支持 |
| 6 | 体积 | 设计器 chunk gzip ≤ 200KB，不进首屏公共 chunk | 可接受（懒加载已隔离） |
| 7 | 单实例 | `node_modules` 中 `antdv-next` 仅一份，FormCreate 组件继承宿主 `ConfigProvider` 主题 | 直接否决（主题分裂） |

`1/4/7` 任一失败 → 整批不做，转 §10.8 退路。**决策记录**：本轮未执行，§10.9 保持"待测"。

### 10.3 架构设计（沿用 v1.1，未变）

- **全链路**：表单库管理页 → 在线设计器（拖拽/JSON）→ `POST /warm-flow/form-content` 存 rule → 发布 → 流程节点 `formCustom=Y` + `formPath=<表单 id>` → 审批页 `GET /warm-flow/execute/load/{taskId}` → `<FormRender>` → `POST /warm-flow/execute/handle` → 落 `variables.formData` → 已办 `hisLoad` 只读回显。
- **后端缺口**（FB-02 补齐）：`IFlowFormRepository` 只有 `GetAsync/GetPublishedAsync/SaveContentAsync`；`FlowForm` 聚合只有 `SaveContent`；`WarmFlowDesignerQueryHandlers` 的 `FormPathList` 恒空。**`flow_form` 表与 6 个端点已就绪，CRUD 不新增列**。
- **前端落位**：`api/workflow/form/index.ts`、`views/workflow/form/{index,design}.vue`、`form/components/{FieldPalette,DesignCanvas,FieldPropsPanel,RuleJsonEditor}.vue`、`components/form-render.vue`。
- **可复用设施**：`sortablejs`（已在依赖）、`json-editor-vue`（已在用）、`useVbenModal/Drawer`、VxeGrid 列表范式、`v-access:code`、字典语义化键。
- **rule JSON 契约**：`{ version: 1, rule: [...], option: { form: {...}, submitBtn: false, resetBtn: false } }`，后端只存字符串（ADR-15）。
- **双轨并存**（ADR-16）：`formCustom=N` 走业务页面组件 + `completeTask`；`formCustom=Y` 走表单库 + `execute/handle`。**提交路径分流必须单测覆盖**，这是最容易做错的一处。

### 10.4 任务拆分（FB 系列，未启动）

| 编号 | 任务 | 人日 | 依赖 |
|---|---|---|---|
| FB-01 | POC 闸门（§10.2 七项） | 0.5 | — |
| FB-02 | 后端表单库 CRUD（`FlowForm` 领域行为 + 仓储 + 6 端点 + `formPathList` 表单树 + `workflow:form:*` 6 码 + 菜单 514/515） | 1.5 | FB-01 |
| FB-03 | 表单库管理页 + api | 1.5 | FB-02 |
| FB-04 | 在线设计器（10 字段可视化 + JSON 高级模式） | 4.0 | FB-03 |
| FB-05 | 审批端渲染 `form-render.vue` + 提交路径分流 | 2.0 | FB-04 |
| FB-06 | 流程设计器绑定 + `FormCustom` 回退（**回退修复已随 W-05 完成**） | 1.0 | FB-02 |
| FB-07 | 安全白名单（前后端双重校验） | 0.5 | FB-04 |
| FB-08 | 回归与文档 | 0.5 | FB-07 |
| | **合计** | **11.5** | |

### 10.5 安全约束（必须实现，不可延后）

1. **类型白名单**：只允许 `input/textarea/inputNumber/select/radio/checkbox/date/dateRange/upload/switch` 10 种；设计器保存前 + `SaveFormContentCommand` 落库前双重校验。
2. **禁止原样渲染节点**：rule 中出现 `$`/`html`/`raw`/`v-html` 类标识即拒绝，错误文案指明字段位置。
3. **信任边界**：`form_content` 一律按不可信输入处理；渲染只走白名单映射，不执行任何表达式求值。

### 10.6 版本治理

`@form-create/antdv-next` 未把 `antdv-next` 声明为 peer → pnpm 不做版本校验。约定：catalog 固版本、`overrides.antdv-next: 'catalog:'` 保持单实例、升级 antdv-next 主/次版本必须重跑 POC 第 1/4/7 项。

### 10.7 风险与退路

| 风险 | 缓解 / 退路 |
|---|---|
| POC 第 1/4/7 项失败 | 退路 = 纯自研 schema 渲染器（约 8 人日，能力上限较低），或推迟 S4 |
| 自研设计器覆盖不足 | JSON 高级模式兜住；复杂表单仍走 `formCustom=N` 双轨 |
| 表单被误发布/误改 | 已发布表单禁改内容；建议 FB-08 补"表单 id 快照到实例 ext" |
| 提交路径分流做错 | FB-05 必写单测覆盖两条路径；`FormRender` 内部封装提交函数 |

### 10.8 POC 实测记录

| 验证项 | 结果 | 备注 |
|---|---|---|
| 1~7 | **未执行** | 本轮不立项；正式启动时先跑七项并回填本节 |

**结论**：S4 保持"待业务立项 + 待 POC 闸门"。当前系统对 `formCustom=Y` 的处理是**显式禁用 + 明确空态**（W-05/W-12），不存在"看起来能用实际不工作"的幻觉。

---

## 11. v3.0 复验补修记录（13 项）

> **后续变更（2026-11-20）**：经典画布（CLASSICS / LogicFlow）已整体移除，见 `workflow-remove-classic-designer-plan.md`。
> 本节与经典设计器相关的条目（如 D1 的 `classic/property/between.vue`、D3 的 `Popconfirm` 空触发器）仅作当时的修复记录；
> D1 抽出的 `formatNodeEventLabel` 仍被 MIMIC 面板使用，保留有效。

复验方式：按 §4/§5 的「落地实现」逐条读代码核对 → 全门禁重跑 → 逐项修复 → 再跑门禁。
下表证据均取自修复前代码；所有修复已在本次改动内完成，无遗留 TODO。

| # | 级别 | 缺陷（证据） | 修复 |
|---|---|---|---|
| D1 | **高（功能失效）** | 经典设计器「本节点已配置事件」提示条**永不显示**：`classic/property/between.vue` 按 `event.type/name/attachedTo` 读取，而 `classic/core/tool.ts` 写入的是 `eventType/eventName/attachedToNodeCode`，`if (!event?.type) return ''` 恒真 | 文案抽到 `property-format.ts` 的 `formatNodeEventLabel`，两套设计器共用；新增 3 例用例（含"短键名不产生文案"防回归） |
| D2 | **高（功能失效）** | 「我的已办」撤回成功后列表不刷新：`taskFinish.vue` 的 `<ApprovalPanel type="finish">` 未绑 `@reload`，`flow-actions` 的 `emit('reload')` 断链 | 补 `@reload="reload()"` |
| D3 | **高（功能失效）** | `v-access` 落在 `Popconfirm` 子元素上：无权限时 trigger 被 `el.remove()`，留下空 Popconfirm（`spel/index.vue`、`category/index.vue`、`leave/index.vue`）；且请假页「撤销」用的码是 `workflow:leave:edit`，实际调用 `cancelProcessApply`（`workflow:instance:cancel`） | 三处改为 `Popconfirm` 整体 `v-if="hasAccessByCodes([...])"`；请假撤销改用 `workflow:instance:cancel` |
| D4 | **中（体验缺陷）** | 审批/撤回/催办/改派/流程干预/撤销/删除按钮无权限门禁：无 `workflow:task:edit` 的角色仍看到按钮，点击才 403；`approve`/`finish` 还会留下空白操作栏 | `flow-actions.vue` 增加 `canEditTask`/`canCancelInstance`/`canRemoveInstance`；`approval-panel.vue` 的 `showFooter` 对 `approve`/`finish` 无 `task:edit` 时直接不渲染 |
| D5 | **高（安全）** | `getTask`/`currentTaskAllUser`/`getNextNodeList`/`getBackTaskNode` 仅 `[Authorize]`，任意登录用户可读任意任务的节点与办理人元数据 | 四个端点统一补 `[RequirePermission("workflow:task:list")]`；基线手工改 4 条 |
| D6 | **中（权限错位）** | `GET /workflow/event/wait/list` 挂 `workflow:instance:list`，与 `GET /workflow/eventWait/list`（`workflow:eventWait:list`）同源数据不同权限 | 统一为 `workflow:eventWait:list`；基线手工改 1 条 |
| D7 | **中（读模型不一致）** | `FormPath` 回退用 `??`，注释却写 `COALESCE(NULLIF(TRIM(...),''))`，空串不回退；已办列表与抄送列表投影完全没做定义级回退 | 两处改 `string.IsNullOrEmpty(t.FormPath) ? d.FormPath : t.FormPath`；已办（`FlowHisTaskVo`）与抄送投影同步补齐 |
| D8 | **高（测试基础设施）** | `WorkflowE2EHostFactory` 未注入 `Redis:Configuration`：干净机器上 7 例全红（`尚未配置缓存连接`），v2.0 的"7/7"实际依赖本机环境变量 | 工厂显式注入（`RUOYI_TEST_REDIS` 可覆盖，默认 `127.0.0.1:6379,password=letmein,defaultDatabase=0`）；新增 E2E-08 锁权限归属 |
| D9 | **中（误配）** | `processInstance/index.vue` 的 `VxeGrid` id 与 `processDefinition/index.vue` 同为 `workflow-definition-index`，两页共用列宽/排序/分页缓存 | 改为 `workflow-instance-index` |
| D10 | **低（未生效逻辑）** | 事件等待页「手动触发」只对 `TIMER_START` 开放，而后端 `TryStartFromWaitAsync` 明确支持 `TIMER_START`/`MESSAGE_START` | `canTrigger` 放开到两种启动事件 |
| D11 | **低（可见性）** | 运维页未传 `timerOnly`，后端默认 `true` 只返回定时类：消息类等待行（含 DEAD）默认看不到、统计卡也不含；另有空 `gridEvents` 占位 | `buildQuery` 显式 `timerOnly: false`；删除空 `gridEvents`（含 `v-on` 与类型导入） |
| D12 | **低（种子层级）** | `workflow:event:message`/`workflow:event:scan` 两个按钮挂在**一级目录** `WorkflowDirId` 下，order 1/2 与同级菜单冲突 | 挂到「事件等待」菜单（`…11661`）下，order 3/4 |
| D13 | **低（文档漂移）** | 文档引用已删除的 `db/seeds/workflow_demo_leave_mysql.sql`、未落地的 `ActionName`、把 `Workflow.Tests` 的 `DiSmokeTests` 说成 SQLite 化；前端两处注释仍指向该 SQL | 本版一并更正（§0/§6/§7/附录 A/C） |

**修复后的门禁**（`backend/` 下执行；前端在 `frontend/admin/`）：

| 门禁 | 结果 |
|---|---|
| `dotnet build RuoYi.Net.slnx` | 0 error |
| `dotnet test tests/RuoYi.ArchTests` | 38 ✅ |
| `dotnet test tests/RuoYi.ContractTests` | 36 ✅（六类 diff 人工核对） |
| `dotnet test tests/RuoYi.Modules.Workflow.Tests` | 275 ✅ |
| `dotnet test tests/RuoYi.UnitTests` | 412 ✅ |
| `dotnet test tests/RuoYi.Modules.Demo.Tests` | 22 ✅ |
| 离线集成子集 | 131 ✅ |
| `WorkflowEndToEndTests`（本机 Redis） | **8 ✅**（新增 E2E-08） |
| `pnpm run typecheck` | 0 error |
| `pnpm exec eslint src/views/workflow src/api/workflow` | 0 problem |
| `pnpm exec vitest run --dom src/views/workflow src/api/workflow` | 14 文件 / 89 例 ✅ |

**复验未改动、仅确认的项**（避免误改）：

- `DefaultButtonPermissions` 为 `static readonly` 且 `ButtonList` 类型为 `IReadOnlyList<string>`，接口只读可满足"默认集单一来源"，不做防御性拷贝。
- `WorkflowStatus.Running` 含 `draft`，草稿实例也会走 `FillCurrentTaskIdsAsync`，但草稿没有 `BETWEEN + PENDING` 任务行，结果为空，无副作用。
- 三处 `messageTypeOptions` 仍是三份单元素数组（D2 的既定取舍：5 行代码，抽象成本高于收益）。
- `classic/property/base-info.vue` 的 `formCustom === 'Y'` 分支保留：已存在的 `Y` 定义（历史导入）仍需显示 `formKey`，不是死代码。

## 附录 A：任务 → 文件 → 验收 索引

| 任务 | 主要改动文件 | 验收载体 |
|---|---|---|
| W-01 | `Domain/WorkflowConstants.cs`、`ReadModels/FlowTaskQueryHandlers.cs`、`ReadModels/WarmFlowDesignerQueryHandlers.cs`、`designer/mimic/panels/ApprovalNodePanel.vue` | 后端 4 例 |
| W-02 | `leave/data.tsx`、`leave/leave-drawer.vue`、`Application/TestLeaveCommands.cs` | 人工 §7.4-1 |
| W-03 | `processDefinition/index.vue`、`processInstance/index.vue`、`spel/index.vue` | 人工 §7.4-10 |
| W-04 | `designer/property/property-format.ts`、`designer/mimic/model/{types,parse,serialize}.ts`、`designer/classic/core/tool.ts`、`MimicDesigner.vue`、`classic/flow-designer.vue`、`classic/property/between.vue`、`mimic/panels/ApprovalNodePanel.vue` | 前端 6 例 |
| W-05 | `register.ts`、`components/approval-details.vue`、`WorkflowInstallSeedContributor.cs`（演示定义 `form_path`）、`ReadModels/FlowTaskQueryHandlers.cs` | 后端 1 例 + 人工 §7.4-2 |
| W-06 | `api/workflow/task/index.ts`、`components/type.d.ts`、`components/approval-panel.vue`、`components/actions/flow-actions.vue`、`task/taskFinish.vue` | 人工 §7.4-4 |
| W-07 | `Dtos/FlowInstanceDtos.cs`、`ReadModels/FlowInstanceQueryHandlers.cs`、`api/workflow/task/{index.ts,model.d.ts}`、`components/actions/flow-actions.vue`、`components/helper.tsx` | 后端 2 例 + 人工 §7.4-5 |
| W-08 | `processDefinition/index.vue`、`processInstance/index.vue`、`api/workflow/definition/index.ts` | 人工 §7.4-8 |
| W-09 | `WorkflowInstallSeedContributor.cs`、`api/workflow/eventWait/index.ts`、`views/workflow/eventWait/index.vue` | 人工 §7.4-8 |
| W-10 | `Controllers/FlowTaskController.cs`、`WorkflowInstallSeedContributor.cs`、`permissions.baseline.json` | 人工 §7.4-9 |
| W-11 | `components/{apply-modal,approval-modal,approval-rejection-modal}.vue` | 人工 |
| W-12 | `api/workflow/designer/index.ts`、`designer/classic/property/{between,base-info}.vue`、`processDefinition/design.vue` | 代码审查 + 全仓 grep |
| W-13 | `leave/{leave-form,leaveEdit}.vue`（删除）、5 处 console、`processDefinition/index.vue`、`category-tree.vue`、`approval-card.vue`、`apply-modal.vue` | `pnpm lint` + 代码审查 |
| W-14 | `designer/designer-capability-dialog.vue`（新增）、`classic/designer-header.vue`、`MimicDesigner.vue` | 人工（10 条边界可见） |
| W-15 | `Controllers/FlowEventController.cs`、`WorkflowInstallSeedContributor.cs`、`permissions.baseline.json` | **E2E-04** |
| W-16 | `tests/.../SeedPermissionCoverageTests.cs`（新增）、`RuoYi.Infrastructure.csproj` | 后端 2 例 |
| W-17 | `WorkflowInstallSeedContributor.cs` | 后端 2 例（W-16 门禁覆盖） |
| **E2E** | `tests/RuoYi.IntegrationTests/{WorkflowEndToEndTests.cs,WorkflowE2EHostFactory.cs,xunit.runner.json}`（新增）、`DiSmokeTests.cs`（SQLite 化） | **8 例全绿**（§7.5） |
| **§11 复验补修** | `flow-actions.vue`、`approval-panel.vue`、`taskFinish.vue`、`spel/index.vue`、`category/index.vue`、`leave/index.vue`、`eventWait/index.vue`、`processInstance/index.vue`、`classic/property/between.vue`、`FlowTaskController.cs`、`FlowEventController.cs`、`FlowTaskQueryHandlers.cs`、`WorkflowInstallSeedContributor.cs`、`WorkflowE2EHostFactory.cs` | E2E-08 + 全门禁重跑 |
| FB-01~08 | 见 §10.4（未启动） | — |

## 附录 B：本方案对既有文档的修订（已执行）

| 文档 | 修订点 | 状态 |
|---|---|---|
| `workflow-frontend-migration-plan.md` | §3.7 结论改写：由"form-create 与 antdv-next 冲突、本期不接"改为"渲染适配包 `@form-create/antdv-next@3.3.6` 已可用，冲突的只是官方设计器（强绑 element-plus）故需自研；本期禁用理由改为'在线表单模块未立项'；6 个 api 封装保留，无调用点属预期" | ✅ |
| `ga-blockers-remediation-plan.md` | §"不做项"表 `formCustom=Y` 行：改为"渲染已可支持 antdv-next，仅设计器需自研，见本方案 §10（POC 闸门未过不启动）" | ✅ |
| `permission-matrix.md` | 新增 §5「增量记录」：2 个新码（`workflow:event:message`/`workflow:event:scan`）、`workflow:task:all`、3 处归属迁移、eventWait 三码缺种子补齐、3 处双后缀修正；并注明 §1 的总数需重跑脚本刷新 | ✅ |
| `workflow-remediation-plan.md` | §8 能力边界已由 W-14 在设计器内明示 | ✅（代码侧） |

## 附录 C：实施执行清单（DoD，已全部勾选）

### C.1 S1 止血

**W-01**
- [x] `Domain/WorkflowConstants.cs` 新增 `DefaultButtonPermissions` 与 `EXT_BUTTON_PERMISSION`
- [x] `FlowTaskQueryHandlers` 改为"键缺失或值为空 → 默认集"
- [x] `WarmFlowDesignerQueryHandlers` 改为引用同一常量
- [x] MIMIC `ApprovalNodePanel` 补 `initExtDefaults`
- [x] 4 条用例 + `dotnet test tests/RuoYi.Modules.Workflow.Tests` 全绿

**W-03**
- [x] 13 行修正表逐行改（权限码 + `v-access`）
- [x] `vue-tsc` + ESLint 通过

**W-02**
- [x] `leave/data.tsx` 删除 `leaveFlowOptions`，导出 `LEAVE_FLOW_CODE`
- [x] `leave-drawer.vue` 移除流程下拉与 `userList`/`businessTitle` 硬编码
- [x] 后端 `SubmitTestLeaveCommandHandler` 缺省码改 `demo_leave`

### C.2 S2 能力补齐

**W-04**
- [x] MIMIC：types 加透传槽 → parse 读取 → serialize 写回
- [x] CLASSIC：tool.ts 双向 `properties.event`
- [x] 两个 Designer 的 save 入口按 nodeCode 合并兜底
- [x] 两个属性面板只读事件提示条
- [x] 前端 6 例 + 既有全绿

**W-05**
- [x] `register.ts` 键改 `/workflow/leave`
- [x] seed `form_path` 改同值
- [x] 删除 `leave-form.vue` / `leaveEdit.vue`
- [x] `approval-details.vue` 加未注册空态 + `formCustom=Y` 分流
- [x] `FlowTaskVo.FormCustom`/`FormPath` 回退（两处投影）+ 1 条用例

**W-06 / W-07**
- [x] `api/workflow/task/index.ts` 加 `takeBack`、`urgeTask`
- [x] `Dtos/FlowInstanceDtos.cs` 加 `CurrentTaskIds`；`FlowInstanceQueryHandlers` 一次 `IN` 批量填充
- [x] 前端类型补 `currentTaskIds?: string[]`
- [x] 按钮统一落在 `flow-actions.vue`（新增 `finish` 分支；`myself`/`admin` 加催办）
- [x] 后端 2 例 + 基线重生成

**W-08 / W-09 / W-10 / W-11 / W-15 / W-16 / W-17**
- [x] W-08：定义页「取消发布」、实例页「挂起/恢复」，均带 `v-access`
- [x] W-09：种子菜单 `…11661`（事件等待）+ 4 个按钮（查询/手动触发/消息投递/定时扫描）；`api/workflow/eventWait/index.ts` + `views/workflow/eventWait/index.vue`
- [x] W-10：菜单 `…11631`（全部待办）/`…11629`（我发起的）perms；`FlowTaskController` 6 处权限码
- [x] W-11：三处 `messageTypeOptions` 收敛为站内信
- [x] W-15：`workflow:event:message|scan` 两码 + 种子
- [x] W-16：`SeedPermissionCoverageTests` 双向门禁 + `InternalsVisibleTo`
- [x] W-17：三处双后缀修正
- [x] **一次性重生成基线**（§6.2）+ 按 diff 口径审查 + 剔除既有 `/mcp` 漂移（v3.0 的 6 类 diff 改为手工精确编辑，见 §11）

### C.3 S3 收尾

- [x] W-12：6 个 api 封装加"在线表单专用"注释；两处 Tooltip 修正；`formPathList` 空态文案
- [x] W-12：代码中「form-create 与 antdv-next 栈冲突」零命中（仅本方案文档作为历史记录引用）
- [x] W-13：5 处 `console` 清理、死代码删除、`handleExportXml` → `handleExportJson`、导出改 `post`、TODO 注释清理、`activeStatus` 注释
- [x] W-14：设计器「能力边界」面板（10 条）+ 两套设计器接入
- [x] §7.4 后端可自动化部分：E2E-01~E2E-08（SQLite + 本机 Redis，8/8 全绿，见 §7.5）
- [ ] §7.4 前端渲染/交互部分（浏览器环境联调，交联调阶段）

### C.4 v3.0 复验补修

- [x] D1 经典设计器事件提示条改长键名（`eventType/eventName/attachedToNodeCode`）
- [x] D2 `taskFinish.vue` 补 `@reload`
- [x] D3 `spel`/`category`/`leave` 的 `Popconfirm` 整体按权限码显隐；请假撤销改 `workflow:instance:cancel`
- [x] D4 `flow-actions.vue` 四个分支按 `task:edit`/`instance:cancel`/`instance:remove` 显隐；`approval-panel` 空页脚收口
- [x] D5 四个任务元数据读端点补 `workflow:task:list`
- [x] D6 `GET /workflow/event/wait/list` 改挂 `workflow:eventWait:list`
- [x] D7 `FormPath` 回退改 `IsNullOrEmpty`；已办/抄送投影补齐定义级回退
- [x] D8 E2E 宿主注入 `Redis:Configuration`（`RUOYI_TEST_REDIS` 可覆盖）+ 新增 E2E-08
- [x] D9 实例页 `VxeGrid` id 改为 `workflow-instance-index`
- [x] D10 `MESSAGE_START` 可手动触发
- [x] D11 运维页 `timerOnly=false`；删除空 `gridEvents`
- [x] D12 `event:message`/`event:scan` 按钮移到「事件等待」菜单下
- [x] D13 文档与注释去除 `db/seeds/*.sql`、`ActionName` 等漂移描述
- [x] 全门禁重跑（§11 末表）

### C.5 S4 在线表单（未启动）

- [ ] FB-01 ~ FB-08：**本轮不执行**（无业务诉求，POC 闸门未跑）

## 附录 D：代码审查要点（提测前自查/互查）

**后端**
1. **分层**：Application 层不得出现 `IFreeSql`/`ISelect`；查询实现必须在 `ReadModels`。W-07 的填充只写在 `FlowInstanceQueryHandlers`。
2. **事务**：新增写命令必须标 `ITransactionalCommand`；仓储不得注入 `IUnitOfWork`。
3. **权限**：新增端点必须有 `[RequirePermission]`，且权限码同步进 `InstallSeedData`（否则 `PermissionCatalogTests` 与新增的 `SeedPermissionCoverageTests` 双红）。**同源数据的不同入口必须用同一权限码**（v3.0-D6）。
4. **种子**：`BuildButtons()` 的新增调用**只能追加在末尾**（插入中间会让既有库 ID 整体漂移）；按钮的 `parentId` 必须是可授权的 `C` 菜单而不是一级 `M` 目录，同级 `order` 不得与菜单冲突（v3.0-D12）。
5. **时间**：禁止 `DateTime.Now`，用 `TimeProvider`（ArchTests 门禁）。
6. **DTO**：long 主键在 JSON 中是字符串，前端类型必须写 `string`（W-07 `currentTaskIds` 为范例）。
7. **契约基线**：任何 DTO/权限码变更后必须走 §6.2；diff 只允许既定六类，且优先手工精确编辑，避免生成器带入无关漂移。
8. **空值语义**：`ParseExt`/两套设计器序列化都会丢弃 ext 空值 —— 设计"空值是否有意义"时必须先确认它能落库（ADR-17 教训）。
9. **回退表达式**：字符串回退统一用 `string.IsNullOrEmpty`，不要用 `??`（空串不回退），且同一 VO 在各投影里口径必须一致（v3.0-D7）。
10. **测试宿主**：`WebApplicationFactory` 型测试必须自带数据库与 Redis 连接串（`RUOYI_TEST_REDIS` 可覆盖），不得依赖本机环境变量（v3.0-D8 教训）。

**前端**
1. **UI 栈**：只用 `antdv-next`；禁止引入 element-plus（S4 的官方设计器包不得出现）。
2. **请求**：只用 `src/utils/http` 的封装，不另起 axios 实例；导出类接口用 `post` 而非 `postWithMsg`（避免已由页面提示时再弹一次）。
3. **权限**：按钮级 `v-access:code` 必须与后端 `[RequirePermission]` 一一对应（W-03 教训）；`flow-actions.vue` 里的动作同样要按 `task:edit`/`instance:cancel`/`instance:remove` 显隐（v3.0-D4）。
4. **指令落点**：`v-access` 只能落在具名元素上，不能落在 `<template>` 根，**也不能落在 `Popconfirm`/`Dropdown` 的子元素上**（`el.remove()` 会留下空触发器）—— 这类容器整体用 `v-if="hasAccessByCodes([...])"`（v3.0-D3）。
5. **设计器契约红线**：`coordinate` 格式 `"x,y|..."`、`ext` 为 `[{code,value}]` JSON 字符串、办理人 `@@` 分隔，均不可改；事件四字段必须用 DefJson 原字段名（`eventType/eventName/attachedToNodeCode/interrupting`），面板读取与 `tool.ts` 写入必须同名（v3.0-D1）。
6. **字典**：状态渲染走 `wf_business_status`/`wf_task_status` 语义化字符串键，禁止数字键。
7. **死代码**：删除文件后全仓 grep 确认无引用（本轮 `leave-form.vue` 实测 0 引用、`leaveEdit.vue` 仅字符串引用）。
8. **重复实现**：两套设计器必须共用 `property-format.ts` 的纯函数，不得各自实现事件透传/默认值（D4/D5 教训）。
9. **S4 专项（将来）**：rule 的 `type` 必须过白名单；`option.submitBtn/resetBtn` 恒 `false`；提交路径必须按 `formCustom` 分流。
