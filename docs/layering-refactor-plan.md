# 分层重构实施方案（方案 B：读模型下沉）

> **修订（2026-11-23）**：基础设施拆分已落地，文中"RuoYi.Infrastructure/xxx、类型位于 Infrastructure 目录"等路径为拆分前快照；现行程序集边界与类型归属以 [infrastructure-decomposition-plan.md](./infrastructure-decomposition-plan.md) 为准（Persistence.FreeSql / Caching.Redis / Documents / Identity / Ai / Platform / Infrastructure.Abstractions / 组合根）。

- 版本：v1.0（2026-11-17）
- 适用范围：`backend/` 全部工程
- 关联文档：`dotnet10-migration-plan.md` §3.1 解决方案结构、§3.2 Mediator 使用约定（本文对二者做细则修订，见第 7 节）
- 目标：在功能迁移尚未铺开的窗口期，把"谁是内层、谁持有实现"这条依赖线一次性画对，并用 NetArchTest 门禁固化，后续模块按模板扩展，不再回退。

---

## 1. 为什么选方案 B

当前骨架存在三类结构性问题（详细证据见评估结论）：

1. **依赖泄漏**：`RuoYi.Api.Contracts` 引用 `StackExchange.Redis`；`RuoYi.Application` 引用 `FreeSql`/`FreeSql.Repository`，Handler 里直接写 `ISelect<T>` 查询 DSL。
2. **抽象空转**：`IRepository<T>`（仅 GetById/GetAll）、`IUnitOfWork`、`IDomainEvent`、`Api.Contracts.Events` 全部无消费方；真实数据访问由 Handler 直连 `IFreeSql`，分层只停留在目录。
3. **表示层逆流**：MVC 过滤器、请求中间件、JSON 序列化管线住在 `RuoYi.Infrastructure`，使基础设施层绑定 ASP.NET Core，`RuoYi.JobWorker` 被动拖入 Web 栈。

方案 A（应用层保留 QueryHandler，仅靠端口隔离 ORM）能解决第 1 条，但解决不了第 2 条：只要 QueryHandler 还在应用层，就必须在应用层定义足够宽的查询端口，最终仍会退化为"端口里塞一个 ISelect 包装"。**方案 B 把读侧整体下沉到基础设施的 ReadModels，应用层不再有"需要 ORM 才能写"的代码，从物理上消除 ORM 进入应用层的动机。**

代价与取舍：

- 用例意图（Query 定义）与实现（QueryHandler）分处两个程序集，`Infrastructure → Application` 成为唯一新增的反向引用；该方向属"外层依赖内层"，不构成环，且在门禁中显式白名单化（只禁 `Application → Infrastructure`）。
- Controller 同时引用 `Application`（Command/Query 定义）与 `Contracts`（DTO），这是方案 B 的固有形态。

---

## 2. 目标依赖图

```
RuoYi.Api ──────────► RuoYi.Application ──► RuoYi.Domain ──► RuoYi.SharedKernel
    │                      │                    ▲                  ▲
    │                      └──► RuoYi.Api.Contracts ───────────────┘
    │                                  ▲
    └──────────► RuoYi.Infrastructure ─┘
                        │
                        └──► RuoYi.Application（仅 ReadModels 使用 Query 定义）
```

| 层 | 允许引用 | 明确禁止 |
|---|---|---|
| SharedKernel | **仅 BCL**（R/PageResult/异常/常量/校验属性/字符串工具） | 任何 `RuoYi.*`、加密/ID 生成/ORM/Web/分页工具（已在 DDD 深化中下沉） |
| Api.Contracts | SharedKernel、Mediator.Abstractions | 任何基础设施包（FreeSql / StackExchange.Redis / ASP.NET Core / CAP / Quartz） |
| Domain | SharedKernel | Application、Infrastructure、Contracts、任何 ORM |
| Application | Domain、Contracts、SharedKernel、FluentValidation、Mediator.Abstractions | FreeSql 及任何 ORM、StackExchange.Redis、ASP.NET Core、Infrastructure |
| Infrastructure | Domain、Contracts、SharedKernel、Application（仅读侧）、基础设施包 | ASP.NET Core MVC、`RuoYi.Api.*` 宿主命名空间 |
| Api | 全部、ASP.NET Core | — |

