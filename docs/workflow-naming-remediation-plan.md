# 工作流模块命名整改方案（去上游借名）

## 1. 背景与目标

`MudAdmin.Modules.Workflow` 以 [warm-flow](https://gitee.com/dromara/warm-flow) 的 12 表模型与办理语义为移植基准（见 `THIRD-PARTY-NOTICES`）。移植时把上游项目名直接借用为本仓的类型名、文件名与路由前缀，留下三处具体问题：

1. `WarmFlowConfigVo.Framework` 默认 `"SPRING_BOOT"`：把一个"表达式方言选择"伪装成"运行时框架名"。该字段既不描述本项目技术栈，又与 .NET 无关，读代码者容易误以为模块依赖 Spring Boot。
2. `WarmFlowEngine` 等 6 个文件是仓内唯一还带上游名的自有实现，与同目录 14 个 `Flow*Controller`、10 个 `Workflow*` 服务、`IFlowEngineRepository`／`FlowEngineCommands.cs`／`FlowEngineSqliteTests` 等既有命名分叉。
3. `/warm-flow/**`、`/warm-flow-ui/**` 是 14 个控制器路由中唯一的非 `workflow/*` 前缀（其余 12 个全部为 `workflow/definition`、`workflow/task` 之类）。

本方案处理范围：**本仓自有标识**去上游借名。**上游署名文本（Apache-2.0 归属）按 `docs/rename-to-mudadmin-plan.md:14` 的既有政策保留，不参与批量替换。**

## 2. 决策记录

### 2.1 已确认决策

| # | 决策 | 结论 |
| --- | --- | --- |
| D1 | `Framework` 字段 | 采用方案 B：改名 `ExpressionDialect`，值 `"spel"`，**不改**为 `"DOTNET"`（`.NET` 是运行时平台，不是表达式方言） |
| D2 | 配置键 | `WarmFlow:TokenName` → `Workflow:Designer:TokenName` |
| D3 | 引擎主类 | `WarmFlowEngine` → `WorkflowEngine` |

> D3 说明：选词为 `Workflow`，大小写按仓内既有规范写作小写 `f`（命名空间 `MudAdmin.Modules.Workflow`，同类有 `WorkflowModule`、`WorkflowTimerStartService`、`WorkflowAutomationExecutor`、`WorkflowTriggerDispatcher` 等 10 余处）。写成 `WorkFlowEngine` 会让 IDE 补全与 grep 分成 `Workflow*` / `WorkFlow*` 两族，改动面完全相同但不产生额外收益；若确需 `WorkFlowEngine`，替换 `WorkflowEngine` 即可，本方案其余步骤不受影响。

### 2.2 产品经理补充决策

| # | 议题 | 决策与理由 |
| --- | --- | --- |
| D4 | 设计器类型组 | 改：`WarmFlowDesignerController` → `FlowDesignerController`，`WarmFlowUiConfigController` → `FlowDesignerUiConfigController`（并拆成独立文件，当前一个文件两个控制器违反目录惯例），`WarmFlowConfigVo` → `DesignerConfigVo`，查询/命令去 `WarmFlow` 前缀。理由：设计器是本仓自研实现，与同目录 14 个 `Flow*Controller` 对齐后，"借名"问题彻底消除 |
| D5 | HTTP 路由 | 改：`/warm-flow` → `/workflow/designer`，`/warm-flow-ui` → `/workflow/designer-ui`。理由：项目未上线、无外部集成方；前端调用集中在 1 个 api 模块（14 处）、断言集中在 1 个测试文件（7 处）；改后 `OpenApiGroupExtensions` 的 `/warm-flow`、`/warm-flow-ui` 前缀可删除，等 `/workflow` 前缀自然覆盖 |
| D6 | 配置键落地形态 | 显式化：把 `Workflow:Designer:TokenName` 写进 `appsettings.json` 并登记 `config.manifest.json`。理由：隐式兜底值运维不可见、不可改；显式配置后换网关（需要 `X-Token` 之类头名）不必改代码 |
| D7 | `"spel"` 字面量 | 收敛为常量 `DesignerContractDefaults.ExpressionDialect`（定义在 `Dtos/DesignerDtos.cs` 内），DTO 默认值与 Handler 赋值都引用它。理由：当前 `"SPRING_BOOT"` 在 `Dtos/WarmFlowDesignerDtos.cs:7` 与 `ReadModels/WarmFlowDesignerQueryHandlers.cs:80` 各写一遍，改一次容易漏一处，这正是本次整改的成因。常量刻意不放 `ReadModels/DesignerQueryHandlers.cs` 的 `DesignerDefaults`——那会让 DTO 反向引用读模型，依赖方向倒置 |
| D8 | 悬空 `<see cref>` | 清理 5 处指向已删除类型 `WarmFlowEntity` 的 cref（`Domain/FlowDefinition.cs:7`、`FlowNode.cs:7`、`FlowTask.cs:5`、`FlowHisTask.cs:5`、`Persistence/FlowDefinitionRepository.cs:93`）。理由：失效引用会让文档生成与 IDE 提示长期报错 |
| D9 | 注释层"源 warm-flow XXX" | **不批量替换**（约 45 处，保留与上游行为的溯源价值）；仅在本次改动实际触及的行顺手中性化为"源端"表述。理由：`rename-to-mudadmin-plan.md:134` 已确立"注释中性化、署名保留"的先例，但批量改写会显著扩大 diff 且丢失对照信息 |
| D10 | 放弃上游 iframe 互认 | `ExpressionDialect = "spel"` 意味着 `GET /workflow/designer-ui/config` 不再向上游 iframe 设计器输出它能识别的 `SPRING_BOOT`。接受该取舍：前端设计器已原生化（`frontend/admin/src/api/workflow/designer/index.ts` 的 14 个方法中无 `config` 调用），该端点当前**无消费者**。若将来重新接回 iframe，需在适配层做 `spel → SPRING_BOOT` 映射（见 §8） |

### 2.3 明确不做

- `THIRD-PARTY-NOTICES:41-46`、根 `README.md:24/262/266-268`、`backend/README.md:242-243/250-258 左列/335`、`frontend/admin/README.md:20`：上游署名，保留。
- `docs/` 下历史方案（`dotnet10-migration-plan.md` 等）：按既有约定冻结不改。
- `db/`：目录内只有 Quartz 脚本，工作流表全部为 `flow_*` 前缀，**零命中，无数据迁移**。
- 数据库表名/列名：不改（`flow_definition`、`flow_task` 等均由 `WorkflowEntityMappings` CodeFirst 同步，与本次无关）。
- 45 处"源 warm-flow XXX"注释：不批量替换（D9）。

## 3. 命名映射

### 3.1 契约字段（D1、D7）

`backend/modules/MudAdmin.Modules.Workflow/Dtos/WarmFlowDesignerDtos.cs`

```csharp
// 改前
public string? Framework { get; set; } = "SPRING_BOOT";

// 改后（常量与 DTO 同文件，避免 Dtos → ReadModels 反向依赖）
public static class DesignerContractDefaults
{
    /// <summary>表达式方言（spel；设计器据此启用 SpEL 选项，与运行时框架无关）</summary>
    public const string ExpressionDialect = "spel";
}

public string? ExpressionDialect { get; set; } = DesignerContractDefaults.ExpressionDialect;
```

| 项 | 旧 | 新 |
| --- | --- | --- |
| 属性名 | `Framework` | `ExpressionDialect` |
| 值 | `"SPRING_BOOT"` | `"spel"` |
| 字面量位置 | 两处各写一遍（DTO :7、Handler :80） | `DesignerContractDefaults.ExpressionDialect` 常量单点 |

`TokenNameList` 字段语义正确，保持不变。

### 3.2 类型与文件（D3、D4）

| 旧 | 新 |
| --- | --- |
| `Application/WarmFlowEngine.cs` | `Application/WorkflowEngine.cs` |
| `class WarmFlowEngine` | `class WorkflowEngine` |
| `Application/WarmFlowDesignerCommands.cs` | `Application/DesignerCommands.cs` |
| `SaveWarmFlowDefinitionCommand` / `…CommandHandler` | `SaveDesignerDefinitionCommand` / `SaveDesignerDefinitionCommandHandler` |
| `Application/WarmFlowDesignerQueries.cs` | `Application/DesignerQueries.cs` |
| `GetWarmFlowConfigQuery` | `GetDesignerConfigQuery` |
| `GetWarmFlowDesignQuery` | `GetDesignerDefinitionQuery` |
| `GetWarmFlowChartQuery` | `GetFlowChartQuery` |
| `Dtos/WarmFlowDesignerDtos.cs` | `Dtos/DesignerDtos.cs` |
| `WarmFlowConfigVo` | `DesignerConfigVo` |
| `ReadModels/WarmFlowDesignerQueryHandlers.cs` | `ReadModels/DesignerQueryHandlers.cs` |
| `GetWarmFlowConfigQueryHandler` | `GetDesignerConfigQueryHandler` |
| `GetWarmFlowDesignQueryHandler` | `GetDesignerDefinitionQueryHandler` |
| `GetWarmFlowChartQueryHandler` | `GetFlowChartQueryHandler` |
| `Controllers/WarmFlowDesignerController.cs`（含 2 个类） | `Controllers/FlowDesignerController.cs` + `Controllers/FlowDesignerUiConfigController.cs` |
| `WarmFlowDesignerController` | `FlowDesignerController` |
| `WarmFlowUiConfigController` | `FlowDesignerUiConfigController` |

其余 DTO（`HandlerQueryBo`、`HandlerAuthVo`、`NodeExtVo`、`ListenerVo`、`FlowExecuteVo` 等）语义正确，不动。

### 3.3 路由（D5）

| 旧 | 新 | 子路径 |
| --- | --- | --- |
| `[Route("warm-flow")]` | `[Route("workflow/designer")]` | `save-json`、`query-def`、`query-def/{id}`、`query-flow-chart/{id}`、`handler-type`、`handler-result`、`handler-feedback`、`handler-dict`、`node-ext`、`listener-list`、`execute/load/{taskId}`、`execute/hisLoad/{hisTaskId}`、`execute/instance/{instanceId}`、`execute/handle` |
| `[Route("warm-flow-ui")]` | `[Route("workflow/designer-ui")]` | `config` |

### 3.4 配置键（D2、D6）

| 旧 | 新 |
| --- | --- |
| 代码 `configuration.GetSection("WarmFlow:TokenName")` | `configuration.GetSection("Workflow:Designer:TokenName")` |
| 无配置文件定义（走 `DesignerDefaults.TokenNames` 兜底） | `appsettings.json` 显式声明 + `config.manifest.json` 登记 |

## 4. 工作分解

按 W1→W5 顺序提交，每阶段独立可编译、可回滚。

### W1 契约字段（2 文件 + 1 基线）

1. `Dtos/WarmFlowDesignerDtos.cs`：新增 `DesignerContractDefaults.ExpressionDialect = "spel"` 常量；`Framework` → `ExpressionDialect`，默认值引用该常量，注释改为"表达式方言（取值 spel；设计器据此启用 SpEL 选项，与运行时框架无关）"。
2. `ReadModels/WarmFlowDesignerQueryHandlers.cs:80`：`Framework = "SPRING_BOOT"` → `ExpressionDialect = DesignerContractDefaults.ExpressionDialect`（引用 DTO 侧常量，不引入新字面量）。
3. 重生成 `openapi.baseline.json`（`MUDADMIN_CONTRACT_UPDATE=1`），人工审查 diff 只含 `framework`→`expressionDialect`。

验证：`dotnet build` + `dotnet test tests/MudAdmin.ContractTests`。

### W2 配置键（2 文件 + 1 基线无关）

1. `ReadModels/WarmFlowDesignerQueryHandlers.cs:77`：键改 `Workflow:Designer:TokenName`。
2. `hosts/MudAdmin.Api/appsettings.json` 的 `Workflow` 节（:86-90）新增：
   ```jsonc
   "Designer": {
     "TokenName": ["Authorization", "clientid"]
   }
   ```
3. `config.manifest.json` 的 `Workflow` 条目（:185-191）追加 `Designer:TokenName`，`consumer` 补一句"设计器请求需透传的 token 头名"。

验证：`dotnet test tests/MudAdmin.ArchTests`（`ConfigManifestArchitectureTests` G-1/G-2 双向校验、`ConfigConsumptionArchitectureTests` 裸读门禁）。

### W3 引擎主类改名（模块 7 文件 + 测试 16 文件）

1. `git mv Application/WarmFlowEngine.cs Application/WorkflowEngine.cs`，类名与 `ILogger<WarmFlowEngine>`（:40）同改。
2. `WorkflowModule.cs:63` 的 `AddScoped<WarmFlowEngine>()`。
3. 构造函数注入点（编译器驱动）：`Application/FlowEngineCommands.cs`（19 处）、`FlowEventCommands.cs`（4）、`FlowFormCommands.cs`（3）、`TestLeaveCommands.cs`（2）、`Integration/WorkflowTriggerDispatcher.cs`（1）、`Listeners/MudAdminGlobalListener.cs`（1 处注释）。
4. 测试引用共 93 处：`FlowEngineSqliteTests.cs`(28)、`.Remediation.cs`(21)、`.Intervention.cs`(11)、`.Delegation.cs`(7)、`.LinkRepair.cs`(6)、`.Join.cs`(5)、`.SubProcess.cs`(3)、`.Migrate.cs`(3)、`.Fallback.cs`(3)、`.BatchApprove.cs`(2)、`.Decision.cs`(2)、`.Consolidation.cs`(1)、`WorkflowListenerTests.cs`(5)、`DiSmokeTests.cs`(1，另 :117)。

验证：`dotnet build` + `dotnet test tests/MudAdmin.Modules.Workflow.Tests`。

### W4 设计器类型与路由（模块 5 文件 + 宿主 1 + 前端 4 + 2 基线）

后端：

1. `git mv Dtos/WarmFlowDesignerDtos.cs Dtos/DesignerDtos.cs`（`WarmFlowConfigVo` → `DesignerConfigVo`）。
2. `git mv Application/WarmFlowDesignerQueries.cs Application/DesignerQueries.cs`（3 个 Query 改名 + 注释中的 `/warm-flow/*` 路径同步）。
3. `git mv Application/WarmFlowDesignerCommands.cs Application/DesignerCommands.cs`（`SaveDesignerDefinitionCommand`）。
4. `git mv ReadModels/WarmFlowDesignerQueryHandlers.cs ReadModels/DesignerQueryHandlers.cs`（3 个 Handler 改名 + `:17` 注释）。
5. `git mv Controllers/WarmFlowDesignerController.cs Controllers/FlowDesignerController.cs`；把 `FlowDesignerUiConfigController` 拆到 `Controllers/FlowDesignerUiConfigController.cs`；两处 `[Route]` 按 §3.3 改。
6. `hosts/MudAdmin.Api/OpenApi/OpenApiGroupExtensions.cs:25-26`：描述去掉"源 /warm-flow*"，前缀数组删掉 `/warm-flow`、`/warm-flow-ui`（`/workflow` 已覆盖）。

前端：

7. `src/api/workflow/designer/index.ts`：14 处 `/warm-flow/...` → `/workflow/designer/...`。
8. `src/api/workflow/designer/__tests__/index.test.ts`：7 处断言同步。
9. `src/api/workflow/designer/model.d.ts:2`：注释里的 `WarmFlowDesignerDtos` → `DesignerDtos`。
10. `src/views/workflow/components/form-controls/handler-select.vue:2-3`：注释里的 URL 同步。

基线：重生成 `openapi.baseline.json`（15 处 `/warm-flow*` 路径引用 + `ROfDesignerConfigVo`）、`permissions.baseline.json`（16 条 `FlowDesignerController.*` + 1 条 `FlowDesignerUiConfigController.Config`）。

验证：`dotnet test tests/MudAdmin.ContractTests`、`MudAdmin.Modules.Workflow.Tests`；前端 `pnpm typecheck` + `pnpm test:unit`。

### W5 悬空引用与文档（6 文件）

1. 删除 5 处 `<see cref="WarmFlowEntity"/>`（`Domain/FlowDefinition.cs:7`、`Domain/FlowNode.cs:7`、`Domain/FlowTask.cs:5`、`Domain/FlowHisTask.cs:5`、`Persistence/FlowDefinitionRepository.cs:93`），改为纯文本描述或删除该行注释。
2. `backend/README.md:254` 右列 `WarmFlowEngine` → `WorkflowEngine`；`:259` 改为 `/workflow/designer/**` + `FlowDesignerController` + `/workflow/designer-ui/config`（**左列"warm-flow 上游"署名保留**）。
3. `backend/AGENTS.md:40` 的"warm-flow 移植"属署名，保留。
4. `frontend/admin/README.md:25-26`：署名句（"由 warm-flow 的 … 迁移而来"）保留；同段的路由描述若含 `/warm-flow/**` 则改。

验证：全仓 `grep -ri "warmflow\|warm-flow"` 人工过一遍，剩余命中只允许出现在 §2.3 白名单与本方案文档。

## 5. 门禁与验收

后端（`backend/` 下）：

```powershell
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests
dotnet test tests/MudAdmin.ContractTests
dotnet test tests/MudAdmin.Modules.Workflow.Tests
dotnet test tests/MudAdmin.UnitTests
dotnet test tests/MudAdmin.Modules.Demo.Tests
# 离线集成测试（见根 AGENTS.md 的 --filter 列表）
```

基线更新（W1、W4 各一次，**必须人工审查 diff 后提交**）：

```powershell
$env:MUDADMIN_CONTRACT_UPDATE=1
dotnet test tests/MudAdmin.ContractTests
Remove-Item Env:MUDADMIN_CONTRACT_UPDATE
dotnet test tests/MudAdmin.ContractTests   # 不带环境变量复跑，确认门禁转绿
```

前端（`frontend/admin/` 下）：

```powershell
pnpm typecheck
pnpm test:unit
pnpm lint
```

验收判据：

1. `grep -rn "SPRING_BOOT"` 全仓 0 命中。
2. `grep -rn "warm-flow" backend/modules backend/hosts backend/tests frontend/admin/src` 无 `/warm-flow` 路径与 `WarmFlow` 标识符命中；仅允许 D9 保留的"源 warm-flow XXX"溯源注释（逐条确认是注释形式）。
3. `grep -rn "WarmFlow" backend frontend` 仅剩 `THIRD-PARTY-NOTICES`、`README` 署名列、`docs/` 冻结文档与该文档本身。
4. 两组契约基线 diff 只含本方案列出的键，无无关漂移。

## 6. 风险与回滚

| 风险 | 缓解 |
| --- | --- |
| 路由改名破坏前端调用 | 调用点集中在 `api/workflow/designer/index.ts`（14 处）与同目录测试（7 处），其余仅 3 处注释；验收用 grep 兜底 |
| 契约基线"仅允许新增、禁止变更"，重生成会掩盖真实回退 | UpdateMode 直接重写基线；因此**必须人工 review diff**，逐条确认只有预期键变化，再提交 |
| 配置键改名后旧键静默失效 | 项目未上线，不留兼容读取；代码与 `appsettings.json` 同阶段提交，`ConfigManifestArchitectureTests` G-2 会拦住"登记了但不存在" |
| 改名漏点（如 `DiSmokeTests` 的设计器类型断言） | 类名/文件改名由编译器兜底；契约测试兜住路由与 DTO；W5 用全仓 grep 收口 |
| 误删上游署名（政策红线） | `BrandNamingArchitectureTests` 只守 `RuoYi`，不覆盖 `warm`，需人工把关；§2.3 白名单作为 review 清单 |

回滚：W1–W5 各自独立提交，单阶段回滚用 `git revert`；无数据库变更，无数据迁移。

## 7. 执行顺序建议

W1 → W2 → W3 → W4 → W5。W1/W2 互不依赖可并行；W4 依赖 W1（`DesignerConfigVo` 字段名先定）；W3 与 W4 无交集可并行提交，但建议先 W3（纯机械替换，风险最低，先建立信心）。

## 8. 遗留事项（Phase 2，不在本次范围）

1. **`GET /workflow/designer-ui/config` 端点处置**：前端零消费者，其存在理由（iframe 引导）已消失。建议下一轮评估直接删除该端点与 `DesignerConfigVo`，届时 D1 的改名也自然作废。
2. **iframe 回接适配层**：若未来需重新嵌入上游 `warm-flow-vue-designer`，在适配层把 `ExpressionDialect = "spel"` 映射为上游认识的 `SPRING_BOOT`，不要反向污染领域模型。
3. **注释溯源集中化**：45 处"源 warm-flow XXX"可在后续统一改为"源端 XXX"，一次性完成，不夹带在本次 diff 中。
