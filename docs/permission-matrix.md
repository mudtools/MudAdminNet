# 197 权限点静态比对记录（M2 WP2.5）

- 日期：2026-11-20
- 源端：`RuoYi-Vue-Plus`（本地 `D:\Repos\RuoYi\RuoYi-Vue-Plus`，6.1.0 分支）
- 目标端基线：`backend/tests/RuoYi.ContractTests/Baselines/permissions.baseline.json`（`PermissionCatalogTests` 自动生成）
- 比对脚本：`backend/tools/permission-diff.ps1`（`-Strict` 用于 CI）
- 口径：源端仅统计 `src/main` 下 `@SaCheckPermission` 注解；`ruoyi-demo` 模块按 M4 WP4.6 验收样本裁剪剔除，单独对账

## 1. 汇总

| 项 | 数量 |
|---|---|
| Java 主源码注解 | **197** 处 |
| Java 唯一权限码 | 142 个 |
| 剔除 `ruoyi-demo`（裁剪） | 22 处 / 25 个码 |
| **参与比对（Java）** | **175 处 / 120 个码** |
| .NET 受保护动作（基线条目） | 196 个 |
| .NET 唯一权限码 | 126 个 |
| **参与比对模块覆盖率** | **120/120（100%）** |
| Java 有、.NET 缺（未豁免） | **0** |
| .NET 有、Java 无（新增） | 6（见 §3） |

`-Strict` 结果：退出码 0。

## 2. Java-only（22 个，全部随 demo 模块裁剪）

`ruoyi-demo` 模块：

- `demo:demo:add/edit/export/import/list/query/remove`（7）
- `demo:tree:add/edit/export/list/query/remove`（6）

`SaTokenTestController`（同为 demo 模块的注解示例，非业务端点）：

- `admin`、`operator`、`system:manage`、`system:temp:test`、`system:log:view`、
  `system:user:*`、`system:user:all`、`system:user:delete`、`system:user:view`（9）

结论：**生产模块（system/monitor/workflow/gen/ai/resource）无权限点漏迁**。

## 3. .NET-only（6 个，新增端点带来的新增权限点）

| 权限码 | 来源 | 处置 |
|---|---|---|
| `monitor:job:list/trigger/pause/resume` | Quartz 管理 API（源端无原生 job 页面，方案 §5.7 明示为新增） | 种子 `db/seeds/menu_job.sql` 已提供 |
| `system:notice:export` | 公告导出为 .NET 新增端点（源 `SysNoticeController` 无导出） | 种子 `db/seeds/menu_permission_extras_mysql.sql` |
| `monitor:cache:remove` | 缓存清理为 .NET 新增端点（源 `CacheController` 仅 `GET /monitor/cache`） | 种子 `db/seeds/menu_permission_extras_mysql.sql` |

切流前置：执行上述两个种子，并按角色分配新按钮权限；超管直通无需分配。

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