## 3. 各层职责与文件归属（模板）

> 修订（2026-11-18，模块化重构）：本节模板仅适用于**核心程序集内的标准系统模块**。
> 新增扩展模块（项目管理/费控等）一律按 `module-refactor-plan.md` §5 的**模块程序集范式**（纵向切片，
> `modules/RuoYi.Modules.{Module}/` 内含全部层次），不再往核心六程序集加文件。
> 领域原语已迁 `SharedKernel/Domain`（不再在 `Domain/Common`）；`IUnitOfWork` 已迁 `Contracts/Persistence`；
> Excel/通知端口与 `ITransactionalCommand` 已迁 Contracts（见 module-refactor-plan §4.2）。

| 关注点 | 归属 | 目录示例 |
|---|---|---|
| 端口（缓存/锁/原子脚本/当前用户/客户端信息/翻译/令牌/认证策略/密码/数据范围） | Contracts | `Caching/`、`Context/`、`Security/`、`Auth/` |
| 分页契约（PageQuery/PageRequest/OrderByItem） | Contracts | `Querying/PageQuery.cs`（排序列白名单在 Infrastructure 校验） |
| 聚合 / 领域事件 / 值对象 | Domain | `Common/DomainModel.cs`、`{模块}/{Xxx}Events.cs` |
| 跨层数据契约（Vo/Bo/LoginUser/RoleDto） | Contracts | `Dtos/`、`Models/` |
| 用例意图（Command / Query 定义） | Application | `Demo/TestDemoQueries.cs`（仅 record） |
| 写用例实现 + 校验 + 管道 | Application | `Demo/TestDemoCommands.cs`、`Behaviors/` |
| 读用例实现（FreeSql 直出 DTO） | Infrastructure.ReadModels | `ReadModels/Demo/TestDemoQueryHandlers.cs` |
| 仓储 / 读模型 / 工作单元端口（`I*Repository`、`I*Reader`、`IUnitOfWork`） | Application | `{Module}/Ports/IXxxRepository.cs`、`Common/Ports/IUnitOfWork.cs`（Domain 不放端口） |
| 仓储 / UoW / 数据权限 / 会话 | Infrastructure.Persistence | `Persistence/Repositories/`、`Persistence/UnitOfWork/` |
| 值对象式全局上下文实现 | Infrastructure.Identity | `CurrentUserAccessor.cs` |
| MVC 过滤器 / 中间件 / JSON 管线 | Api | `Filters/`、`Middleware/`、`Serialization/` |

**新增一个模块时的固定文件清单**（这是"样"的核心，迁移其余 51 个 Controller 时照抄）：

```
Contracts/Dtos/{Module}/XxxVo.cs            入参出参契约
Application/{Module}/XxxCommands.cs          Command + CommandHandler（写）
Application/{Module}/XxxQueries.cs           Query 定义（读，仅 record）
Application/{Module}/XxxValidators.cs        FluentValidation
Domain/{Module}/Xxx.cs                       实体
Application/{Module}/Ports/IXxxRepository.cs 仓储端口（Domain 不放端口）
Infrastructure/Persistence/Repositories/XxxRepository.cs
Infrastructure/ReadModels/{Module}/XxxQueryHandlers.cs
Api/Controllers/XxxController.cs
```

## 4. 关键设计决策

