# 197 权限点静态比对记录（M2 WP2.5）

> **修订（2026-11-23）**：基础设施拆分已落地，文中"RuoYi.Infrastructure/xxx、类型位于 Infrastructure 目录"等路径为拆分前快照；现行程序集边界与类型归属以 [infrastructure-decomposition-plan.md](./infrastructure-decomposition-plan.md) 为准（Persistence.FreeSql / Caching.Redis / Documents / Identity / Ai / Platform / Infrastructure.Abstractions / 组合根）。

- 日期：2026-11-20（2026-11-22 全量重跑：.NET 侧 239 个受保护动作 / 142 个权限码，Java-only 为 0）
- 源端：`RuoYi-Vue-Plus`（本地 `D:\Repos\RuoYi\RuoYi-Vue-Plus`，6.1.0 分支）
- 目标端基线：`backend/tests/RuoYi.ContractTests/Baselines/permissions.baseline.json`（`PermissionCatalogTests` 自动生成）
- 比对脚本：`backend/tools/permission-diff.ps1`（`-Strict` 用于 CI；脚本为 UTF-8 无 BOM，需用 PowerShell 7 或 `pwsh` 执行）
- 口径：源端仅统计 `src/main` 下 `@SaCheckPermission` 注解；`ruoyi-demo` 模块按 M4 WP4.6 验收样本裁剪剔除，单独对账

## 1. 汇总

| 项 | 数量 |
|---|---|
| Java 主源码注解 | **197** 处 |
| Java 唯一权限码 | 142 个 |
| 剔除 `ruoyi-demo`（裁剪） | 22 处 / 25 个码 |
| **参与比对（Java）** | **175 处 / 120 个码** |
| .NET 受保护动作（基线条目） | 239 个（另有 17 个 `<anonymous>` 动作） |
| .NET 唯一权限码 | 142 个 |
| **参与比对模块覆盖率** | **120/120（100%）** |
| Java 有、.NET 缺（未豁免） | **0** |
| .NET 有、Java 无（新增） | 22（见 §3） |

`-Strict` 结果：退出码 0（Java-only 为 0，`monitor:snailjob:list`/`monitor:snailai:list` 等仅存在于源端菜单种子的权限码不在 `@SaCheckPermission` 注解内，删除不影响本门禁）。

## 2. Java-only（22 个，全部随 demo 模块裁剪）

`ruoyi-demo` 模块：

- `demo:demo:add/edit/export/import/list/query/remove`（7）
- `demo:tree:add/edit/export/list/query/remove`（6）

`SaTokenTestController`（同为 demo 模块的注解示例，非业务端点）：

- `admin`、`operator`、`system:manage`、`system:temp:test`、`system:log:view`、
  `system:user:*`、`system:user:all`、`system:user:delete`、`system:user:view`（9）

结论：**生产模块（system/monitor/workflow/gen/ai/resource）无权限点漏迁**。

## 3. .NET-only（22 个，新增端点带来的新增权限点）

| 权限码 | 来源 | 处置 |
|---|---|---|
| `monitor:job:list/trigger/pause/resume` | Quartz 管理 API（源端无原生 job 页面，方案 §5.7 明示为新增；v2.0 起并入「调度中心」单页四 Tab） | 核心安装种子 `InstallSeedData`（类实例） |
| `monitor:jobLog:list/remove` | 调度执行历史（源端由 SnailJob Server 承担） | 核心安装种子 `InstallSeedData`（类实例） |
| `ai:chat:use` | AI 助手对话端点（源端 `SnailAiController` 仅登录校验；v2.0 §D4 收紧为独立权限码） | 核心安装种子 `InstallSeedData`（一级菜单 + 页面权限） |
| `system:notice:export` | 公告导出为 .NET 新增端点（源 `SysNoticeController` 无导出） | 核心安装种子 `InstallSeedData`（类实例） |
| `monitor:cache:remove` | 缓存清理为 .NET 新增端点（源 `CacheController` 仅 `GET /monitor/cache`） | 核心安装种子 `InstallSeedData`（类实例） |
| `monitor:admin:list` | 原生服务监控页 `GET /monitor/server/info`（替代 Java 侧车 iframe；源端仅有 `monitor:snailjob:list`/`monitor:snailai:list`，.NET 收敛为单一监控码） | 核心安装种子 `InstallSeedData`（类实例） |
| `system:moduleSeed:list/sync` | 模块种子对账页（.NET 新增能力） | 核心安装种子 `InstallSeedData`（类实例） |
| `workflow:event:message/scan`、`workflow:task:all` | 工作流定时事件与全量任务（.NET 新增后端能力） | 模块种子 `WorkflowModuleSeedContributor` / 核心种子 |
| `workflow:form:list/query/add/edit/copy/remove/publish` | 在线表单流程管理（源端无对应端点） | 模块种子 `WorkflowModuleSeedContributor` |

