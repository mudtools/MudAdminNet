# 模块化架构重构实施方案（模块程序集 + 契约归位）

> 约束：**项目未发布，不兼容老数据、不保留过渡方案、不做命名空间别名/旧引用垫片**，全部改动一次到位。  
> 本文与 `layering-refactor-plan.md`（方案 B 读写侧）、`ddd-refactor-plan.md`（领域约定）冲突时，以本文为准；  
> 完成后须回写两份旧文档的修订记录与 `backend/AGENTS.md`。
> 
> **修订（2026-11-23）**：§2.2「模块允许引用 Infrastructure」已废止，改由 `infrastructure-decomposition-plan.md`  
> 定义模块可引用面（1 个抽象程序集 `RuoYi.Infrastructure.Abstractions` + 白名单门禁）。本文其余模块范式（纵向切片、注册贡献点、门禁）继续有效；  
> 两者冲突时，程序集边界以 `infrastructure-decomposition-plan.md` 为准。
>
> **执行状态（2026-11-23 评审）**：本方案 S1–S7 已落地并由现有门禁守护；S8 文档回写随基础设施拆分一并收口。
> 模块已切换为仅引用 `RuoYi.Infrastructure.Abstractions`（`infrastructure-decomposition-plan.md` S4 已完成，
> `InfrastructureBoundaryTests.模块只能引用批准的程序集` 强制白名单）；本文 §2.2/§5 的引用面即当前生效状态。

## 1\. 验收目标（Definition of Done）

1. **演示代码零混入**：Demo 全部代码（实体/用例/适配器/控制器/Job）收敛到唯一模块程序集 `RuoYi.Modules.Demo`；
   核心六程序集（SharedKernel/Contracts/Domain/Application/Infrastructure/Api）中不存在任何 Demo/TestDemo 类型。
2. **裁剪演练通过**：删除宿主对 Demo 模块的 1 个 ProjectReference + 1 行装配调用后，
   解决方案编译通过、门禁全绿、`/demo/*` 与 `/testDemo/*` 返回 404、`/system/*` 等标准端点行为不变。
3. **扩展模块范式成立**：新增业务模块（项目管理/费控）= 新建 1 个模块程序集 + 宿主接线（引用 + 清单 + 装配行），
   不触碰核心程序集任何文件；代码生成器产物直接落在该范式上。
4. **契约归位**：跨层端口全部位于 Contracts；各适配器只保留实现内部接缝
   （`IDataEncryptService`/`IDataEncryptRouter`/`ILoginUserBuilder`）；领域原语位于 SharedKernel。
5. **门禁全绿且覆盖新边界**：`dotnet test tests/RuoYi.ArchTests` 通过，并新增模块边界门禁（§7）。
6. 前端零改动：所有路由、请求/响应契约保持不变；数据库 Schema 不变（含 demo 表）。

## 2\. 目标架构

### 2.1 程序集清单