| 编号 | 决策 | 理由 | 若违反的后果 |
|---|---|---|---|
| D1 | QueryHandler 一律实现于 `Infrastructure.ReadModels`，`Application` 内不得出现 `IQueryHandler` 实现 | 读侧允许 FreeSql 直出 DTO（务实 CQRS），但实现必须留在能看见 ORM 的层 | 应用层重新长出 `ISelect<T>` |
| D2 | 写侧经 `IXxxRepository` 端口，参数/返回值为实体或基元，**不得出现 FreeSql 类型** | 端口按用例切，不按实体切；泛型仓储会复发泄漏 | 出现"能注入 IFreeSql 的端口" |
| D3 | 事务端口 `IUnitOfWork` 定义在 Domain，由 `TransactionPipelineBehavior` 包裹 Command | 事务是用例边界，不是 Handler 内部细节；为 CAP Outbox 预留同库同事务挂载点 | 事务散落在 Handler、Outbox 无法原子 |
| D4 | 缓存/锁/Lua 拆成 `ICacheStore` / `IDistributedLock` / `IAtomicScript` 三个语义端口 | `IRedisService.Database` 把 `IDatabase` 全 API 面变成契约，绕开统一序列化 | 双跑期会话编码不一致、SE.Redis 大版本升级波及契约层 |
| D5 | `ICurrentUser` 注入，取值实现 `CurrentUserAccessor` 内部仍用 AsyncLocal | 去掉 Service Locator 隐式依赖，Handler/扩展可单测；AOP（FreeSql 审计）无法注入，只能读 ambient 值，属受控例外 | 静态上下文被业务代码到处引用，无法替换 |
| D6 | MVC 过滤器 / 中间件 / JSON 管线归属 Api，Infrastructure 不得引用 ASP.NET Core MVC | Worker 复用基础设施而不背 Web 栈；表示层策略应可替换 | Infrastructure 成为"Web 附属品" |
| D7 | 统一响应 `R<T>` 由 Filter 隐式包装保留（与源端断言一致），但 Controller 返回值**显式**声明业务类型并在 OpenAPI 文档化 | 不改前端契约的前提下，避免 OpenAPI 与运行时不一致（后续补 SchemaTransformer） | 生成客户端类型错误 |
| D8 | 超管判定收敛为 `LoginUser.IsSuperAdmin`（ID / roleKey / `*:*:*` 三条件），删除硬编码雪花 ID | 三处规则不一致会产生越权/误判 | 新增入口遗漏超管放行 |
| D9 | Controller **显式**返回 `R<T>`，删除隐式包装过滤器 | 隐式包装使 OpenAPI 与运行时不一致；显式即文档 | 契约漂移、客户端代码生成错误 |
| D10 | `[Translation]` 回填改为结果写出前 **await**（`TranslationResultFilter` + `TranslationWalker`） | `JsonTypeInfo.OnSerializing` 是同步回调，只能阻塞等待；改为显式异步可取消、可测 | 请求线程阻塞、取消令牌丢失 |
| D11 | 事件必须有消费者：`LoginInfo`/`OperLog` 落库，`Process` 过渡期记日志；登录流程发布登录日志并兜底异常 | 无消费者的契约是僵尸资产，且丢失双跑期观测 | MSG0005 告警、登录审计缺失 |
| D12 | Infrastructure 不引用 ASP.NET Core 共享框架：Identity 基元改用 `Microsoft.Extensions.Identity.Core`，JWT 只用 `System.IdentityModel.Tokens.Jwt` | 基础设施可被 Worker 复用而不背 Web 栈 | 基础设施被 Web 框架绑架 |
| D13 | 请求来源（IP/浏览器/OS）经 `IClientInfo` 端口注入，实现在 Api | 基础设施不得读 `HttpContext`，但日志需要这些字段 | 基础设施反向依赖 HTTP |

## 5. 实施步骤（已完成项打勾）