切流前置：由安装向导写入上述类实例种子，并按角色分配新按钮权限；超管直通无需分配。

## 4. 复现

```powershell
cd backend
./tools/permission-diff.ps1                 # 报告模式
./tools/permission-diff.ps1 -Strict         # CI 模式：存在未豁免的 Java-only 权限码即失败
# 源端路径不同：
./tools/permission-diff.ps1 -JavaRoot D:\path\to\RuoYi-Vue-Plus -Strict
# 更新 .NET 基线（新增/改名权限码后，审查 diff 再提交）：
$env:RUOYI_CONTRACT_UPDATE=1; dotnet test tests/RuoYi.ContractTests
```

> 说明：本比对是**静态集合级**（权限码维度）。逐端点（HTTP 方法+路径 → 权限码）的机器化比对需要源端 OpenAPI 导出，
> 当前由契约测试的端点存在性用例 + 本表覆盖；如需全自动，可在 Java 端导出 springdoc JSON 后扩展到本脚本。

## 5. 增量记录：工作流链路修复（`workflow-bugfix-and-enhancement-plan.md` W-10/W-15）

> §1~§4 已于 2026-11-22 用 `permission-diff.ps1 -Strict` 全量重跑（Java 源端 `D:\Repos\RuoYi\RuoYi-Vue-Plus`，6.1.0）：Java 197 处 / 142 码，剔除 demo 后 175 处 / 120 码；.NET 239 个受保护动作 / 142 码；Java-only 0，覆盖率 120/120；.NET-only 22 个，已在 §3 补全。此后工作流链路修复如再改动权限码，需重复本步骤刷新。

**新增 .NET-only 权限码（2 个）**

| 权限码 | 来源 | 处置 |
|---|---|---|
| `workflow:event:message` | 事件投递端点原本**无权限码**（任何登录用户可投递事件启动/推进流程），W-15 收紧 | `WorkflowInstallSeedContributor` 已补按钮行（挂在「事件等待」菜单下） |
| `workflow:event:scan` | 定时扫描原借用 `workflow:instance:list`，W-15 改为专属码 | 同上 |

**权限码归属迁移（3 处，不新增码）**

| 端点 | 原权限码 | 现权限码 | 原因 |
|---|---|---|---|
| `FlowTaskController.PageByAllTaskWait` / `PageByAllTaskFinish` | `workflow:task:list` | `workflow:task:all`（**新增码**） | 与个人待办隔离，避免普通员工翻看全公司审批（W-10） |
| `FlowTaskController.PageByTaskWait` / `PageByTaskFinish` / `PageByTaskCopy` | `<authenticated>`（无码） | `workflow:task:list` | 与菜单 `perms` 对齐（菜单可见 ⇒ 接口可调用），并避免该码从基线消失（ADR-18） |

**已存在的码但此前缺种子（本轮补齐，非新增）**：`workflow:eventWait:list/query/trigger` —— 控制器与基线早已声明，但种子无按钮行，导致普通角色无法被授予（端点永远 403）。现已补菜单 `…11661`（事件等待）+ 4 个按钮（查询/手动触发/消息投递/定时扫描），并新增 `SeedPermissionCoverageTests` 双向门禁防复发。

**v3.0 复验的权限归属收紧（5 处，不新增码）**

