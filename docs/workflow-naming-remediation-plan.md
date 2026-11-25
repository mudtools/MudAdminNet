# 工作流模块命名整改方案（最终态）

## 1. 目标与边界

`MudAdmin.Modules.Workflow` 以 [warm-flow](https://gitee.com/dromara/warm-flow) 的流程模型与办理语义为移植基准，但仓内自有类型、文件和 HTTP 路由不再借用上游项目名。项目未发布，本次直接完成破坏性改名，不保留旧类型别名、旧路由、旧配置键或兼容读取。

整改覆盖四类真实问题：

1. `WarmFlowEngine` 与 `WarmFlowDesigner*` 等自有标识和同目录 `Flow*Controller`、`Workflow*` 服务命名不一致。
2. `/warm-flow/**`、`/warm-flow-ui/**` 与其余 `/workflow/**` 接口分叉，增加前端、OpenAPI 分组和运维定位成本。
3. iframe 配置端点把运行时框架名 `SPRING_BOOT` 当作表达式方言返回，且其整条调用链在原生前端中没有消费者。
4. 仍有效的流程图配置散落在读模型中直接读取 `IConfiguration`，既遗漏于原整改清单，也不符合模块 Options 绑定规范。

硬约束：

- 上游署名与 Apache-2.0 归属保留，包括根 `THIRD-PARTY-NOTICES` 和各 README 的致谢/移植说明。
- 数据库表名、列名、实体映射与运行数据不变，不引入迁移。
- `docs/` 下其他历史方案冻结，只修改本文。
- 引擎只做标识符改名，不改变流转、并发、事务、监听器或办理语义。
- 现有权限码与权限分配不变；设计器 `SaveJson` 当前仅要求登录是独立安全问题，不在本轮借改名收紧。
- 不提交、不推送。

## 2. 最终命名与配置

### 2.1 类型与文件

| 当前 | 最终 |
| --- | --- |
| `Application/WarmFlowEngine.cs` / `WarmFlowEngine` | `Application/WorkflowEngine.cs` / `WorkflowEngine` |
| `Application/WarmFlowDesignerCommands.cs` | `Application/DesignerCommands.cs` |
| `SaveWarmFlowDefinitionCommand` / `SaveWarmFlowDefinitionCommandHandler` | `SaveDesignerDefinitionCommand` / `SaveDesignerDefinitionCommandHandler` |
| `Application/WarmFlowDesignerQueries.cs` | `Application/DesignerQueries.cs` |
| `GetWarmFlowDesignQuery` | `GetDesignerDefinitionQuery` |
| `GetWarmFlowChartQuery` | `GetFlowChartQuery` |
| `Dtos/WarmFlowDesignerDtos.cs` | `Dtos/DesignerDtos.cs` |
| `ReadModels/WarmFlowDesignerQueryHandlers.cs` | `ReadModels/DesignerQueryHandlers.cs` |
| `GetWarmFlowDesignQueryHandler` | `GetDesignerDefinitionQueryHandler` |
| `GetWarmFlowChartQueryHandler` | `GetFlowChartQueryHandler` |
| `Controllers/WarmFlowDesignerController.cs` | `Controllers/FlowDesignerController.cs` |
| `WarmFlowDesignerController` | `FlowDesignerController` |

其余设计器 DTO、查询和 Handler 均有真实调用，保留。

### 2.2 HTTP 路由

设计器统一使用 `[Route("workflow/designer")]`，保留以下 14 个子路径：

- 定义：`save-json`、`query-def`、`query-def/{id}`、`query-flow-chart/{id}`。
- 办理人：`handler-type`、`handler-result`、`handler-feedback`、`handler-dict`。
- 节点：`node-ext`、`listener-list`。
- 运行期：`execute/load/{taskId}`、`execute/hisLoad/{hisTaskId}`、`execute/instance/{instanceId}`、`execute/handle`。

删除无消费者的 `GET /warm-flow-ui/config` 整条垂直切片：

- `WarmFlowUiConfigController`。
- `GetWarmFlowConfigQuery` 与 `GetWarmFlowConfigQueryHandler`。
- `WarmFlowConfigVo`，包括 `Framework` 与 `TokenNameList`。
- `DesignerDefaults.TokenNames`。
- `WarmFlow:TokenName` 配置能力。

因此不新增 `ExpressionDialect` 字段、`DesignerContractDefaults`、`Workflow:Designer:TokenName` 或 `/workflow/designer-ui/**` 路由。

### 2.3 有效配置

仍有效的流程图配置迁移到模块私有 Options：

- 配置节：`Workflow:Designer`。
- `ChartStatusColor`：默认 `WorkflowChartStatus.Colors`，保持已办理/待办理/未办理顺序。
- `TopTextShow`：默认 `true`。
- Options：`WorkflowDesignerOptions`，由 `AddMudAdminWorkflowModule(IConfiguration)` 绑定，Handler 注入 `IOptions<WorkflowDesignerOptions>`。
- `appsettings.json` 显式声明默认值，`config.manifest.json` 登记两个叶键及消费者。

删除 `DesignerDefaults.ChartStatusColor`，默认颜色只保留 `WorkflowChartStatus.Colors` 一个来源。

## 3. 实施阶段

### W1：引擎改名

1. 重命名引擎文件和类，同步 `ILogger<WorkflowEngine>`。
2. 更新模块 DI 注册、所有应用注入点与测试引用。
3. 同步触及的 XML 注释和说明文本，不改引擎方法体业务逻辑。

验证：后端构建与工作流测试。

### W2：设计器契约与配置原子整改

1. 删除 iframe 配置 Controller、Query/Handler、DTO 与 token 默认值。
2. 完成设计器文件、Query/Command/Handler、控制器和 14 条路由改名。
3. 新增 `WorkflowDesignerOptions`；模块装配接收 `IConfiguration` 并绑定，Api、JobWorker 和自包含测试同步传参。
4. 流程图 Handler 改用 `IOptions<WorkflowDesignerOptions>`，删除重复默认颜色。
5. 更新 `appsettings.json`、`config.manifest.json`。
6. OpenAPI `workflow` 分组仅保留 `/workflow` 前缀，描述删除旧路由。
7. 为设计器保存和办理两个写动作补齐动作级 `[OperLog]`，显式声明 `BusinessType` 与中文 `Action`；权限不变。
8. 前端 14 个 API 地址统一替换，更新相关注释。
9. 更新 DI、SQLite 流程图、OpenAPI 端点、权限目录和前端 API 测试。
10. 所有生产代码改完后，只重建一次契约基线并审查。

验证：ContractTests、ArchTests、Modules.Workflow.Tests，以及前端 typecheck/unit。

### W3：悬空引用、文档与防回退门禁

1. 删除 5 处引用已不存在 `WarmFlowEntity` 的错误说明；实际审计列以显式实体映射为准，不虚构替代基类。
2. 更新 `FlowFormController`、`FlowDefinitionDtos.cs`、`FlowFormCommands.cs`、`MudAdminGlobalListener` 和前端 `apply-modal.vue` 中的类型/路由引用。
3. 更新后端/前端 README 对自有实现的路由与类型描述，保留上游署名。
4. 新增工作流命名门禁：生产代码和前端源码不得出现 `WarmFlow*` 自有标识、`/warm-flow*` 路由或 `WarmFlow:` 配置键；允许溯源注释中的小写上游专名，契约测试中的旧路由负向断言除外。
5. 全仓核对剩余命中，历史方案与上游署名保持冻结。

验证：完整后端与前端门禁。

## 4. 测试与契约验收

| 层次 | 验收内容 |
| --- | --- |
| 编译/DI | `WorkflowEngine`、`SaveDesignerDefinitionCommand`、`GetDesignerDefinitionQuery`、`GetFlowChartQuery` 及处理器可解析；Api/JobWorker/测试组合根同步新签名 |
| 配置 | 缺省颜色与 `TopTextShow=true`；自定义颜色和 `TopTextShow=false` 正确绑定；空颜色数组回退单一默认来源 |
| 路由 | 14 个新 method/path 全部存在于 OpenAPI；旧路由和已删除 config 端点不存在，并归入 `workflow` 分组 |
| 行为 | SQLite 主链路继续验证发起、条件、并行、会签、汇合；流程图默认颜色与节点状态断言保留 |
| 日志 | 设计器 12 个 GET 保持动作级声明；两个写动作补齐 `BusinessType` 与 `Action` |
| 前端 | 14 个请求函数均有 URL 与参数断言，覆盖保存、定义、图表、办理人、节点、监听器和运行期加载/办理 |
| 命名 | 新增门禁及其命中/豁免样本自证，防止旧标识、路由和配置键回流 |

契约基线更新规则：

1. 先证明旧基线全绿。
2. 生产代码全部改完后设置 `MUDADMIN_CONTRACT_UPDATE=1`，只运行一次 ContractTests。
3. 审查 `openapi.baseline.json`：只允许 14 条路由改名、config 端点删除、`WarmFlowConfigVo`/`ROfWarmFlowConfigVo` 删除，不得出现其他漂移。
4. 审查 `permissions.baseline.json`：只允许 14 个 `WarmFlowDesignerController.*` 键改为 `FlowDesignerController.*`，删除 1 个 `WarmFlowUiConfigController.Config`；权限值不变。
5. `golden-payloads.json` 必须逐字节无变化。
6. 清除更新环境变量后复跑 ContractTests，确认以旧规则校验通过。

## 5. 最终门禁

后端在 `backend/` 下执行：

```powershell
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests
dotnet test tests/MudAdmin.ContractTests
dotnet test tests/MudAdmin.UnitTests
dotnet test tests/MudAdmin.Modules.Demo.Tests
dotnet test tests/MudAdmin.Modules.Workflow.Tests
dotnet test tests/MudAdmin.IntegrationTests --filter "FullyQualifiedName~ApiCryptoMiddlewareTests|FullyQualifiedName~DiSmokeTests|FullyQualifiedName~TranslationWalkerTests|FullyQualifiedName~JsonPipelineTests|FullyQualifiedName~PermissionFilterTests|FullyQualifiedName~PushSseTests|FullyQualifiedName~SseClientLifecycleTests|FullyQualifiedName~SseSessionConcurrencyTests|FullyQualifiedName~AuthenticationExtensionsTests|FullyQualifiedName~CurrentUserScopeMiddlewareTests|FullyQualifiedName~SensitivePipelineTests|FullyQualifiedName~RepeatSubmitMiddlewareTests|FullyQualifiedName~DateTimePipelineTests|FullyQualifiedName~OperLogMiddlewareTests|FullyQualifiedName~WebPipelineTests|FullyQualifiedName~ForwardedHeadersTests|FullyQualifiedName~ClientIdCheckMiddlewareTests"
```

前端在 `frontend/admin/` 下执行：

```powershell
pnpm typecheck
pnpm test:unit
pnpm lint
```

最终验收：

- 自有标识、路由和配置键完成改名，无兼容层。
- iframe 配置链零残留且无 OpenAPI/权限基线残留。
- 上游署名、数据库结构和历史方案未被误改。
- 三份基线 diff 与本节白名单一致。
- 所有门禁针对最终文件字节运行；门禁期间不再编辑文件。