1. **门禁先行**：ArchTests 增加第三方程序集规则、"Application 无 QueryHandler"、"Contracts 无基础设施包"、"Infrastructure 无 MVC"。✔
2. **Contracts 净化**：移除 `StackExchange.Redis`；`IRedisService` → `ICacheStore`/`IDistributedLock`/`IAtomicScript`；`ITranslationService` 上移；`ICurrentUser` 取代静态 `CurrentUserContext`。✔
3. **端口化**：删除泛型 `IRepository<T>` 与无消费的 `IDomainEvent`；新增按聚合的仓储端口（后续统一归位 `Application/{模块}/Ports`，Domain 只留实体/行为）；`IUnitOfWork` 保留并接入管道。✔
4. **Application 去 ORM**：删除 `FreeSql`/`FreeSql.Repository` 引用；CommandHandler 改用仓储端口；`DataPermissionExtensions` 下移。✔
5. **ReadModels**：Demo 与用户信息两个 QueryHandler 落到 `Infrastructure.ReadModels`，作为迁移样板。✔
6. **表示层归位**：`PermissionAuthorizationFilter`、`CurrentUserScopeMiddleware`、JWT 事件装配、JSON 管线（大数/日期/脱敏/翻译）迁移到 Api。✔
7. **装配修正**：移除重复注册；`TokenService` 会话写入改为 `await`（原 fire-and-forget 会导致登录后随机 401）；Redis 语义端口统一。✔
8. **测试**：新增 Application 写侧 Handler 单测（NSubstitute 替仓储）、DiSmoke 增加读侧 Handler 可解析断言、ArchTests 新规则。✔
9. **债务清零**：去 ASP.NET Core 共享框架依赖（D12）、事件消费者补齐并接入登录流程（D11）、翻译改异步（D10）、响应显式 `R<T>`（D9）、`IClientInfo` 端口（D13）。✔

## 6. 验收门禁

构建与测试（仓库当前无 .sln，按工程逐个构建）：

```powershell
cd backend
dotnet build hosts\RuoYi.Api\RuoYi.Api.csproj
dotnet build workers\RuoYi.JobWorker\RuoYi.JobWorker.csproj
dotnet build gateways\RuoYi.Gateway\RuoYi.Gateway.csproj

dotnet test tests\RuoYi.ArchTests                              # 14 通过
dotnet test tests\RuoYi.UnitTests                               # 19 通过
dotnet test tests\RuoYi.IntegrationTests --filter "FullyQualifiedName~DiSmokeTests|FullyQualifiedName~TranslationWalkerTests|FullyQualifiedName~JsonPipelineTests"  # 10 通过
```

本轮实施结果（2026-11-17）：`RuoYi.Net.slnx` 全量 0 error；ArchTests 14、UnitTests 19、离线 Integration 用例 10 全通过。
运行期冒烟：Api 启动后 `/health` 200；`/openapi/v1.json` 正常生成且分页接口响应 schema 为
`ROfPageResultOfTestDemoVo`（证明显式 `R<T>` 与文档一致）。读侧 Handler 位于 Infrastructure 已被 Mediator
源生成器发现（DiSmoke 断言可解析）。

架构规则（`RuoYi.ArchTests`，任一失败即阻断合并）：

- 契约层不得依赖 `StackExchange.Redis`、`FreeSql`、`Microsoft.AspNetCore.*`；
- 应用层不得依赖 `FreeSql`、`StackExchange.Redis`、`Microsoft.AspNetCore.*`、`RuoYi.Infrastructure`；
- 应用层类型签名中不得出现 `IFreeSql`、`ISelect<>`、`IBaseRepository<>`；
- 应用层不得包含 `IQueryHandler<,>` 实现类；
- 领域层不得依赖 ORM / ASP.NET Core / 任何上层；
- 基础设施层不得依赖 `Microsoft.AspNetCore.Mvc.*`、`Microsoft.AspNetCore.Builder`、`Microsoft.AspNetCore.Http`；
- 共享内核不得依赖任何 `RuoYi.*` 业务命名空间；
- 控制器不得依赖 `FreeSql` / `RuoYi.Infrastructure`；
- 控制器动作必须显式返回 `R<T>`（`Task<R<T>>`/`ValueTask<R<T>>`）。

可选（下一阶段）：`Verify` OpenAPI 快照对比。`ValidateOnBuild`/`ValidateScopes` 常开已转正：
Api 与 JobWorker 宿主均启用（见 transaction-refactor-plan §4.1）。

## 7. 与总迁移方案的差异（修订记录）