| 端点 | 原权限码 | 现权限码 | 原因 |
|---|---|---|---|
| `FlowTaskController.GetTask` | `<authenticated>` | `workflow:task:list` | 任务详情含节点/表单/办理人元数据，读任务必须有任务读权限（handler 内仍有归属校验） |
| `FlowTaskController.CurrentTaskAllUser` | `<authenticated>` | `workflow:task:list` | 办理人 id/昵称属任务数据 |
| `FlowTaskController.GetNextNodeList` | `<authenticated>` | `workflow:task:list` | 按 taskId 推导后续节点 |
| `FlowTaskController.GetBackTaskNode` | `<authenticated>` | `workflow:task:list` | 按 taskId 推导可退回节点 |
| `FlowEventController.List`（`GET /workflow/event/wait/list`） | `workflow:instance:list` | `workflow:eventWait:list` | 与 `GET /workflow/eventWait/list` 同源数据，统一权限码 |

> 「仅本人」演示角色的自助范围新增 `workflow:instance:cancel`（申请人撤销自己的申请）；引擎 `CancelAsync` 已校验 `CreateBy` 归属，授权不放宽数据范围。

**基线 diff 审查口径**：见方案 §6.2（v3.0 起为六类）。

**已修正的种子缺陷（W-17）**：`workflow:definition:active:active`、`workflow:instance:currentList:currentList`、`monitor:cache:remove:remove` 三处双后缀（旧种子辅助方法按 `"{module}:{action}"` 拼接，调用处把动作也写进了 module），等价于这三个权限码从未被真正种下；现分别修正为 `workflow:definition:active`、`workflow:instance:currentList`、`monitor:cache:remove`。当前种子改为 `MenuSeed.Perms` 显式写全串，结构上不再可能产生双后缀。

## 6. 数据权限写命令核对（BF-14 附录，2026-11-22）

口径：只有实体映射带数据权限列、且源端注解 `@DataPermission` 生效的聚合才需要“写前可见性校验”；全局管理资源按权限码控制，不存在部门维度的 IDOR 语义。

| 聚合 | 数据权限列 | 写命令覆盖 | 例外（有意放行） |
|---|---|---|---|
| 用户 | `dept_id` + `create_by` | `Update` / `Delete` / `ResetPwd` / `ChangeStatus` / `InsertAuth` / `Unlock` 均先 `EnsureDataScopeAsync`；新增时校验目标部门 | `UpdateProfile`、`ChangePwd` 只操作当前登录用户，无越权面 |
| 角色 | `create_dept` + `create_by` | `Update` / `UpdatePermission` / `ChangeStatus` / `SelectAllAuth` / `CancelAuth` / `CancelAllAuth` / `Delete` 均校验角色与目标用户可见性 | 无 |
| 部门 | `dept_id` | `Add` 校验父部门；`Update` 校验本部门与新父部门，级联启用跳过不可见祖先；`Delete` 先校验可见性再判占用 | 无 |
| 岗位 | `dept_id` + `create_by` | `Add` 校验所属部门；`Update` 经 `GetAsync`/`UpdateAsync` 仓储内可见性过滤；`Delete` 用 `GetByIdsAsync` 可见数量一致才继续 | 无 |
| 公告/配置/字典/菜单/OSS/客户端/生成器/日志/在线会话/AI 会话 | 无部门列 | 由对应权限码控制；删除批量操作只按主键执行 | 源端同样无 `@DataPermission`，不属于越权缺陷 |

复跑扫描：

```bash
rg -n "UpdateAsync\(|DeleteAsync\(" backend/src/RuoYi.Application -g "*Commands.cs"
rg -n "ApplyDataPermission|IsVisibleAsync|CountVisibleAsync" backend/src/RuoYi.Infrastructure/Persistence/Repositories
```

结论：数据权限写侧已闭合，无需在仓储层给所有 `Update/Delete` 统一追加 `WHERE dept_id`（用户仓储的权限用户列是 `CreateBy`，且自助资料/改密走独立路径，统一 WHERE 会误伤）。