| 程序集 | 位置 | 职责 | 变化 |
| --- | --- | --- | --- |
| RuoYi.SharedKernel | src/ | 领域原语 + 元数据 + 横切工具 + 纯标记特性 | 接收 Domain/Common 全部原语与 `[OperLog]`/`[RepeatSubmit]`/`[RequirePermission]`/`[RequireRole]` 标记；新增 Mediator.Abstractions（纯抽象包）；**零 [ASP.NET](http://ASP.NET) 依赖** |
| RuoYi.Api.Contracts | src/ | 跨模块契约：DTO + 端口 + 事件 + 编写抽象 | 接收跨切端口、调度编写抽象；**禁止引用 Domain 与任何基础设施包** |
| RuoYi.Domain | src/ | 系统域聚合（System/Tool/Shared） | Common 原语迁出；Demo 迁出；只剩系统标准模块 |
| RuoYi.Application | src/ | 系统模块用例 + 管道 Behaviors | Common/Ports 与 ITransactionalCommand 迁出；Demo 迁出 |
| RuoYi.Infrastructure | src/ | 组合根（Install/Observability/Configuration/Context/Push）；实现已分散至 6 个适配器 | Demo 适配器与演示 Job 迁出；映射注册改贡献点扫描；边界见 `infrastructure-decomposition-plan.md` |
| RuoYi.Api | src/ | 薄宿主：标准模块控制器 + 认证/过滤/中间件/JSON 管线 + 组合根 | Demo 控制器迁出；WeatherForecast.cs 删除；Excel 下载出口统一走 `Api.Contracts/Documents/Excel/ExcelFile` + `IExportNaming`（`Api/Excel/ExcelFileResults.cs` 已删除） |
| RuoYi.Modules.Demo | modules/（新建） | 纵向切片演示模块（全部 Demo + 9 个演示执行器 + 账单 DAG 示例） | 未来 `RuoYi.Modules.Project`/`RuoYi.Modules.Expense` 照此范式 |

### 2.2 目标依赖图

```
                    ┌────────────────────────────────────────────┐
                    │  宿主：RuoYi.Api / RuoYi.JobWorker          │
                    │  （组合根：装配核心 + 显式模块清单）          │
                    └──────┬──────────────────────┬──────────────┘
                           │                      │
        ┌──────────────────▼─────────┐   ┌────────▼─────────────────┐
        │ 核心：Application ─► Domain │   │ 模块：RuoYi.Modules.Demo  │
        │       Infrastructure ─► 两者│   │ （纵向切片，最外层叶子）   │
        └──────────────────┬─────────┘   └────────┬─────────────────┘
                           │                      │
              ┌────────────▼──────────────────────▼────────────┐
              │ 横切：Api.Contracts ─► SharedKernel ◄───────────┤
              │ （标记特性/领域原语均在 SharedKernel，零 Web 依赖）│
              └─────────────────────────────────────────────────┘

```

**模块引用规则（ArchTests 强制）**：

-   模块 **允许** 引用：SharedKernel、Api.Contracts，以及 1 个抽象程序集 `RuoYi.Infrastructure.Abstractions`  
    （+ Mediator.Abstractions、FluentValidation、`FrameworkReference Microsoft.AspNetCore.App`）。
-   模块 **禁止** 引用：`RuoYi.Domain`、`RuoYi.Application`、`RuoYi.Api`、其他模块，以及  
    **任何适配器与 `RuoYi.Infrastructure`**。  
    ——系统聚合与系统用例对模块**编译期不可见**，跨模块隔离由构造保证，而非约定。
-   核心程序集 **禁止** 引用任何 `RuoYi.Modules.*`（宿主除外，宿主是组合根）。
-   旧决策「模块引用 Infrastructure 是有意决策」已废止（2026-11-23）：`RuoYiJob`、映射/排序/数据权限、  
    安装种子契约、翻译基类统一收敛到 `RuoYi.Infrastructure.Abstractions`；适配器只由宿主装配。  
    详见 `infrastructure-decomposition-plan.md`。

## 3\. 设计规则

### D1 领域原语下沉 SharedKernel

`EntityBase/AuditableEntity/LogicalDeleteEntity/IDomainEvent/DomainEvent/IHasDomainEvents/IAggregateRoot/ValueObject/DomainException`  
从 `Domain/Common` 迁入 SharedKernel，命名空间统一为 `RuoYi.SharedKernel.Domain`（异常归 `RuoYi.SharedKernel.Exceptions`）。

-   这些是"领域原语"而非系统域模型，符合 SharedKernel 章程（"只放领域原语与元数据"）；  
    模块实体继承它们时不必引用含 SysUser 等系统聚合的 RuoYi.Domain。
-   SharedKernel 新增 `Mediator.Abstractions`（`IDomainEvent : INotification` 所需）。  
    它是纯抽象包、零实现依赖，与 Contracts/Domain 的既有许可一致；门禁从"仅 BCL"修订为"BCL + Mediator.Abstractions"。
-   `Domain/Shared/DataScope.cs` **留在 Domain**：它是系统权限模型，不是通用原语。
-   全仓 using 一次改写，不留 `RuoYi.Domain.Common` 别名。

### D2 跨切端口归位 Contracts（"谁消费"原则）

判定标准：**被多个模块/层消费的端口进 Contracts；只被单个适配器内部消费的接缝留在该适配器内。**

| 端口 | 现位置 | 去向 | 理由 |
| --- | --- | --- | --- |
| IUnitOfWork | Application/Common/Ports | Contracts/Persistence/ | 模块仓储保存后同样调用 `AggregateEvents.MarkSaved`（不注入 IUnitOfWork） |
| IExcelExporter / IExcelImporter | Application/Common/Ports | Contracts/Documents/Excel/ | 模块导出导入同权使用；PDF 端口在 Contracts/Documents/Pdf/ |
| IEmailSender / ISmsSender | Application/Common/Ports | Contracts/Notifications/ | 同上 |
| IRateLimiter | Application/Common/Ports | Contracts/RateLimiting/ | 限流不是通知能力，独立成节 |
| ITransactionalCommand | Application/Behaviors | Contracts/Commands/ | 模块写命令必须标记，纯 marker |
| EncryptorManager / IEncryptor | Infrastructure/Serialization | Platform/Serialization/Encryption | 仅 EncryptFieldAop 内部消费 |
| ILoginUserBuilder | Infrastructure/Identity | Identity/ | 仅 Identity 内部消费 |

`ITransactionalCommand` 迁出后，`TransactionPipelineBehavior`（留在 Application）改引用 Contracts——  
管道 Behaviors 是宿主级管线，不属于任何模块。

### D3 调度编写抽象上移 Contracts

上移（全部纯抽象，签名无 Quartz 类型）：

- `IJobRetryPolicy`、`IBroadcastRouter`、`IInstanceRegistry`、`IMapReduceExecutor`
  → `Contracts/Scheduling/`（与既有 `IJobScheduler`/`IJobExecutorRegistry` 同目录）。
- **`JobExecutionResult` 连带上移**：它是上述接口签名中的返回类型，漏迁会把 Infrastructure 类型拖进契约签名。
- `JobExecutorAttribute` **已在 `SharedKernel/Attributes`**，不再迁入 Contracts：它是零依赖的纯标记，
  调度扫描器只读取 `Name`/`Group`/`Description`；放进共享内核可让只写 Job 元数据的模块不引入 Quartz 语义。

`RuoYiJob` 基类（实现 `Quartz.IJob`，**禁止**进 Contracts，否则拖入 Quartz 包违反契约门禁）落在
`RuoYi.Infrastructure.Abstractions`（见 `infrastructure-decomposition-plan.md`），Job 终态落库经 `IJobLogWriter` 端口；
四个 InProcess/Exponential 实现、Quartz 宿主装配、`JobExecutorRegistry`/`BroadcastSubscriptionService` 留在
`RuoYi.Platform`。

模块 Job 写法：继承 `RuoYiJob`（Infrastructure.Abstractions）+ 注入 Contracts 语义接口 + 标注 `[JobExecutor]`（Contracts）。  
`SchedulingExtensions.AddRuoYiScheduling` 已支持 `params Assembly[]` 扫描，宿主把模块程序集传入即可，装配代码零改动。

### D4 表示层标记下沉 SharedKernel，不新建程序集

模块控制器标注 `[OperLog]`/`[RepeatSubmit]`/`[RequirePermission]`/`[RequireRole]` 不得反向引用宿主，  
四类标记全部下沉 SharedKernel——它们均为纯 BCL 元数据（过滤器/中间件在宿主侧经 `EndpointMetadata` 读取），  
且 SharedKernel 已有同类先例（`SensitiveAttribute`/`TranslationAttribute`/`EncryptFieldAttribute`）：

-   `OperLogAttribute`、`RepeatSubmitAttribute` → `SharedKernel/Web/`（命名空间 `RuoYi.SharedKernel.Web`）。
-   `RequirePermissionAttribute`/`RequireRoleAttribute`/`PermissionMode` 从  
    `Api/Filters/PermissionAuthorizationFilter.cs` 文件内拆出至 `SharedKernel/Web/` 独立文件；过滤器本体留在 Api。
-   宿主的 Filters/Middleware/JSON 管线**留在 Api**——全局管线经 MVC 全局过滤器与 ApplicationPart 机制  
    自动覆盖模块控制器，无需随模块分发。
-   **Excel 下载出口已统一，`ExcelFileResults` 不再存在**（`docs/excel-import-export-remediation-plan.md` WP-8 落地）：  
    纯件（`XlsxContentType`、纯函数 `Timestamped`）在 `SharedKernel/Excel/ExcelFileNames.cs`；  
    跨宿主/模块的载荷 `ExcelFile(Content, FileNameWithoutExtension)` 在 `Api.Contracts/Documents/Excel`；  
    展示时区时间戳由 `Api.Contracts/Documents/IExportNaming`（实现于 `RuoYi.Documents/Common/ExportNaming.cs`，Excel/PDF 共用，注入 `TimeProvider`）提供。  
    12 个导出动作统一写 `return File(file.Content, ExcelFile.ContentType, file.FileName)`——  
    模块控制器与宿主控制器同形，无需各自手写 `FileContentResult`，也不再需要宿主私有件。
-   **SharedKernel 零 [ASP.NET](http://ASP.NET) 依赖由门禁守住**（§7.2），防止 MVC 件渗入共享内核。

### D5 模块程序集范式（纵向切片）

一个模块 = 一个程序集，内含该模块全部层次（见 §5 目录规范）。成立依据：

-   Mediator 源生成器装在宿主、扫描全部引用程序集（`GenerateTypesAsInternal=false`），模块 Handler 自动拾取；  
    **宿主必须直接引用模块程序集**（传递引用不被扫描）。
-   MVC `AddApplicationPart` 由宿主对模块程序集显式调用，模块控制器自动路由；
-   FluentValidation 校验器由模块在自己的装配扩展中注册（宿主 `AddRuoYiApplication` 只扫 Application 程序集）；
-   全局过滤器（异常/权限/翻译）与中间件在宿主注册，对模块控制器同样生效。

### D6 注册贡献点（裁剪 = 删引用 + 删一行）

模块需要向宿主注入三类注册，全部"模块自带、宿主扫描"：

1.  **实体映射**：`RuoYi.Infrastructure.Abstractions` 提供 `IEntityMappingContributor { void Configure(IFreeSql fsql); }`  
    （含 FreeSql 类型，故不能进 Contracts）。  
    `EntityMappings.ConfigureEntityMappings(fsql, params Assembly[] moduleAssemblies)`：  
    先跑核心映射块（System/Gen，定义在 `RuoYi.Persistence.FreeSql`），再实例化各模块贡献者，最后统一 `Validate` 自检——  
    "表名/列名/主键齐全 + 列数一致"的启动即失败语义不变，`ConfiguredTypes` 覆盖模块实体。
2.  **DI 装配**：模块提供 `AddRuoYi{Module}Module(IServiceCollection)` 扩展，  
    注册本模块仓储/读侧端口/事件处理器/校验器；宿主显式调用（不引入程序集扫描魔法，组合根保持可读）。
3.  **调度执行器**：宿主把模块程序集传入 `AddRuoYiScheduling`（Api 管理端 ManageOnly 与 JobWorker 执行端都传）；  
    Job 类型由 SchedulingExtensions 按注册表自动 `AddTransient`，模块无需重复注册。

宿主侧维护一份**显式模块清单**（Api 与 JobWorker 各自的 `ModuleAssemblies` 静态数组），
映射扫描、调度扫描、ApplicationPart 三处共用，避免三处清单漂移。
模块程序集清单透传链：`AddRuoYiInfrastructure(config, moduleAssemblies)` → `AddRuoYiPersistence` →
延迟构建内 `ConfigureEntityMappings(fsql, moduleAssemblies)`。

### D7 范围边界（本次不做）

-   **Contracts 不引用 Domain**：防腐边界维持，LoginUser/SysUser 字段重复是有意成本。
-   **System/Monitor/Resource/Tool 控制器不拆出宿主**：标准系统模块与框架同生命周期；  
    未来出现第二宿主或标准模块裁剪需求时再议。
-   **IDataEncryptService/ILoginUserBuilder 不上移**（D2）。
-   **Persistence 独立程序集**：已由 `infrastructure-decomposition-plan.md` 升级为  
    `RuoYi.Infrastructure.Abstractions`（含 Persistence SPI）+ `RuoYi.Persistence.FreeSql` 两级（本条旧"本次不做"结论废止）。
-   不新建 Web 抽象程序集：当前共享表示层件均为纯元数据或可拆解的薄件，归 SharedKernel 即可。

## 4\. 处置表（逐文件）

### 4.1 迁移——领域原语（Domain → SharedKernel）

| 源 | 去向 | 命名空间 |
| --- | --- | --- |
| Domain/Common/BaseEntity.cs | SharedKernel/Domain/EntityBase.cs | RuoYi.SharedKernel.Domain |
| Domain/Common/AuditableEntity.cs | SharedKernel/Domain/AuditableEntity.cs | RuoYi.SharedKernel.Domain |
| Domain/Common/LogicalDeleteEntity.cs | SharedKernel/Domain/LogicalDeleteEntity.cs | RuoYi.SharedKernel.Domain |
| Domain/Common/DomainModel.cs | SharedKernel/Domain/ 按类型拆分独立文件（IDomainEvent/DomainEvent/IHasDomainEvents/IAggregateRoot/ValueObject） | RuoYi.SharedKernel.Domain |
| Domain/Common/DomainException.cs | SharedKernel/Exceptions/DomainException.cs | RuoYi.SharedKernel.Exceptions |

### 4.2 迁移——跨切端口与调度抽象（→ Contracts）

| 源 | 去向（命名空间 RuoYi.Api.Contracts.\*） |
| --- | --- |
| Application/Common/Ports/IUnitOfWork.cs | Persistence/IUnitOfWork.cs |
| Application/Common/Ports/IExcelPorts.cs | Excel/IExcelPorts.cs |
| Application/Common/Ports/INotificationSenderPorts.cs | Notifications/INotificationSenderPorts.cs |
| Application/Behaviors/ITransactionalCommand.cs | Commands/ITransactionalCommand.cs |
| Infrastructure/Scheduling/JobExecutionResult.cs | Scheduling/JobExecutionResult.cs |
| Infrastructure/Scheduling/Semantics/IJobRetryPolicy.cs（仅接口） | Scheduling/IJobRetryPolicy.cs |
| Infrastructure/Scheduling/Semantics/IBroadcastRouter.cs（仅接口） | Scheduling/IBroadcastRouter.cs |
| Infrastructure/Scheduling/Semantics/IInstanceRegistry.cs（仅接口） | Scheduling/IInstanceRegistry.cs |
| Infrastructure/Scheduling/Semantics/IMapReduceExecutor.cs（仅接口） | Scheduling/IMapReduceExecutor.cs |

四个实现类（ExponentialBackoffJobRetryPolicy/InProcessBroadcastRouter/SingleInstanceRegistry/InProcessMapReduceExecutor）
已迁入 `RuoYi.Platform/Scheduling`，实现 Contracts 接口；Quartz 宿主装配、`JobExecutorRegistry`、
`BroadcastSubscriptionService` 同在 `RuoYi.Platform`；`RuoYiJob` 基类在 `RuoYi.Infrastructure.Abstractions`。
`JobExecutorAttribute` 不在此表：已在 `SharedKernel/Attributes`（D3）。

### 4.3 迁移——表示层标记与 Excel 纯件（Api → SharedKernel）

| 源 | 去向 | 命名空间 |
| --- | --- | --- |
| Api/Filters/OperLogAttribute.cs | SharedKernel/Web/OperLogAttribute.cs | [RuoYi.SharedKernel.Web](http://RuoYi.SharedKernel.Web) |
| Api/Filters/RepeatSubmitAttribute.cs | SharedKernel/Web/RepeatSubmitAttribute.cs | [RuoYi.SharedKernel.Web](http://RuoYi.SharedKernel.Web) |
| Api/Filters/PermissionAuthorizationFilter.cs 内的 RequirePermissionAttribute / RequireRoleAttribute / PermissionMode | SharedKernel/Web/ 独立文件（过滤器本体留 Api） | [RuoYi.SharedKernel.Web](http://RuoYi.SharedKernel.Web) |
| Api/Excel/ExcelFileResults.cs 中的 XlsxContentType / TimestampedName | SharedKernel/Excel/ExcelFileNames.cs（新建纯件） | RuoYi.SharedKernel.Excel |

`Api/Excel/ExcelFileResults.cs` 已**整体删除**（后续 Excel 整改：它剩下的只是纯转发）：
xlsx 载荷 `ExcelFile(Content, FileNameWithoutExtension)` 落在 `Api.Contracts/Documents/Excel/ExcelFile.cs`，
文件名时间戳端口 `IExportNaming` 落在 `Api.Contracts/Documents/`、实现于 `RuoYi.Documents/Common/ExportNaming.cs`；
12 个导出动作统一写 `File(file.Content, ExcelFile.ContentType, file.FileName)`，签名仍为 `Task<FileContentResult>`
（单分支返回，配合 R 包装门禁的 FileResult 豁免，见 §7.1）。

> **契约命名评审结论（2026-11-23，PDF 落地后修订）**：程序集按能力命名为 `RuoYi.Documents`；
> 文档契约根目录为 `Api.Contracts/Documents`，共用 `IExportNaming` 在根部；
> Excel 专属 `ExcelFile`/`IExcelExporter`/`IExcelImporter` 在 `Documents/Excel/`；
> PDF 专属 `IPdfExporter`/`PdfFile` 在 `Documents/Pdf/`，不提前泛化为 `DocumentFile`
> （MIME/扩展名仍是格式常量，泛化后仍需分支且失去类型约束）。Word 落地时按同一规则新增端口与载荷。

### 4.4 迁移——Demo 全量（六程序集 → RuoYi.Modules.Demo，新建）

模块内命名空间根：`RuoYi.Modules.Demo`。**路由字符串一律不改**（前端零改动）。

| 源 | 去向（模块内目录） |
| --- | --- |
| Domain/Demo/DemoEntities.cs | Domain/TestDemo.cs |
| Domain/Demo/TestDemoEvents.cs | Domain/TestDemoEvents.cs |
| Contracts/Dtos/TestDemoDtos.cs | Dtos/TestDemoDtos.cs |
| Application/Demo/TestDemoCommands.cs | Application/TestDemoCommands.cs |
| Application/Demo/TestDemoQueries.cs | Application/TestDemoQueries.cs |
| Application/Demo/Ports/ITestDemoRepository.cs | Application/Ports/ITestDemoRepository.cs |
| Infrastructure/Persistence/Repositories/TestDemoRepository.cs | Persistence/TestDemoRepository.cs |
| Infrastructure/Persistence/EntityMappings/EntityMappings.Demo.cs | Persistence/DemoEntityMappings.cs（改写为 IEntityMappingContributor） |
| Infrastructure/ReadModels/Demo/TestDemoQueryHandlers.cs | ReadModels/TestDemoQueryHandlers.cs |
| Infrastructure/Notifications/TestDemoValueChangedEventHandler.cs | Notifications/TestDemoValueChangedEventHandler.cs（**改写**，见下方注） |
| Infrastructure/Scheduling/Jobs/ 全部 10 个文件（9 执行器 + BillDto） | Jobs/（同名平移） |
| Api/Controllers/Demo/DemoRedisController.cs | Controllers/DemoRedisController.cs |
| Api/Controllers/Demo/DemoSampleController.cs | Controllers/DemoSampleController.cs |
| Api/Controllers/TestDemoController.cs | Controllers/TestDemoController.cs |
| —（新建） | DemoModule.cs（Assembly 属性 + AddRuoYiDemoModule 装配扩展） |
| —（新建） | RuoYi.Modules.Demo.csproj |

> **注：事件处理器必须改写。** 现实现直接 `fsql.Insert(new SysOperLog{...})` 写系统审计表，  
> 依赖 `RuoYi.Domain.System`——模块禁止引用 Domain，且"模块直写系统表"违反 §5 模块间通信规则。  
> 改写为：经 `IPublisher` 发布 **Contracts 集成事件 `OperLogEvent`**  
> （字段覆盖 Title/BusinessType/OperName/UserId/DeptId/OperParam 等全部所需），  
> 由系统侧既有 `OperLogNotificationHandler` 落库。改写后处理器依赖仅剩  
> IPublisher（Mediator）+ CurrentUserAmbient（Contracts）+ ILogger，  
> 作为"模块→系统经集成事件通信"的参考样板。

### 4.5 删除

| 对象 | 说明 |
| --- | --- |
| Api/WeatherForecast.cs | 模板残留，全仓无引用 |
| InfrastructureExtensions.cs 中 ITestDemoRepository 注册行 | 迁入 DemoModule |
| EntityMappings.cs 中 `ConfigureDemo(fsql)` 调用 | 改由贡献点扫描 |
| Domain/Demo、Application/Demo、ReadModels/Demo、Controllers/Demo 空目录 | 随迁移清空 |

### 4.6 修改（核心程序集与宿主）

| 文件 | 改动 |
| --- | --- |
| SharedKernel.csproj | \+ Mediator.Abstractions |
| Contracts.csproj | 不变（新抽象均为纯类型，Mediator.Abstractions 已有） |
| EntityMappings.cs | ConfigureEntityMappings 增加模块程序集参数 + 贡献者扫描；新增 IEntityMappingContributor.cs |
| FreeSqlConfigurator / InfrastructureExtensions | 按 D6 透传链传递模块程序集清单；删除 Demo 注册行 |
| Api/Program.cs | \+ 模块引用与 ModuleAssemblies 清单；AddRuoYiDemoModule；AddApplicationPart(模块)；调度/映射传入模块程序集 |
| JobWorker/Program.cs | 同上（无 MVC，跳过 ApplicationPart） |
| Api.csproj / JobWorker.csproj | \+ RuoYi.Modules.Demo 引用 |
| Application/Behaviors/TransactionPipelineBehavior.cs | ITransactionalCommand/IUnitOfWork 改引用 Contracts |
| 全仓 \*.cs | 原语/端口/特性命名空间 using 一次改写；核心程序集中指向 Demo 类型的注释（SysConfig.cs、SysConfigRepository.cs、TranslationAttribute.cs 共 3 处）改写为不依赖 Demo 的表述 |
| RuoYi.Net.slnx | \+ /modules/ 文件夹、RuoYi.Modules.Demo、RuoYi.Modules.Demo.Tests |
| Application/Tool/Templates/GenTemplates.cs + GenCodeRenderer.cs | 产物路径改模块范式（§6） |
| tests/（三个测试项目） | 见 §7.3 |
| backend/AGENTS.md、docs/layering-refactor-plan.md、docs/ddd-refactor-plan.md | 修订记录回写（§9） |

## 5\. 模块范式规范（新增扩展模块照抄）

以 `RuoYi.Modules.Project`（项目管理）为例，目录与职责：

```
modules/RuoYi.Modules.Project/
├── RuoYi.Modules.Project.csproj      # 引用：SharedKernel/Contracts + Infrastructure.Abstractions（见 §2.2）
│                                     # + Mediator.Abstractions + FluentValidation + FrameworkReference
├── ProjectModule.cs                  # public static Assembly Assembly; AddRuoYiProjectModule(IServiceCollection)
├── Domain/                           # 聚合（EntityBase + IAggregateRoot + 行为/工厂）+ XxxEvent
├── Dtos/                             # Vo/Bo（模块私有契约，不进核心 Contracts）
├── Application/
│   ├── XxxCommands.cs                # 写：sealed record + Handler，实现 ITransactionalCommand
│   ├── XxxQueries.cs                 # 读：仅 record 定义
│   ├── XxxValidators.cs              # FluentValidation（模块装配扩展中注册）
│   └── Ports/IXxxRepository.cs       # 仓储端口（聚合语义 + CAS 乐观锁）
├── Persistence/
│   ├── XxxRepository.cs              # IFreeSql + AggregateEvents.MarkSaved；数据权限叠加
│   └── ProjectEntityMappings.cs      # IEntityMappingContributor，显式表/列/主键
├── ReadModels/XxxQueryHandlers.cs    # IQueryHandler 实现，FreeSql ISelect → DTO 直出
├── Notifications/XxxEventHandler.cs  # 每个领域事件一个消费者
├── Jobs/XxxJob.cs                    # 可选：RuoYiJob + [JobExecutor] + Contracts 语义接口
└── Controllers/XxxController.cs      # 显式 R<T>；[OperLog]/[RepeatSubmit]/[RequirePermission] 来自 SharedKernel

```

宿主接线（每个宿主：csproj 加 1 个 ProjectReference + 清单加 1 项 + 1 行装配调用；Api 另加 1 行 ApplicationPart）：

```csharp
// 1) 模块清单（Program.cs 局部数组，映射/调度/ApplicationPart 共用）
var moduleAssemblies = new[] { DemoModule.Assembly, ProjectModule.Assembly };
// 2) 装配
builder.Services.AddRuoYiProjectModule();

```

硬规则（沿用 DDD 方案并扩展到模块）：不变量只在领域行为/工厂；写命令必标 ITransactionalCommand；  
更新走 CAS；写操作叠加数据权限；实体映射显式声明；每个领域事件有消费者；控制器显式返回 R  
（文件下载动作返回 FileResult 除外）。  
**模块间通信只允许经 Contracts 集成事件（Mediator INotification），禁止跨模块直接引用、禁止直写他模块表。**

命名与表结构约束（编译/门禁强制）：

-   模块名（Pascal 化后）**不得与模块内任何实体类名相同**：根命名空间 `RuoYi.Modules.{Module}`  
    会与同名类型冲突（CS0118，命名空间优先于 using 解析）。如 Project 模块内聚合命名 ProjectTask 而非 Project。
-   模块表必须含实体基类对应的**审计列全集**（create\_by/create\_dept/create\_time/update\_by/update\_time；  
    含 del\_flag 时实体继承 LogicalDeleteEntity）：映射门禁要求实体每个可写属性都有显式蛇形列名，  
    基类审计属性缺列即启动自检/门禁失败。

## 6\. 代码生成对齐（GenTemplates 产物 = 模块范式）

产物共 16 套：后端模块切片 11 份 + 前端 4 份 + 菜单 SQL 1 份。产物路径即模板字典键，随模型渲染展开：

| 产物 | 路径 |
| --- | --- |
| 实体 | modules/RuoYi.Modules.{{Module}}/Domain/{{Class}}.cs |
| DTO（Vo/Bo） | modules/RuoYi.Modules.{{Module}}/Dtos/{{Class}}Dtos.cs |
| 仓储端口 | modules/RuoYi.Modules.{{Module}}/Application/Ports/I{{Class}}Repository.cs |
| Query / Command | modules/RuoYi.Modules.{{Module}}/Application/{{Class}}Queries.cs / {{Class}}Commands.cs |
| 仓储实现 | modules/RuoYi.Modules.{{Module}}/Persistence/{{Class}}Repository.cs |
| 实体映射 | modules/RuoYi.Modules.{{Module}}/Persistence/{{Module}}EntityMappings.cs（贡献者形态） |
| 读侧 Handler | modules/RuoYi.Modules.{{Module}}/ReadModels/{{Class}}QueryHandlers.cs |
| 控制器 | modules/RuoYi.Modules.{{Module}}/Controllers/{{Class}}Controller.cs |
| 项目文件 | modules/RuoYi.Modules.{{Module}}/RuoYi.Modules.{{Module}}.csproj |
| 装配扩展 | modules/RuoYi.Modules.{{Module}}/{{Module}}Module.cs |
| 前端 / 菜单 SQL | frontend/src/api/…、frontend/src/views/…、sql/…（与源端路径一致） |

配套改动：产物路径即模板字典键（随模型渲染展开，支持按类名/模块名命名）；模板内命名空间/using 对齐原语与端口新位置；  
`GenCodeRenderer.ToModel` 派生列分组（FormFields 去审计列与 version 列，保证工厂参数与 @last 尾逗号守卫正确）/  
主键/字典/控件开关/权限前缀/基类选择/字符串长度；生成器单元/集成测试断言同步。  
生成结果验收标准：**产物目录拷贝进 modules/ 后，宿主加引用与接线（清单 + 装配行 + ApplicationPart）即可编译运行**  
（S7 已以含 dept\_id/user\_id/version/del\_flag 的全特征表演练验证：编译 0 错误、门禁全绿、路由按 R 包装契约响应）。

渲染器能力（零第三方依赖）：`{{Path}}` 取值、`{{#each}}`/`{{#if}}`/`{{#unless}}` 嵌套、  
循环变量 `@index`/`@first`/`@last`；**不支持 `{{else}}`**——分支模板一律写成 if/unless 对。

已知限制（源端模板遗留，后续迭代）：读侧查询暂为 EQ 语义（LIKE/BETWEEN 未实现）；  
前端 types/vue 模板的 `TsType`/`IsDateTime`/`HtmlTypeIs*` 字段尚未派生，前端表单/搜索控件生成后需人工补全。

## 7\. 门禁改造（ArchTests）

### 7.1 既有门禁修正

| 门禁 | 改动 |
| --- | --- |
| 程序集锚点 | Api 锚点 `typeof(AuthController)`；JobWorker 锚点 `Assembly.Load("RuoYi.JobWorker")`；模块程序集**运行时发现**——扫描 `modules/RuoYi.Modules.*/bin` 按程序集名加载（门禁不得编译期引用模块，否则裁剪契约"删引用后仍编译"不成立）；配套健全性门禁"宿主引用的模块必须被门禁发现"，防止空扫描假绿 |
| 控制器动作必须显式返回R包装 | 现用 `Namespace == "RuoYi.Api.Controllers"` 精确匹配，Controllers/System 等子命名空间漏检；改为前缀匹配并覆盖模块控制器命名空间。**文件下载豁免**：14 个既有下载动作（11 个 Excel 导出/模板 + OSS download + Gen download/batchGenCode）返回 `Task<IActionResult>`/`FileContentResult`，属合法形态——豁免 `FileResult` 及其子类，其余动作仍强制 R |
| 共享内核不得依赖业务程序集 | 保留；包许可修订为 BCL + Mediator.Abstractions |
| 契约层不得依赖基础设施程序集 | 保留（Quartz 已在禁止清单，D3 上移后自动受守） |
| 所有领域实体必须显式配置映射 / 每个领域事件必须有消费者 / 聚合根必须继承实体基类 | 扫描范围从 Domain 扩展为 Domain + 全部模块程序集；原语类型判定改 SharedKernel |
| 仓储端口必须定义在应用层并有基础设施实现 | 保留（核心）；新增模块变体：模块内 \*Repository 端口必须有同模块实现 |
| 领域层不得包含仓储与读模型端口 | 保留；模块同样适用 |

### 7.2 新增门禁

1.  核心程序集（除 Api/JobWorker 宿主）不得依赖 `RuoYi.Modules`；
2.  模块不得依赖 `RuoYi.Domain`、`RuoYi.Application`、`RuoYi.Api.Controllers/Filters/Middleware`、其他模块；
3.  SharedKernel 不得依赖 `Microsoft.AspNetCore`（标记特性归队后仍保持零 Web 框架依赖）；
4.  模块控制器动作同样受 R 包装/权限标注检查覆盖；
5.  裁剪演练（集成测试形态）：以"不含模块引用"的宿主配置构建 DI 容器，断言标准端点服务可解析、Demo 服务不可解析。

### 7.3 测试迁移

| 现测试 | 去向 |
| --- | --- |
| UnitTests/ApplicationLayerTests.cs 中 TestDemoCommandHandlerTests | 新建 tests/RuoYi.Modules.Demo.Tests（单元） |
| UnitTests/DomainModelTests.cs 中 Demo 实体用例 | 同上 |
| IntegrationTests/DiSmokeTests.cs 中 Demo 解析断言 | 同上（模块 DI 冒烟，自包含组合） |
| UnitTests/StranglerRouterTests.cs | 无需改动（仅使用路由字符串，无模块类型依赖；裁剪后网关 /demo 分流命中 404 属预期） |
| 代码生成测试（preview/download 产物断言） | 随 §6 产物路径更新 |

裁剪 Demo 时同步删除 Demo.Tests 项目——测试随模块走，核心测试项目不残留模块引用。

**Demo.Tests 装配要点**：宿主 `AddMediator` 是源生成器产出的公开注册方法（`GenerateTypesAsInternal=false`），  
未装生成器的项目调用的实际上是宿主程序集的生成结果。Demo.Tests 要做"核心 + 模块"的自包含组合冒烟  
（不依赖 Api），必须**自装 Mediator.SourceGenerator**（与两个宿主同款），引用模块 + Application +  
所需适配器（拆分前为 Infrastructure；拆分后按测试实际用到的适配器显式引用）；  
否则模块 Handler 不会被注册。

## 8\. 实施步骤（每步结束门禁必须全绿）

| 步 | 内容 | 验证 | 状态 |
|---|---|---|---|
| S1 | 原语下沉 SharedKernel（D1）+ 全仓 using 改写 | build + ArchTests + UnitTests | 已完成 |
| S2 | 跨切端口/调度抽象上移 Contracts（D2/D3，含 JobExecutionResult） | 同上 + SchedulingTests | 已完成 |
| S3 | 标记特性与 Excel 纯件下沉 SharedKernel（D4），新增 SharedKernel 零 Web 依赖门禁 | 同上 + 离线 IntegrationTests | 已完成 |
| S4 | 映射贡献点改造（D6-1）：IEntityMappingContributor + 扫描 + 自检扩展 | 启动自检 + 映射门禁 | 已完成（拆分前形态） |
| S5 | Demo 模块程序集落地（D5）：按 §4.4 平移 + 事件处理器改写 + DemoModule 装配 + 双宿主接线 + 测试迁移 | 全部门禁 + 手工冒烟 /demo/*、/testDemo/*、/monitor/job 触发演示执行器 | 已完成（Workflow 模块同范式） |
| S6 | 门禁改造（§7）+ 裁剪演练（删引用删一行 → 编译/门禁/404 验证 → 恢复） | §1-2 验收 | 已完成 |
| S7 | 代码生成模板对齐（§6）+ 生成产物落地演练 | 生成器测试 + 产物编译演练 | 已完成（`tools/GenCompileSmoke`） |
| S8 | 文档回写（§9）+ 逐行比对处置表与最终字节 | 处置表逐项核销 | 随基础设施拆分收口 |

S1–S4 为纯核心改动，S5 起模块范式生效；全程单分支顺序提交，每步可独立构建，不做跨步半成品。
当前实际门禁：`ArchTests` 58 项全绿（含模块运行时发现、模块边界、R 包装与权限标注、映射完整性）。

## 9\. 文档同步

-   `backend/AGENTS.md`：分层依赖图、端口归属表、"新增模块清单"整节替换为 §5 模块范式；  
    调度/映射/测试相关段落同步；现状日期与里程碑更新。
-   `docs/layering-refactor-plan.md`：§3 文件归属模板、§11 拆分就绪、§12 模块检查表追加修订记录指向本文。
-   `docs/ddd-refactor-plan.md`：§2.1 领域原语位置（Domain/Common → SharedKernel/Domain）追加修订记录。
-   `docs/dotnet10-migration-plan.md`：模块清单与代码生成产物描述同步。

## 10\. 风险与对策

| 风险 | 对策 |
| --- | --- |
| Mediator 源生成器未拾取模块 Handler | S5 首先以 DiSmoke 验证模块 Command/Query 可解析；宿主必须直接引用模块（传递引用不扫描）；Demo.Tests 自装生成器 |
| FreeSql 映射贡献者漏配/重复配置 | ConfigureEntityMappings 统一 Validate 自检不变；ConfiguredTypes 交叉校验扩展到模块实体，启动即失败 |
| 命名空间前缀匹配误判（RuoYi.Api 命中 Contracts） | 沿用 LayeringTests 既有做法：宿主边界只用 Controllers/Filters/Middleware 专属命名空间；模块边界用 RuoYi.Modules 前缀 |
| 调度执行器名跨模块冲突 | JobExecutorRegistry 构造即校验名称冲突（既有能力），模块清单传入后自动覆盖 |
| 裁剪后调度配置指向缺失执行器 | JobSchedulerBootstrap 记警告跳过（既有行为）；appsettings `Scheduling:Jobs` 现为空，无配置残留 |
| 全局过滤器对模块控制器不生效 | 权限/异常/翻译过滤器均为 MVC 全局注册，ApplicationPart 控制器天然覆盖；S5 冒烟含权限点与操作日志落库断言 |
| 一次性命名空间改写遗漏 | 每步以编译器为准（无别名垫片，漏改即编译错误），配合门禁全绿收尾 |
| 代码生成产物与范式漂移 | S7 把"产物拷贝即可编译"作为验收门禁，而非仅断言字符串 |

## 11. 评审结论（2026-11-23）

| 视角 | 结论 | 依据 / 处置 |
|---|---|---|
| 产品 | 问题真实、方案必要：Demo 已从核心六程序集清零，模块可裁剪、可复制；剩余工作不改变任何业务语义，属于"模块 SDK 化"的前置工程 | 宿主删除模块引用 + 装配行的裁剪契约已由 ArchTests 模块运行时发现机制守住 |
| 架构 | 前后端闭环不变：路由、DTO、数据库 Schema 均未变；模块引用面与现有 CQRS/DDD/事务/门禁兼容；目标引用面交由 `infrastructure-decomposition-plan.md` 收敛 | 模块已收敛为仅引用 `RuoYi.Infrastructure.Abstractions`，白名单与包矩阵门禁已生效 |
| 资深 | 无重复实现；三处收口：`JobExecutorAttribute` 归 SharedKernel（非 Contracts）、`Excel` 契约不提前泛化为 `DocumentFile`、`RuoYiJob` 的 wfContext 辅助保留但视为 Job 编程模型的一部分 | 本文 D3/§4.2/§4.3 已按此修正 |
| 质量 | 现有 58 项 ArchTests + ContractTests 黄金报文 + `tools/gate.ps1` + `GenCompileSmoke` 覆盖本方案；缺口是"模块可传递包面"尚无门禁，由基础设施拆分 S7 的包矩阵门禁补齐 | 拆分完成后重跑裁剪演练与模块包面断言 |

## 12. 修订记录

| 版本 | 日期 | 变更 |
| --- | --- | --- |
| v1.0 | — | 初版：模块程序集落地、契约归位、注册贡献点与门禁。 |
| v1.1 | 2026-11-23 | 废止 §2.2「模块允许引用 Infrastructure」与 §D7「不做 Persistence 独立程序集」；模块引用面改为 1 个抽象程序集白名单；`RuoYiJob`/映射/排序/数据权限/安装种子/翻译基类的目标位置改由 `infrastructure-decomposition-plan.md` 定义（v1.1 收敛为 1 抽象 + 6 适配器）。 |
| v1.2 | 2026-11-23 | `Excel.Npoi` 重定位为 `RuoYi.Documents`：承载 Excel/Word/PDF 等全部文档能力（NPOI 仅占 `Excel/` 子目录）；契约目录 `Api.Contracts/Excel` 扩为 `Api.Contracts/Documents`，下载载荷泛化为 `DocumentFile`。 |
| v1.3 | 2026-11-23 | 四维评审落稿：记录 S1–S7 已完成状态；`JobExecutorAttribute` 归 `SharedKernel/Attributes`（撤销 v1.2 契约迁移表述）；撤回 `DocumentFile` 提前泛化，契约层保留 `Excel` 命名，待第二种格式落地再改名；新增 §11 评审结论。 |
| v1.4 | 2026-11-23 | 基础设施拆分落地：模块引用面由整包 `RuoYi.Infrastructure` 切至 `RuoYi.Infrastructure.Abstractions`，白名单门禁 `InfrastructureBoundaryTests` 生效；同步执行状态与 §11 评审结论。 |
| v1.5 | 2026-11-23 | PDF 导出落地：`RuoYi.Documents/Pdf`（PDFsharp-MigraDoc 6.2.4 + 内置 Noto Sans SC）、`Api.Contracts/Documents/IPdfExporter` + `PdfFile`、`PdfOptions` 与 `POST /system/user/exportPdf`；Excel 契约保持原名，不引入 `DocumentFile`。 |
| v1.6 | 2026-11-23 | 文档契约目录收敛：`Api.Contracts/Excel` 迁入 `Api.Contracts/Documents/Excel`，PDF 契约迁入 `Documents/Pdf`，共用文件名端口 `IExcelExportNaming` 重命名为 `IExportNaming` 并落在 `Documents/` 根部；实现随迁移至 `RuoYi.Documents/Common/ExportNaming.cs`。 |