| 原方案条目 | 修订后 |
|---|---|
| §3.1 `RuoYi.Application` 含 Query/Handler | Application **只保留 Command + Query 定义**；QueryHandler 移入 `RuoYi.Infrastructure/ReadModels` |
| §3.1 `RuoYi.Api.Contracts` 对应 ruoyi-api | 明确为"纯契约层"：零第三方基础设施包，只放端口/DTO/模型/事件 |
| §3.2 CQRS 务实原则"查询侧 ISelect→DTO 直出" | 保留该原则，但直出代码位于 Infrastructure.ReadModels（不在 Application） |
| §3.4 过滤器/中间件归属 | 全部归 Api；Infrastructure 仅保留后端适配（认证机制、AOP、转换器实现） |
| §3.2 事务"Command Handler 内 FreeSql UnitOfWork" | 改为 `TransactionPipelineBehavior` + `IUnitOfWork` 端口，Handler 不感知事务 |

## 8. FreeSql 事务的实现约束（重要技术备忘）

事务机制以 `transaction-refactor-plan.md`（v1.1，已执行）为准：`TransactionPipelineBehavior` 经 `IUnitOfWork` 端口
对 `ITransactionalCommand` 开启事务；`FreeSqlUnitOfWork` 委托 Scoped `UnitOfWorkManager`（深度计数 Required，
根提交后派发领域事件）；仓储/读侧统一注入 Scoped `IFreeSql`（= `UnitOfWorkManager.Orm` 代理），
按调用时解析当前事务自动附加，async 续体切线程安全。

硬约束（ArchTests `TransactionArchitectureTests` 强制）：

- 禁止 `IAdo.Transaction(Action)` 包裹异步代码：FreeSql 线程本地事务在 async 续体切换线程后会丢失。
- 持久化代码不得出现 `IDbTransaction`；`FreeSql.DbContext` 的 DbContext/官方仓储基类不得渗入业务代码。
- keyed 原始 `IFreeSql`（`FreeSqlConfigurator.FreeSqlRawKey`）构造注入仅限白名单（TranslationService）。
- 事务内的所有仓储调用必须来自同一 Scoped 作用域；跨作用域共享工作单元属未定义行为。
- CAP Outbox 接入时，Outbox 写入走同一 Scoped `IFreeSql` 即可获得同库同事务语义。

## 9. 债务清零记录（2026-11-17）

| 原债务 | 处理方式 | 验证 |
|---|---|---|
| Infrastructure 依赖 ASP.NET Core 共享框架 | 移除 `FrameworkReference`，Identity 基元改 `Microsoft.Extensions.Identity.Core`，JWT 用 `System.IdentityModel.Tokens.Jwt` | 工程可编译；`DependencyTests` 禁止 MVC/Builder/Http 依赖 |
| 事件无消费者（MSG0005） | `Notifications` 下补齐 3 个 Handler；登录策略成功/失败发布 `LoginInfoEvent`（异常兜底）；`ProcessEvent` 过渡期记日志 | 构建无 MSG0005；登录日志落 `sys_login_info` |
| 翻译在序列化回调中同步等待 | 新增 `TranslationResultFilter` + `TranslationWalker`，写出前 await 回填；删除 `TranslationEnricher`/`TranslationScope` | `TranslationWalkerTests` 覆盖单对象/分页 R 包装/空值/匿名对象 |
| 隐式 `R<T>` 包装与 OpenAPI 不一致 | 控制器显式返回 `R<T>`，删除 `ResultWrapperFilter` | `DependencyTests.控制器动作必须显式返回R包装` |

无遗留阻断项；后续模块迁移按第 3 节模板施工。

## 10. 风险与回退

| 风险 | 缓解 |
|---|---|
| Mediator 源生成器是否发现引用程序集中的 Handler（Infrastructure 位于引用程序集） | 已实证：当前生成代码已包含 `RuoYi.Application` 内的 Handler；DiSmoke 新增读侧 Handler 解析断言持续守护 |
| 读侧下沉后 Controller 同时引用 Application/Contracts/Infrastructure | Controller 只使用 Query/Command 与 DTO；读写实现的程序集归属对 Api 透明 |
| 大量文件移动导致评审噪声 | 本次一次性完成；后续模块按第 3 节模板新增文件，不再移动 |
| FreeSql 事务语义与源端 Spring `@Transactional` 差异 | PoC 阶段写命令多为单语句；多语句场景走 `IUnitOfWork`，并由集成测试覆盖回滚 |

## 11. 持久化边界与拆分就绪（2026-11-17）

> 修订（2026-11-18）：实体映射改**贡献点扫描**——核心系统保留 partial 块，模块在自身程序集实现
> `IEntityMappingContributor`；`ConfigureEntityMappings(fsql, params Assembly[] moduleAssemblies)`
> 先核心块、再模块贡献者、最后统一 Validate 自检（细则见 module-refactor-plan §3 D6）。

当前保持单 `RuoYi.Infrastructure`，但把 `Persistence/` 当作"预备项目"治理，不做提前拆分：

- **边界**：`Persistence/*` 只能依赖 Domain/Contracts/SharedKernel/FreeSql，不得依赖 `Identity`、`Notifications`、
  `Serialization`、`ReadModels`、ASP.NET Core（ArchTests `持久化层不得依赖身份通知与序列化` 强制）。
- **当前用户**：环境值 `CurrentUserAmbient` 收口到 Contracts（认证管道写、中间件清、审计 AOP 读），
  Persistence 不再引用 `Identity.CurrentUserAccessor`。
- **实体映射**：显式声明（`Persistence/EntityMappings/EntityMappings.{模块}.cs`），逐列写明表名/列名/可空/长度/位置，
  主键与复合主键显式标注、雪花主键 `IsIdentity(false)`、计算属性 `IsIgnore`；不再使用 `UseNameConvert` 隐式命名与
  "首个 *Id 即主键"的推断。`ConfigureEntityMappings()` 配置后立即自检（表名/列名/主键/列数），ArchTests 交叉校验
  "所有领域实体已配置映射 + 列名为小写蛇形 + 忽略属性有效"。

**拆分触发条件（命中任一）**：宿主只需要存储层；出现第二种数据访问技术（读写分离/Dapper/ES 读模型）；
实体 ≥25 且 Persistence ≥2000 行；≥2 个团队并行改持久化；单工程完整构建 >30s。

**平移步骤（预计 <0.5 天）**

1. 新建 `RuoYi.Persistence`，整体迁移 `Persistence/`（Modules/Repositories/UnitOfWork/DataPermission/
   FreeSqlConfigurator/EntityMappings/SnowflakeId）；
2. 抽出 `AddRuoYiPersistence(configuration, postBuild)`：把 `AddRuoYiFreeSql`、`IUnitOfWork`、仓储注册移入；
3. `RuoYi.Infrastructure` 引用 `RuoYi.Persistence`；宿主显式调用 `AddRuoYiPersistence` + `AddRuoYiInfrastructure`；
4. 更新 Api/Worker 引用，ArchTests 改为项目级规则（禁止 Persistence 引用 Infrastructure 程序集）；
5. ReadModels 归属二选一：跟随 Persistence（继续依赖 Application 的 Query 定义）；或独立 `RuoYi.ReadModels`
   （当读侧要换成 ES/Dapper 等异构实现时选它）。

## 12. 后续模块迁移检查表（复制到每个模块的 PR）

> 修订（2026-11-18）：本检查表适用于核心程序集内的标准系统模块迁移；扩展模块检查表见
> module-refactor-plan §5（模块范式）与 §7（模块边界门禁）。

- [ ] DTO 在 `Contracts/Dtos/{Module}`，Controller 不返回 Application/Infrastructure 类型
- [ ] Command 定义与 Handler 在 `Application/{Module}`，Handler 只依赖端口
- [ ] Query 定义在 `Application/{Module}`，Handler 在 `Infrastructure/ReadModels/{Module}`
- [ ] 仓储/读模型端口在 `Application/{模块}/Ports`，实现在 Infrastructure，签名无 ORM 类型
- [ ] 新实体已在 `Persistence/EntityMappings/EntityMappings.{模块}.cs` 显式映射（ArchTests 会校验）
- [ ] 数据权限通过 `DataPermissionExtensions`（Infrastructure）在 ISelect 上应用
- [ ] 新增 ArchTests 规则未触发；新增单测覆盖权限/软删/分页
- [ ] 若新增第三方包，先判断归属层，再更新 `Directory.Packages.props`
