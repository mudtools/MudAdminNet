# 配置审计整改与配置治理加固方案

> **修订（2026-11-23）**：基础设施拆分已落地，文中"RuoYi.Infrastructure/xxx、类型位于 Infrastructure 目录"等路径为拆分前快照；现行程序集边界与类型归属以 [infrastructure-decomposition-plan.md](./infrastructure-decomposition-plan.md) 为准（Persistence.FreeSql / Caching.Redis / Documents / Identity / Ai / Platform / Infrastructure.Abstractions / 组合根）。

> 版本：**v1.1（已评审，评审结论见 §0.1）**
> 状态：评审已完成，按 §5 批次推进实施
> 来源：`appsettings.json` / `appsettings.Development.json` / `appsettings.Install.json` / `appsettings.Shared.json` / `RuoYi.JobWorker/appsettings.json` / `RuoYi.Gateway/*.json` + 全部 32 个 `*Options.cs` 的逐键消费点审计（2026-11-21）
> 前序方案：`docs/config-governance-remediation-plan.md` v2.0（第一轮：加载顺序 / 密钥治理 / 死键 / CORS 基线）。**本方案是第二轮增量**，不重复其已落地内容（`ConfigFileExtensions` 单一入口、`SecretGovernance`、`WebOptions`/`SeedsOptions`、裸读门禁）
> 参考硬约束：`backend/AGENTS.md`（分层 / CQRS / 事务 / 种子数据 / 交付门禁）、根 `AGENTS.md`（仓库无 CI，本地门禁即唯一把关）

---

## 0. 结论摘要与处置矩阵

第一轮把"配置能从哪来、密钥能不能上生产"解决了；本轮审计暴露的是**另一类问题：配置写了但没人读、两处写同一件事、两个开关互相抵消、以及"配置正确但部署形态不匹配"**。共 35 项，归并为 **11 个修复任务（T）+ 5 个能力建设（F）**。

| 级别 | 数量 | 内容 | 处置 |
| --- | --- | --- | --- |
| **P0** | 2 | 网关 `KillSwitch` 双源覆盖（C1/A13）、`FreeSql:SlaveEnabled` 缺位导致从库永不生效（A1） | T-01、T-02（批次 1） |
| **P1** | 7 | `jobLogClean` 无触发器（A3）、Demo 任务在生产执行（C5）、XSS 体积口径断层（C6）、CORS 生产态只告警（C3/B5）、`Encryption` 默认 Base64 语义（C7）、`Workflow:TimerEnabled` 语义误导（C4）、注释失真（A14/A15/C9/B2/B3/B8） | T-03 ~ T-08、T-11（批次 2） |
| **P2** | 2 + 5 | 死键清理（A2/A8/A9/A10/B4/B10）、Redis 库号双键（B1）；配置清单契约、自检规则扩容、部署形态画像、限流可配置、生效配置视图 | T-09、T-10；F-01 ~ F-05（批次 3 / 二期） |
| **不处置** | 5 | A5（Broadcast 参数，预期能力）、A6（Callback 条件生效）、C8（Message 无 Redis 已降级）、A4（Api 实例注册表无效，仅注释）、`appsettings.Install.json` 本地产物 | §8 逐条给理由 |

**一句话结论**：本轮不需要"配置中心"或"热更新框架"，需要的是**把"人审过的配置清单"变成机器可校验的契约**——35 项里有 21 项属于"键与消费方脱节"，靠人在 review 里盯必然复发，必须下沉为架构门禁（F-01/F-02）。

---

## 0.1 多维评审结论（v1.1，已回写正文）

评审方式：逐条比对当前代码现状（不是只读文档），四视角独立给结论，冲突处取"未发布可一步到位"原则裁决。**共 9 处修订**，正文对应位置已标注「评审修订」。

### 运维工程师视角

| # | 结论 | 处置 |
| --- | --- | --- |
| O-1 | **T-03「补清理日志」是重复工作**：`JobLogCleanJob.cs:36` 已经打印"已清理超期调度日志 {Count} 条（保留 {Days} 天，截止 {Cutoff}）" | 删除该子项，只保留"注册触发器 + 契约测试" |
| O-2 | **T-02/T-07 与 F-02 规则 8/9 是同一件事**：T-02 §4 要 `InfrastructureExtensions` 打 Warn，T-07 又明写"自检不新增规则"，而 F-02 表里又把两条都列了 | 统一收敛到 `ConfigConsistencyValidator` 单点实现（纯函数、双宿主共用、可单测）；删除 `InfrastructureExtensions` 的重复告警分支 |
| O-3 | T-01 验收要求 `curl 5014/demo` 落到 5000，依赖 Java 源端在 8080 运行，本地门禁不可复现 | 验收改为"启动日志打印生效值与来源"+"`/gateway/strangler` 报告 `KillSwitch=false`"，不依赖外部进程 |
| O-4 | T-06 升级 Error 后，预发误用 Development 文件会启动失败——这是期望行为，但必须给出**可操作逃生路径** | 保留方案，并在错误文案里直接给出 `Cors__AllowAnyOrigin=false` 的环境变量覆盖示例（正文已补） |
| O-5 | 方案 §0 声明"无兼容层"，T-10 却要求兼容读取连接串里的 `defaultDatabase` 并告警 | **删除兼容分支**，只保留"以 `Redis:Database` 为准"的强制赋值；不一致时启动日志打印生效库号即可 |
| O-6 | F-02 规则 10（`Xss:MaxBodyBytes < Excel:MaxImportBytes` 告警）是**永久误报**：Excel 导入走 multipart，本就不参与 XSS 清洗；即便按 T-05 调到 4MB 仍小于 10MB，自检会恒告警，运维必然学会忽略告警 | **删除该规则**；超限行为改由 `XssMiddleware` 按路径每小时采样告警揭示（T-05 第 2 条），自检只保留真实可整改的组合 |

### 系统架构师视角

| # | 结论 | 处置 |
| --- | --- | --- |
| A-1 | **T-08 是净减能力**：删掉 `Workflow:TimerEnabled` 后，运维失去"执行端到底有没有在跑"的唯一可见信号；方案把替代能力放到二期 F-05，时序错误 | **替代能力已经存在**：`GET /monitor/job/list`（`JobController.cs:23`）已返回 `IJobScheduler.GetRegisteredJobsAsync` 的结果并带 `Scheduled` 标志，AdoJobStore 集群下 Api 与 Worker 共享 JobStore 即可看到执行端注册情况。T-08 删除后无需新增端点 |
| A-2 | F-05 设计的 `GET /monitor/job/registered` 与既有 `/monitor/job/list` 功能重复 | 从 F-05 删除该端点，F-05 只保留"生效配置视图"（真正缺的那块） |
| A-3 | `WorkflowOptions` 删掉 `TimerEnabled` 后成为空类，方案说"类保留备用"——未发布项目不留空壳 | **连类带 `Configure` 一并删除**（`Workflow:Callback` 由 `WorkflowCallbackOptions` 独立绑定，不受影响） |
| A-4 | F-03（部署画像）是 C4/C10/C2 三组问题的共同根因，却排在批次 4（最后）；而它与 F-02 共用同一个 validator，拆开反而增加两次改动 | **F-03 提前到批次 3**，与 F-02 同批实施 |
| A-5 | T-04 的 `Modules:Demo:Enabled` 被推迟，理由是"改两宿主装配成本高"；但本仓库宿主的模块清单已是数组 `moduleAssemblies`，条件化只是加一个配置判断 | 裁决：**仍推迟**（Demo 属样板模块，裁掉真实收益低），但门禁必须做实（见 P-3） |

### 高级程序员视角（重复与冗余）

| # | 结论 | 处置 |
| --- | --- | --- |
| P-1 | CORS 危险组合有**三处**判断：`ConfigConsistencyValidator.cs:63`、`Program.cs:252-258` 的 LogWarning、`WebPipelineExtensions.cs:76-86` 的反射分支 | T-06 升级 Error 后，`Program.cs` 的 LogWarning 是死代码（生产起不来、开发不影响）→ **删除**，只保留 `WebPipelineExtensions` 的反射行为 |
| P-2 | `RedisCacheAdmin.cs:22` 与 `RedisService.cs:31` 各自读 `RedisOptions.Database`，`AddStackExchangeRedisCache` 走连接串库号——三处"同一件事" | T-10 新增 `RedisConnectionFactory` 统一构造 `ConfigurationOptions`，两处消费方不再各自解析连接串 |
| P-3 | 方案在 T-03 与 T-04 里各建一个"调度配置测试"，实际是同一份 JSON 的两组断言 | **合并为一个** `SchedulingConfigArchitectureTests`（解析两宿主 `Scheduling:Jobs`：cron 合法、Type 可解析、Demo 执行器交集为空），放 ArchTests 而非 Modules.Demo.Tests（避免测试项目反向依赖宿主文件位置） |
| P-4 | T-05 告警节流方案用 `ConcurrentDictionary` 静态表，且隐含 `DateTime.Now` | 用中间件实例字段 + 注入 `TimeProvider`（项目禁止 `DateTime.Now` 的 ArchTests 门禁会拦） |
| P-5 | F-04 写 `RateLimitOptions` 放 `RuoYi.Api/Pipeline`，实际 `RateLimitMiddleware` 在 `RuoYi.Api/Middleware` | 路径修正；`RateLimitOptions` 放 `RuoYi.SharedKernel/Options`（与其余 Options 一致），中间件经 `IOptionsMonitor` 读取 |

### 质量保障视角

| # | 结论 | 处置 |
| --- | --- | --- |
| Q-1 | 现有 `ConfigConsistencyValidatorTests` 的 CORS 用例断言 `Warning`，T-06 改为 Error 后必须同步改，否则门禁红 | 已在附录 C 标注"改 1 例" |
| Q-2 | T-08 删除 DTO 字段会改变 OpenAPI schema（基线里确有 `"timerEnabled": "boolean"`） | 必须同批 `./tools/contract-gate.ps1 -UpdateBaseline` 并审查 diff，附录 C 已补 |
| Q-3 | F-01 manifest 约 120 条手工维护必然腐烂；方案只说"1.5 人天"，没有生成手段 | 落地方式改为：**从现有配置文件自动扫描生成初稿 → 人工确认收益归属**，门禁只校验"配置文件叶子 ⊆ manifest"，不要求人肉抄写 |
| Q-4 | 缺少"配置键删除后前端/契约是否残留"的校验清单 | 附录 C 增补：T-08 前端 `EventWaitItem.timerEnabled` 删除后必须跑 `pnpm typecheck` + `pnpm lint` |
| Q-5 | `InstallSeedData.cs:355` 的 B4 处置是"值改空串 + 前端置灰"，理由是"保留行避免既有库主键漂移"——但本项目未发布，不存在既有库 | **直接删除该种子行**（连同 `CacheAdminTests` 里对该 key 的断言改用其它 key），避免为不存在的迁移成本留一条"已废弃仍可编辑"的脏数据 |

### 评审总判定

**方案整体成立，无需推翻。** 11 个 T + 5 个 F 的问题陈述经代码核验全部属实（无虚构问题）；9 处修订集中在"重复实现""时序倒置""为不存在的兼容负担付费"三类，均已回写。修订后批次为：

| 批次 | 任务 |
| --- | --- |
| 1（P0） | T-01、T-02 |
| 2（P1） | T-03、T-04、T-05、T-06、T-07、T-08、T-11 |
| 3（P2 + 能力） | T-09、T-10、F-02、F-03、F-04 |
| 4（能力） | F-01 |
| 二期 | F-05（仅生效配置视图）、`Modules:Demo:Enabled` |

---

## 1. 架构现状能力盘点（先看能复用什么，避免重造）

| 能力 | 落点 | 可复用性 |
| --- | --- | --- |
| 配置加载单一入口（共享 → 宿主 → 环境 → 安装） | `Infrastructure/Configuration/ConfigFileExtensions.cs:27-55` | ✅ 两宿主已同构，本轮不动 |
| 安装期写配置（递归合并，保留运维手工键） | `Install/InstallConfigWriter.cs:31-76` | ✅ 作为 T-02/T-10 的改动载体 |
| 密钥治理启动守卫（结构 + 示例值，分级） | `Infrastructure/Security/SecretGovernance.cs` | ✅ 本轮只新增规则，不另建守卫 |
| 跨键一致性启动自检（7 条规则，Warning/Error 分级） | `Infrastructure/Configuration/ConfigConsistencyValidator.cs:28-104` | ✅ **主战场**：F-02 在其上扩容 |
| 配置消费架构门禁（禁裸读 + 共享节唯一） | `tests/RuoYi.ArchTests/ConfigConsumptionArchitectureTests.cs` | ⚠️ 只覆盖 3 类白名单 + `Outbox`/`Display`，**未覆盖 `Scheduling`/`Logging`，也无"键→消费方"方向的校验** → F-01 扩展 |
| 调度语义（ManageOnly / AdoJobStore / 广播 / 实例注册表） | `Infrastructure/Scheduling/SchedulingExtensions.cs`、`JobSchedulerBootstrap.cs` | ✅ 已具备，问题在"用法"而非"能力" |
| 权限制约门禁（匿名端点不得带权限特性） | `tests/RuoYi.ArchTests/AuthorizationArchitectureTests.cs` | ✅ F-05 新增端点需过此门禁 |

### 1.1 四个能力缺口（本方案要补的）

- **G1 无"配置文件键 → 消费方"的反向校验**：`ConfigConsumptionArchitectureTests` 只拦"代码裸读"，拦不住"配置文件里抄了一整段没人读的键"（A2/A5/A6/A8 全部由此逃逸）。
- **G2 启动自检规则面太窄**：现有 7 条集中在验证码/令牌/CORS/推送/调度/时区，**没有一条覆盖"从库未启用""加密算法非加密""两开关互相压制"**（A1/C7/B9）。
- **G3 无部署形态画像**：`ManageOnly`、`UseAdoStore`、`Broadcast:Transport`、`InstanceRegistry` 四个键必须**同时**正确才支持多实例，但系统不知道当前是"单宿主/单实例/集群"，无法校验（C4/C10/C2）。
- **G4 无"这个值从哪来"的可观测性**：运维无法回答"生效值是默认值还是 Install.json 覆盖的"（本次审计中 A1/C1 的误判根源）。

---

## 2. Bug 修复任务（T-01 ~ T-11）

> 每个任务给出：现象 → 证据 → 方案 → 改动点 → 验收。**所有改动遵循"未发布项目不保留兼容层"原则**（与第一轮方案 §0 M9 一致）。

### T-01【P0】网关 `KillSwitch` 双源覆盖，主配置恒不生效

**现象**：`gateways/RuoYi.Gateway/appsettings.json:14` 写 `KillSwitch: false`，但同目录 `strangler.override.json:4` 写 `KillSwitch: true` 且随仓库提交；`StranglerRouter.cs:24-38` 把覆盖文件 `AddJsonFile(reloadOnChange:true)` 叠在主配置之上 → **网关默认全量回切 Java**，`.NET 分流` 不可用；运维改主配置会被覆盖文件与热更新双重抹掉。

**方案**（决策 D-6）：**仓库不再携带生效状态的 override 文件**。
1. `strangler.override.json` 改名 `strangler.override.sample.json`（内容 `KillSwitch: false` + 现有模块表），仓库内无 `strangler.override.json`。
2. `Strangler:OverrideFile` 在 `appsettings.json` 中保持 `"strangler.override.json"`（键不变），部署侧按需放入该文件；文件不存在时不加载（`StranglerRouter.cs:34` 已是 `File.Exists` 判断，无需改代码）。
3. 网关启动日志**显式打印生效值与来源**：`KillSwitch={v}（来源：{override 文件路径 | appsettings.json}）`，让运维一眼确认。
4. 新增门禁 `tests/RuoYi.ArchTests/StranglerConfigArchitectureTests.cs`：断言仓库内不存在 `KillSwitch` 为 `true` 的 `strangler*.json`（含金丝雀自证：构造临时内容必须命中判据）。
5. 根 `AGENTS.md` 的"网关"节同步改为"仓库默认 `KillSwitch=false`；回切演练时部署侧放置 override 文件"。

**改动点**：`backend/gateways/RuoYi.Gateway/{strangler.override.json → .sample.json}`、`Extensions/StranglerRouter.cs`（启动日志）、新增 ArchTest、`AGENTS.md`。

**验收**：`dotnet test tests/RuoYi.ArchTests` 通过；`dotnet run --project gateways/RuoYi.Gateway` 日志首行含 `KillSwitch=false（来源：appsettings.json）`；`curl 5014/demo/...` 落到 5000。

---

### T-02【P0】`FreeSql:SlaveEnabled` 缺位，从库连接串写了也永不生效

**现象**：`FreeSqlConfigurator.cs:53` 要求 `options.SlaveEnabled && SlaveConnectionString 非空` 才建从库实例；安装向导只写 `slaveConnectionString: null`（`InstallService.Seeding.cs:326`），从不写 `slaveEnabled`；`appsettings.json` 里连 `FreeSql` 节模板都没有。→ 运维按常规只填从库连接串，读写分离**静默不生效**，读流量继续压主库。

**方案**（决策 D-1：保留显式开关，消除静默）：
1. `appsettings.json` 新增 `FreeSql` 节模板（**只放键名与注释，值留空**；因 `appsettings.Install.json` 在其后加载、优先级更高，空值不会覆盖安装值）：
   ```jsonc
   "FreeSql": {
     // provider / connectionString 由安装向导写入 appsettings.Install.json 或环境变量 FreeSql__* 注入
     // 读写分离（可选）：填 SlaveConnectionString 后必须同时置 SlaveEnabled=true，否则从库不生效
     "SlaveConnectionString": "",
     "SlaveEnabled": false
   }
   ```
2. `ConfigConsistencyValidator` 新增规则（Warning 级，见 F-02 清单第 8 条）：`SlaveConnectionString 非空 && !SlaveEnabled` → "已配置从库但未启用（FreeSql:SlaveEnabled=false），读流量仍走主库"；反向 `SlaveEnabled=true && 从库为空` 同样告警。
3. `InstallService.Seeding.WriteConfigFileAsync:322-328` 增加显式 `["slaveEnabled"] = false`，让向导产物自带该键（运维改一处即可）。
4. ~~`InfrastructureExtensions` 启动日志 Warn~~「评审修订 O-2」：与自检规则 8 重复，**不新增**；由 `ConfigConsistencyValidator` 单点承担（纯函数、双宿主共用、可单测）。

**改动点**：`RuoYi.Api/appsettings.json`、`ConfigConsistencyValidator.cs`、`InstallService.Seeding.cs`、`InfrastructureExtensions.cs:69-76`。

**验收**：`ConfigConsistencyValidatorTests` 新增 2 例（正/反向）；注入从库连接串但不置开关时，启动日志出现告警且 `ReadOnlyDatabase` 与主库同实例（现有行为）；置 `SlaveEnabled=true` 后从库实例被创建（可用 `FreeSqlConfigurator` 单测断言）。

---

### T-03【P1】`jobLogClean` 无触发器，`Scheduling:JobLogRetentionDays` 长期不生效

**现象**：`JobLogCleanJob.cs:16-19` 注释即"由部署侧按需挂 Cron（`Type=jobLogClean`）"，但两宿主 `Scheduling:Jobs` 都没有该任务 → `sys_job_log` 只增不减（Demo 任务每 60s 一条，量级约 1440 行/天）。

**方案**：`workers/RuoYi.JobWorker/appsettings.json` 增加第三条任务注册：
```jsonc
{
  "Name": "job-log-clean",
  "Type": "jobLogClean",           // 对齐 [JobExecutor("jobLogClean")]，Group 必须为 ruoyi
  "Cron": "0 30 3 * * ?",          // 每日 03:30，时区取 Display:TimeZone（Asia/Shanghai）
  "Group": "ruoyi"
}
```
配套：
- 新增 `tests/RuoYi.ArchTests/SchedulingConfigArchitectureTests.cs`「评审修订 P-3」：解析 `workers/RuoYi.JobWorker/appsettings.json` 与 Api 宿主配置，断言 `Jobs` 非空、每项 `Type` 能在 `[JobExecutor]` 反射集合中解析、`Cron` 通过 `Quartz.CronExpression.IsValidExpression`，并合并 T-04 的"Demo 执行器不得出现在默认清单"交集断言（一个测试类覆盖两条任务，避免重复解析）。
- ~~`JobLogCleanJob` 成功路径补日志~~「评审修订 O-1」：`JobLogCleanJob.cs:36` **已存在**"已清理超期调度日志 {Count} 条"，无需改动。

**验收**：启动 JobWorker 后 `GetRegisteredJobsAsync` 含 `job-log-clean`；把某条 `sys_job_log` 的 `start_time` 改到 31 天前，手动触发后该行被删。

---

### T-04【P1】Demo 演示任务在生产执行端长期运行

**现象**：`workers/RuoYi.JobWorker/appsettings.json:38-43` 的 `demo-job` 指向 `testJobExecutor`（Demo 模块），而 Demo 模块在两宿主无条件装配（`RuoYi.Api/Program.cs:115-116`、`RuoYi.JobWorker/Program.cs:65-67`）→ 生产每 60s 执行一次演示任务并写一条调度日志。

**方案**（三步，先止血后防回归）：
1. **立即**：从 JobWorker `Scheduling:Jobs` 移除 `demo-job`。Demo 执行器仍会在 `JobSchedulerBootstrap:73-92` 以 durable job 注册（可手动触发），演示能力不丢。
2. **防回归门禁**：合并进 T-03 的 `tests/RuoYi.ArchTests/SchedulingConfigArchitectureTests.cs`「评审修订 P-3」——断言 Demo 程序集 `[JobExecutor]` 名称集合与两宿主 `Scheduling:Jobs[].Type` **交集为空**（消息："Demo 演示任务不得出现在宿主默认调度清单"）。含金丝雀自证。
3. **中长期**（可选，列入 F-03 之后）：`Modules:Demo:Enabled`（默认 false）宿主开关，装配时 `AddRuoYiDemoModule()` 与 `AddApplicationPart` 同步条件化，实现"模块可裁剪"从人工清单升级为配置。

**验收**：JobWorker 启动日志不再出现"已注册任务 demo-job"；新建的 ArchTest 在 `Type` 改回 `testJobExecutor` 时变红。

---

### T-05【P1】XSS 清洗上限与上传上限之间 20MB 断层

**现象**：`XssMiddleware.cs:138-142、166-178` 对 `ContentLength > Xss:MaxBodyBytes`（1MB）或分块读超限的请求**直接跳过清洗，不报错不记录**；而宿主请求体上限由 `Oss:MaxFileSize`（20MB）+1MB 决定（`RuoYi.Api/Program.cs:141-148`）→ **1–21MB 区间的 JSON/表单完全无 XSS 防护**（富文本、工作流 JSON、批量算法配置正落此区间）。

**方案**（决策 D-3，三档取舍见 §4）：
1. `Xss:MaxBodyBytes` 由 `1048576` 调整为 `4194304`（4MB），覆盖业务真实 JSON 峰值；注释写明"语义是清洗上限，不是请求上限"。
2. `XssMiddleware` "超限跳过"分支由 Debug 提升为 **Warning 且按路径每小时采样一条**（实例字段 `ConcurrentDictionary<string,long>` + 注入 `TimeProvider` 取时，禁止 `DateTime.Now`）「评审修订 P-4」。
3. ~~`ConfigConsistencyValidator` 新增（Warning）：`Xss:Enabled && MaxBodyBytes < Excel:MaxImportBytes`~~「评审修订 O-6」：**删除**——导入走 multipart 本就不清洗，该比较在默认配置下恒告警（运维会学会忽略告警）；超限风险改由第 2 条的运行时采样告警揭示。
4. 文档：`docs/config-audit-remediation-plan.md` §7 风险表 + appsettings 注释登记"multipart 上传不参与清洗（设计如此，`[SkipXss]` 之外的豁免点只有 `/resource/oss/download`）"。

**改动点**：`RuoYi.Api/appsettings.json:42`、`RuoYi.Api/Middleware/XssMiddleware.cs:136-178`、`ConfigConsistencyValidator.cs`。

**验收**：`XssMiddlewareTests`（`WebPipelineTests` 内）新增 1 例（超限报文原样透传，证明"跳过"是显式而非静默）；`XssMiddleware` 增加按路径采样告警。

---

### T-06【P1】生产环境 CORS 危险组合只告警不拦截

**现象**：`WebPipelineExtensions.cs:76-90` 在 `AllowAnyOrigin && AllowCredentials` 时走 `SetIsOriginAllowed(_ => true)`（等价反射任意 Origin + 携带凭证）；`ConfigConsistencyValidator.cs:63-68` 对非 Development 只给 **Warning**。`appsettings.Development.json:15-18` 正是该组合 → 把 Development 文件带到预发/生产，安全基线静默失效且**启动成功**。

**方案**（决策 D-4）：
1. 自检第 3 条由 Warning 升级为 **Error**（非 Development）：`Cors:AllowAnyOrigin=true && AllowCredentials=true` → 拒绝启动，提示"生产请配置 AllowedOrigins 白名单并置 AllowCredentials=false；应急可用环境变量 Cors__AllowAnyOrigin=false 覆盖"。
2. 保留 `WebPipelineExtensions` 的反射分支（Development 依赖它联调直连前端）。
   「评审修订 P-1」：同步**删除** `RuoYi.Api/Program.cs:252-258` 的重复 LogWarning（升级 Error 后该分支在生产已不可达，开发环境该组合是预期行为）。
3. `appsettings.json:22` 注释补一句"`AllowAnyOrigin=true` 时 `AllowedOrigins` 被**忽略**（不是失效）；生产禁止与 `AllowCredentials` 同时为 true（启动拒绝）"。
4. `appsettings.Development.json` 注释补"本文件仅限本地；预发/生产误用会启动失败（预期行为）"。

**验收**：`ConfigConsistencyValidatorTests` 现有 CORS 用例改为断言 `Error`，新增 `Development` 不放行转换的对照用例；`ASPNETCORE_ENVIRONMENT=Staging` + 组合配置启动 → 进程退出并打印中文原因。

---

### T-07【P1】`Encryption:Enabled=true` 时默认算法是 Base64（编码而非加密）

**现象**：`EncryptionOptions.cs:15` 默认 `Algorithm = Base64`；`EncryptorManager.cs:92` 走 `Base64Encryptor`（`Convert.ToBase64String`，`Base64Encryptor.cs:12-16`）；`Validate()` 对 Base64 不要求任何密钥。运维打开 `Encryption:Enabled` 后**以为字段已加密，实际只做了编码**。风险叠加：`SecretGovernance.cs:122-126` 只在启用时校验示例口令，Base64 场景永远不触发。

**方案**（**不修改默认值**，决策 D-7：源端默认即 BASE64，改默认会导致"`Enabled=true` 且无密钥 → 启动崩"，重演第一轮 M5 的"改对开关反而起不来"）：
1. `appsettings.json:131-138` 注释按上述语义改写（写明 BASE64 仅编码）。
2. ~~`InfrastructureExtensions` 打 LogWarning~~「评审修订 O-2」：改为 **只由 `ConfigConsistencyValidator` 承担**（F-02 规则 9），`InfrastructureExtensions` 不加日志；理由同 T-02（双宿主共用、纯函数可单测、避免两处实现漂移）。
3. `EncryptionOptionsTests` 新增 2 例（Base64 不要求密钥、AES 缺密钥抛 `InvalidOperationException`）。

**验收**：`ConfigConsistencyValidatorTests` 新增 2 例（Base64 告警 / AES 不误报）；`Encryption:Enabled=true` + 默认算法启动，控制台出现 `[配置自检]` 告警行。

---

### T-08【P1】`Workflow:TimerEnabled` 制造"定时扫描已开启"的假绿灯

**现象**：`WorkflowOptions.TimerEnabled` 只在 `FlowEventQueryHandlers.cs:137` 被读，用于给 `FlowEventWaitVo.TimerEnabled` 打标（`FlowEventDtos.cs:82`），**不影响任何扫描行为**；实际扫描由 JobWorker 的 `Scheduling:Jobs → workflowEventTimer` 决定（`JobSchedulerBootstrap`）。单宿主（只起 Api）部署时 TIMER_CATCH 永不推进，而页面/接口仍报"定时扫描已开启"。前端仅 `api/workflow/eventWait/index.ts:49` 有该类型字段，**无任何视图消费**。

**方案**（决策 D-4 分项：删除，不给假信号）：
1. **连类删除** `RuoYi.SharedKernel/Options/WorkflowOptions.cs`（含 `SectionName`）与 `InfrastructureExtensions.cs:142` 的 `Configure<WorkflowOptions>`「评审修订 A-3」——删掉 `TimerEnabled` 后该类为空，未发布项目不留空壳；`Workflow:Callback` 由 `WorkflowCallbackOptions` 独立绑定，不受影响。
2. 删除 `FlowEventWaitReader.TimerEnabled(...)`（`FlowEventQueryHandlers.cs:137`）及两处调用（`:194`、`:266`）、`FlowEventWaitVo.TimerEnabled`（`FlowEventDtos.cs:82`）、`FlowEventWaitReader.FillAsync` 的 `timerEnabled` 形参。
3. 前端删除 `EventWaitItem.timerEnabled`。
4. 测试调整：`tests/RuoYi.Modules.Workflow.Tests/FlowEngineSqliteTests.cs:1173` 的 `Assert.True(row.TimerEnabled)` 删除，改为断言"到点等待行被 Worker 扫描函数推进"（已有语义测试支撑）。
5. 真正有用的替代能力**已存在**「评审修订 A-1」：`GET /monitor/job/list`（`RuoYi.Api/Controllers/Monitor/JobController.cs:23`）返回全部执行器及 `Scheduled`（是否已注册进共享 JobStore），AdoJobStore 集群下即等价"执行端是否在跑"。**无需新增端点**。

**改动点**：SharedKernel Options、Workflow 模块 ReadModels/Dtos、前端类型、Workflow 测试、`InfrastructureExtensions.cs:142`（若类保留则不动）。

**验收**：`dotnet test tests/RuoYi.Modules.Workflow.Tests`；后端全量 `dotnet build` 0 错误；`pnpm typecheck` 通过。

---

### T-09【P2】死键与废弃项清理（Sms / Captcha / DB 参数）

| 子项 | 现象 | 处置 |
| --- | --- | --- |
| A2/B10 `Sms:Provider` | `SmsSenderRouter.cs:32-34`：`config is null` 时直接 logging，`config != null` 时用配置内 `Provider` → 根级值无可达路径 | 删除 `SmsOptions.Provider` 属性与 JSON 键；`SmsSenderRouter` 改为 `var provider = config?.Provider;`，`config is null` 先回落 logging（逻辑等价、意图显式）。新增 `SmsSenderRouterTests` 2 例（Enabled=false → logging；Enabled=true 无可用配置 → logging） |
| A8 `Captcha:CharLength` | `CaptchaGenerator.cs:30/49` 仅 `Type != "math"` 生效 | 属性注释补"仅 `Type != math` 生效"；`ConfigConsistencyValidator.cs:44-48` 的 `charLength` 校验改为仅在 `Type != math` 时执行（当前对 math 也校验，属误导） |
| A9/A10 `Sms:Configs.aliyun` 占位值 | `SignName="若依科技"`、`TemplateCode="SMS_000000"` 在 `Enabled=false` 下无消费 | 保留结构作为模板，键前加 `// 示例值，请替换为控制台已审核的签名/模板`；`TemplateCode` 置空字符串（避免看起来已配好） |
| B4 `sys.account.captchaEnabled` | `InstallSeedData.cs:354-356` 已标"已废弃…不生效"，但种子值仍为 `false`（与生效值 `Auth:CaptchaEnabled=true` 相反），管理端"系统参数"页仍可编辑 | 「评审修订 Q-5」**直接删除该种子行**（本项目未发布，不存在既有库主键漂移，无需为此留"已废弃"脏行）；`CacheAdminTests.cs:175` 改用 `sys.account.registerUser` 断言；前端无该 key 消费（登录页开关走 `/auth/code` 的 `captchaEnabled` 字段）。无需前端置灰 |

**验收**：`dotnet test tests/RuoYi.UnitTests`（Sms/Captcha 相关）；管理端系统参数页该行不可编辑。

---

### T-10【P2】Redis 库号双键表达（`Redis:Database` vs 连接串 `defaultDatabase`）

**现象**：`RedisService.cs:31`、`RedisCacheAdmin.cs:16` 用 `Redis:Database`；`RuoYi.Api/Program.cs:183-186` 的 `AddStackExchangeRedisCache` 未设 `DatabaseNumber` → 走连接串 `defaultDatabase`（`appsettings.Install.json:9`）。两处一致全靠向导同批写（`InstallService.Seeding.cs:332` 与 `:355`）；运维手工只改一处 → **HybridCache L2 与业务缓存/锁分居不同库**，无告警。

**方案**（决策 D-2：单键生效）：
1. 抽出纯函数 `RedisConnectionFactory.Build(RedisOptions)`（Infrastructure/Caching）：`ConfigurationOptions.Parse(options.Configuration)` 后**强制** `DefaultDatabase = options.Database`。
2. `InfrastructureExtensions.cs:83-96` 改用该函数 + `ConnectionMultiplexer.Connect(ConfigurationOptions)`。
3. `RuoYi.Api/Program.cs:184-186` 的 `RedisCacheOptions` 显式 `DatabaseNumber = options.Database`。
4. 向导 `BuildRedisConfiguration`（`InstallService.Seeding.cs:345-358`）**移除** `,defaultDatabase=` 段落（库号只经 `database` 键表达）。
5. ~~兼容读取连接串 `defaultDatabase` 并告警~~「评审修订 O-5」：删除兼容分支（未发布、无存量部署），仅保留"启动日志打印生效库号"用于排障。

> **实施说明（落地时核验）**：HybridCache 的 L2 直接复用基础设施的单一 `IConnectionMultiplexer`。
> 当前 `Microsoft.Extensions.Caching.StackExchangeRedis` 的 `RedisCache` 在提供 `ConnectionMultiplexerFactory` 时
> 调用**无参** `GetDatabase()`（取 multiplexer 的 `DefaultDatabase`），并不读取 `RedisCacheOptions.DatabaseNumber`；
> 因此落地方式为"共享 multiplexer"，库号仍只由 `RedisConnectionFactory` 写入，显式 `DatabaseNumber` 会成为无效配置。

**改动点**：新增 `RedisConnectionFactory`、`InfrastructureExtensions.cs`、`RuoYi.Api/Program.cs`、`InstallService.Seeding.cs`。

**验收**：新增 `RedisConnectionFactoryTests`（`database=3` 且连接串带 `defaultDatabase=0` → 解析结果 `DefaultDatabase==3`）；`InstallConfigWriterTests` 断言向导产物不含 `defaultDatabase`；离线 `DiSmokeTests` 不连库通过。

---

### T-11【P2】注释失真与同值多源收敛

| 子项 | 现象 | 处置 |
| --- | --- | --- |
| A14 `Serilog` 空转 | `RuoYi.Api/Program.cs:67-78`、`JobWorker/Program.cs:25-34` 调 `.ReadFrom.Configuration(...)`，但**任何 appsettings 都无 `Serilog` 节** → sink/保留期不可配，级别实际来自 `Logging:LogLevel`（经 MEL） | 删除 `.ReadFrom.Configuration(...)` 两处调用，注释写明"日志 sink 与保留期由代码固定；级别由 `Logging:LogLevel` 控制"。若确需可配，则新增 `Serilog` 节模板（二选一，推荐前者，少一个"看起来能配"的入口） |
| C9 ApiDecrypt 注释与事实冲突 | `appsettings.json:139-141` 称"1024 位开发密钥对已从仓库移除"，但 `appsettings.Development.json:26-27` 仍有（且 `SecretGovernance.cs:111-118` 依赖"非 Dev 出现短私钥即拒绝"） | 注释改为"基线不含密钥；**Development 携带开发专用 1024 位密钥对，与 `frontend/admin/.env.development` 配对**；生产由 `ApiDecrypt__PrivateKey/PublicKey` 注入 2048 位" |
| A15 `Oss:MaxFileSize=0` 语义 | `Program.cs:141-148` 仅 `>0` 时改 Kestrel 上限，否则回落宿主默认 30MB | 注释改为"0 = 跳过业务校验，但宿主仍受 Kestrel 默认 30MB 限制（如需更大请显式配置正数）" |
| B2 令牌有效期三处同值 | `TokenConstants.cs:47-50` → `AuthOptions.cs:17-20` → `appsettings.json:117-118`（2592000/5184000 完全相等） | 删除 `appsettings.json` 两个键，注释指向"默认值来自 `AuthOptions`→`TokenConstants`，需要调整时用环境变量 `Auth__AccessTokenExpiresSeconds`" |
| B3 `DefaultClientId` 双源 | `InstallSeedData.cs:376` 常量 + `Auth:DefaultClientId` 配置 + `InstallService.Seeding.cs:173-175` fallback | **只删除 `appsettings.json` 的该键**（属性保留：`PasswordAuthStrategy.cs:76` 等 5 个登录策略以它为"请求未传 clientid"的运行期兜底，默认值已等于种子常量）；若保留键，注释必须写"仅安装期种子与未传 clientid 兜底，非可随意调整的运行期参数" |
| B8 `Observability:ServiceName` 双源 | `RuoYi.Api/Program.cs:151` 传 `"ruoyi-api"`，`appsettings.json:180` 再写一遍 | 保留（宿主差异键本来就该显式），注释改为"与 `Program.cs` 传入一致；两者不同时以配置为准" |

**验收**：`dotnet build` 0 错误；启动日志无变化（除删除的 Serilog 空转）；`ConfigConsumptionArchitectureTests` 全绿（若删除 `Jwt`/`Auth` 键，需确认无裸读引用）。

---

## 3. 功能完善 / 能力建设（F-01 ~ F-05）

### F-01 配置清单契约（manifest）+ 双向门禁

**目标**：让"配置文件里的每个键都有人读"成为**机器可校验的事实**，而不是 review 时的注意力。

**产物**：
1. `backend/config.manifest.json`（机读，门禁输入）：
   ```jsonc
   {
     "version": 1,
     "entries": [
       {
         "path": "Oss:MaxFileSize",          // 完整键路径
         "section": "Oss",
         "owner": "api|shared|install|host-差异",  // 归属
         "consumer": ["src/RuoYi.Application/System/SysOssCommands.cs", "hosts/RuoYi.Api/Program.cs"],
         "effect": "always|conditional",     // 条件生效须写 condition
         "condition": "仅上传用例与宿主请求体上限；<=0 时退化为宿主默认",
         "opsEditable": true,
         "notes": "与 Excel:MaxImportBytes 语义分离"
       }
     ]
   }
   ```
2. `docs/config-manifest.md`（人读，从 JSON 生成或同源维护）：按节分组，标注「保留 / 收敛（值删、注释留）/ 计划删除 / 缺失待补」——本轮审计第 4 节"取默认即可"的清单直接落成此表的 `opsEditable=false` 列。
3. 门禁 `tests/RuoYi.ArchTests/ConfigManifestArchitectureTests.cs`（三条 + 金丝雀）：
   - **G-1 键存在性**：`RuoYi.Api/appsettings.json`、`appsettings.Shared.json`、`JobWorker/appsettings.json`、`Gateway/appsettings.json` 的所有叶子路径 ⊆ manifest.path ∪ 框架白名单（`Logging`、`Urls`、`AllowedHosts`、`ConnectionStrings`、`Serilog`）。
   - **G-2 反向覆盖（实施调整）**：manifest 登记的键必须真实存在于对应文件（防"清单已腐烂"）。
     ~~"consumer 文件内容必须包含键/Options 属性名"~~ 需 Roslyn 级符号分析、且 `consumer` 为自由文本，成本高于收益，未实现。
   - **G-3 归属校验（实施调整）**：`role=base` 的每个条目必须写明 `consumer`（防"登记了但没人负责"）。
     ~~"扫描 `Configure<T>`/`GetSection` 节名反查 manifest"~~ 因 `Redis/Mail/JustAuth/Install/Translation/WarmFlow` 等节不落配置文件、
     且节名常量需解析，暂不实现；取舍见 `docs/config-manifest.md`「已知取舍」。
   - **金丝雀**：判据必须在正反样本上命中（`清单判据应命中未登记键且不误伤已登记键`）。
4. 扩展 `ConfigConsumptionArchitectureTests.cs:24-31`：
   - `SharedOnlySections` 增加 `Scheduling` 的嵌套子节 `Broadcast`（两宿主结构完全相同的 9 键整块上移共享文件，宿主只留 `Jobs`/`ManageOnly`/`InstanceId` 等差异键——实现方式为新增 `NestedSharedOnlySections` 映射：`Scheduling → Broadcast`）。
   - `Logging` 归入框架白名单（4 处重复是框架级差异，纳入门禁噪音大于收益），仅在 manifest 中标注 `opsEditable: false`。

**工作量**：manifest 约 120 条（13 个宿主/共享节 + 22 个 Options 类的键）；建议 1 人 1.5 天，可与 T-09/T-11 合并进行（改一处登记一处）。

**验收**：新加一条配置键而不登记 → 门禁红；删掉一个消费方 → 门禁红；`--filter ConfigManifest` 与 `ConfigConsumption` 全绿。

---

### F-02 启动自检规则扩容（7 → 12 条，分级明确）

在 `ConfigConsistencyValidator.FindIssues` 上增量（**不新建守卫类**），统一"Warning = 可启动但需人工确认 / Error = 必然故障或安全失效"：

| # | 规则 | 级别 | 来源 |
| --- | --- | --- | --- |
| 1 | 验证码开启但 `NumberLength/CharLength` 非法 | Error | 现有 |
| 2 | `RefreshTokenExpiresSeconds < AccessTokenExpiresSeconds` | Error | 现有 |
| 3 | 非 Development 且 `AllowAnyOrigin && AllowCredentials` | **Error（原 Warning）** | T-06 |
| 4 | `Message:Enabled=true` 且 Redis 未配置 | Warning（保留，文案补"SSE 将仅本节点投递"） | 现有 |
| 5 | `UseAdoStore=true` 但 `Scheduling:ConnectionString` 空 | Error | 现有 |
| 6 | `Broadcast:Transport=RabbitMQ` 但 `HostName` 空 | Error | 现有 |
| 7 | `Display:TimeZone` 非法 | Warning | 现有 |
| 8 | **从库两键不一致**（配了串未开开关 / 开了开关无串） | Warning | T-02 |
| 9 | **`Encryption:Enabled` 且算法为 Default/Base64** | Warning | T-07 |
| ~~10~~ | ~~**`Xss:Enabled` 且 `MaxBodyBytes < Excel:MaxImportBytes`**~~「评审修订 O-6」：**删除**——导入走 multipart 本就不清洗，该比较在默认配置下恒告警；超限改由 `XssMiddleware` 按路径采样告警揭示 | — | T-05 |
| 11 | **`UseMultiAgent && UseSpecialistRouting`**（专家路由被静默忽略） | Warning | B9 |
| 12 | **`Seeds:AutoSync=false`**（菜单变更不落库，易误判"功能没上"） | Warning | 新增 |
| 13 | **`RateLimit:ScalePercent` 越界（<1 或 >1000）** | Error | F-04 |
| 14 | **部署画像**：`Cluster` 三键不齐 → Error；`ApiOnly` 无执行端 / `Single` 却配了 Jobs → Warning | Error/Warning | F-03 |

测试：`ConfigConsistencyValidatorTests` 每条规则 ≥1 正 + 1 负；总用例数从现有增至 ~26。

---

### F-03 部署形态画像 `Deployment:Profile`（把"多实例"变成可校验事实）

**背景**：C4（单宿主假绿灯）、C10（多实例三键）、C2（网关后 XFF）本质都是**系统不知道自己被部署成什么样**。

**设计**：
```jsonc
"Deployment": {
  "//": "Single(默认，单机全功能) / ApiOnly(只起 Api，无执行端) / Cluster(多实例生产)",
  "Profile": "Single"
}
```
新增 `DeploymentOptions`（`RuoYi.SharedKernel/Options`，`SectionName = "Deployment"`），在 `ConfigConsistencyValidator` 内按 Profile 追加规则：

| Profile | 追加规则 | 级别 |
| --- | --- | --- |
| `ApiOnly` | `Scheduling:ManageOnly` 必须为 true；启动日志 Warn"无执行端：工作流定时事件、调度日志清理、Demo 任务均不会运行" | Warning |
| `Cluster` | 必须 `Scheduling:UseAdoStore=true` + `InstanceRegistry=Redis` + `Broadcast:Transport=RabbitMQ`，任一不满足 → 拒绝启动并列出缺项（否则多实例重复触发） | Error |
| `Cluster` / 生产非 Development | `Web:KnownProxies` 为空 → Warning（经网关部署时登录日志/限流按网关 IP 聚合） | Warning |
| `Single` | 不校验调度三键；若 `ManageOnly=true && Jobs 非空` → Warning（Api 不建触发器，Jobs 是死配置） | Warning |

**收益**：把 T-12（原拟）"多实例三键文档提醒"升级为机器校验，同时根治 A4（Api 上 `InstanceRegistry` 无效）的误配空间。

**验收**：`DeploymentOptionsTests` + `ConfigConsistencyValidatorTests` 三 Profile 各 2 例；环境变量 `Deployment__Profile=Cluster` 且缺三键时启动失败并打印缺项清单。

---

### F-04 限流阈值可配置

**背景**：`[RateLimit(Count=10,Seconds=60)]`（`CaptchaController.cs:37`）、`30/60`（`SnailAiController.cs:34,45`）、`20/60`（`SseController.cs:40`）全部硬编码，运维无法在任何部署形态下调整（反向缺口：**该配而未配**）。

**设计**：新增 `RateLimitOptions`（节 `RateLimit`，落 `RuoYi.SharedKernel/Options`，与其余 Options 一致）「评审修订 P-5」：
```jsonc
"RateLimit": {
  "Enabled": true,          // false = 全站跳过（应急开关，如压测）
  "ScalePercent": 100,      // 特性阈值的全局缩放：200 = 放宽一倍，50 = 收紧一半
  "DefaultCount": 100,      // 特性未显式给出时兜底（现状硬编码 100）
  "DefaultSeconds": 60
}
```
- `RateLimitMiddleware.cs:29-30`：`limit = Round((attribute.Count > 0 ? attribute.Count : o.DefaultCount) * o.ScalePercent / 100.0)`；`Enabled=false` 直接 `next()`。
- 保留特性作为"每端点的相对权重"，避免把 4 个端点搬进配置文件（防止配置漂移）。
- 自检：`ScalePercent is < 1 or > 1000` → Error。

**验收**：`RateLimitMiddlewareTests` 新增 3 例（缩放 200%/50%/禁用）；`ConfigConsistencyValidatorTests` 1 例。

---

### F-05 生效配置视图（配置来源追踪，二期）

**目标**：消灭"这个值到底从哪来"的运维黑洞（A1/C1 的误判根源）。**本轮只出设计，不排期**。

- 端点：`GET /monitor/config/effective?prefix=Oss`，权限 `monitor:config:view`（需在 `InstallSeedData` 菜单种子补权限码，并同步 `docs/permission-matrix.md`；新增端点必须过 `AuthorizationArchitectureTests` 的"匿名端点不得带权限特性"）。
- 实现：`IConfigurationRoot.GetProviders()` 逆序 `TryGet(key, out _)` 判定来源（`appsettings.json` / `appsettings.Shared.json` / `appsettings.Install.json` / `EnvironmentVariables` / `Default`），值为 `null` 时标注"取代码默认值"。
- **强制脱敏**：键名含 `Key|Password|Secret|PrivateKey|ConnectionString|Configuration` → 输出 `***`（长度与首 4 字符）。
- 复用 F-01 的 manifest 作为键全集与归属来源（manifest 是"应该有什么"，端点是"实际是什么"）。
- ~~顺带提供 `GET /monitor/job/registered`~~「评审修订 A-2」：该能力已由 `GET /monitor/job/list`（含 `Scheduled` 字段）提供，**不重复实现**。

**验收（二期）**：同值多源场景能正确显示最高优先级来源；脱敏用例覆盖 6 类敏感键。

---

## 4. 关键设计决策（ADR 式，含取舍）

| 编号 | 决策 | 备选与被否原因 |
| --- | --- | --- |
| **D-1** | `FreeSql` 保留 `SlaveEnabled` 显式开关 + 双向自检告警，**不做"配了串即启用"** | 备选"从库串非空即启用"更省心，但失去生产事故时"一键停从库"的逃生门（从库数据滞后时业务需立刻回主库） |
| **D-2** | Redis 库号**唯一来源 = `Redis:Database`**，连接串不再写 `defaultDatabase` | 备选"只用连接串"：`RedisService` 已按 `options.Database` 取库，改代码面更大；且连接串里混库号不利审计 |
| **D-3** | XSS 口径：**清洗上限 4MB + 超限告警**，不对上传收紧（multipart 本就不清洗） | 备选"超限直接 413"会误伤 20MB 内的合法富文本/工作流 JSON 提交；备选"无限清洗"有内存放大风险 |
| **D-4** | `Workflow:TimerEnabled` **删除**（配置键 + DTO 字段 + 前端类型），"是否有定时扫描"由执行端 `Scheduling:Jobs` 单一决定 | 备选"改名 TimerHint 并补 UI"仍保留假信号；备选"Api 经 AdoJobStore 探测执行端"耦合过重，转入 F-05 用调度注册查询解决 |
| **D-5** | Demo 任务：**宿主配置移除 + 门禁拦截**；模块级开关列未来项 | 立即做 `Modules:Demo:Enabled` 需改两宿主装配 + `AddApplicationPart` 条件化，属结构改动，收益小于成本；先止血 + 防回归 |
| **D-6** | 网关 **仓库不带生效 override 文件**，改为 `.sample.json` + 启动打印来源 + 门禁禁止 `KillSwitch:true` 入库 | 备选"保留文件但改 false"：文件仍在，运维看不到"是谁覆盖了我的主配置"，同样容易误判 |
| **D-7** | `Encryption` 默认算法**保持 Base64（源端对齐）**，用启动告警揭示语义 | 备选"默认改 AES"：会让 `Enabled=true` 无密钥时启动即崩（重演第一轮 M5 的"改对开关起不来"），且偏离源端行为 |
| **D-8** | 死键处置三分法：**删（无消费且无未来意图）/ 接线（有意图缺实现，如 F-03 部署画像）/ 注释收敛（条件生效）** | 一刀切删除会丢掉"怎么配"的文档价值；一刀切保留则清单持续膨胀（审计第 4 节 13 个整节等于默认值） |

---

## 5. 批次、排期与依赖

| 批次 | 任务 | 预估 | 前置 | 交付物 |
| --- | --- | --- | --- | --- |
| **批次 1（P0）** | T-01、T-02 | — | 无 | 网关默认行为正确；从库可被启用且不静默 |
| **批次 2（P1）** | T-03、T-04、T-05、T-06、T-07、T-08、T-11 | — | 批次 1 合并后（`ConfigConsistencyValidator` 与 `appsettings.json` 是热点，串行改） | 7 项 P1 全绿；启动自检可读性显著提升 |
| **批次 3（P2 + 能力）** | T-09、T-10、F-02、**F-03**、F-04 | — | 批次 2（F-02 依赖 T-05/T-06/T-07 的规则定稿） | 死键清零；自检 12 条 + 部署画像；限流可配 |
| **批次 4（能力）** | F-01 | — | 批次 3（manifest 需在死键清理后登记，否则登记完又删） | manifest + 三条门禁 |
| **二期（不排期）** | F-05（仅生效配置视图）、`Modules:Demo:Enabled` | — | 批次 4 | 设计已出，按需启动 |

**热点文件串行规则**：`RuoYi.Api/appsettings.json`、`ConfigConsistencyValidator.cs`、`ConfigConsumptionArchitectureTests.cs` 三处是并发冲突源，**同一批次内只允许一个任务改**；F-01 接入后新增键必须先改 manifest（门禁会挡）。

---

## 6. 验证矩阵

| 层 | 命令（`backend/` 下执行） | 期望 |
| --- | --- | --- |
| 编译 | `dotnet build RuoYi.Net.slnx` | 0 error（既有 warning 数量不增加） |
| 架构门禁 | `dotnet test tests/RuoYi.ArchTests` | 全绿；新增 `ConfigManifestArchitectureTests` / `SchedulingConfigArchitectureTests` / `StranglerConfigArchitectureTests` |
| 契约门禁 | `dotnet test tests/RuoYi.ContractTests` | 全绿（T-08 删除 DTO 字段若影响 OpenAPI schema，需同步 schema diff 基线） |
| 单元 | `dotnet test tests/RuoYi.UnitTests` | 全绿（新增 Sms/Captcha/Redis/ConfigConsistency/RateLimit 用例） |
| 模块 | `dotnet test tests/RuoYi.Modules.Demo.Tests`、`tests/RuoYi.Modules.Workflow.Tests` | 全绿（T-08 改动 Workflow） |
| 离线集成 | `dotnet test tests/RuoYi.IntegrationTests --filter "FullyQualifiedName~DiSmokeTests\|FullyQualifiedName~WebPipelineTests\|FullyQualifiedName~ApiCryptoMiddlewareTests\|FullyQualifiedName~RepeatSubmitMiddlewareTests"` | 全绿（配置绑定与管道顺序未被破坏） |
| 前端 | `pnpm typecheck`、`pnpm lint`、`pnpm test:unit` | 全绿（T-08 前端类型删除） |
| 手工 | `ASPNETCORE_ENVIRONMENT=Staging` 启动 Api（带 AllowAnyOrigin+AllowCredentials） | 拒绝启动并打印中文原因（T-06） |
| 手工 | 启动 JobWorker | 日志含 `job-log-clean` 注册行，不含 `demo-job` |

> 仓库无 CI，本地门禁即唯一把关（根 `AGENTS.md`）。交付前必须跑完整矩阵，不接受"部分通过"。

---

## 7. 风险与回滚

| 风险 | 触发场景 | 影响 | 处置 |
| --- | --- | --- | --- |
| T-06 升级为 Error 导致预发起不来 | 预发沿用 `appsettings.Development.json` | 部署失败（**这是期望行为**） | 部署清单增加"预发必须覆盖 `Cors__AllowAnyOrigin=false` + `Cors__AllowedOrigins__0=...`"；回滚用环境变量临时关闭（`Cors__Enabled=false` 亦可） |
| T-05 清洗上限提到 4MB 带来内存压力 | 大 JSON 高频请求 | 单请求最多多缓冲 4MB（原 1MB） | 观察 `XssMiddleware` 告警计数；若命中频繁，说明该走"分片上传/异步导入"而非放宽清洗 |
| T-10 改动 Redis 连接构造 | 现网连接串仍带 `defaultDatabase` | 若两值不一致会切换库，**导致缓存全穿透** | `RedisConnectionFactory` 只接受 `Redis:Database`；两值不一致时 Warning 并在启动日志打印"生效库号"；首次部署用 `MONITOR`/`DBSIZE` 复核 |
| F-01 manifest 成为"新增配置的额外手续" | 开发加配置忘记登记 | 门禁红 → 阻塞提交 | 这是刻意的摩擦；提供 `docs/config-manifest.md` 模板与 `--filter` 快速定位提示，错误信息直接给出需补的 JSON 片段 |
| T-08 删除 DTO 字段影响 OpenAPI 基线 | `ContractTests` schema diff | 契约测试红 | 同批更新 `tests/RuoYi.ContractTests` 的 schema 基线（属预期变更，需在提交信息中说明） |
| T-04 移除 `demo-job` 后有人仍期望"演示任务自动跑" | 本地演示 | 演示需手动触发 | 在 `docs/specs` 或 Demo 模块 README 写明"演示任务默认不挂触发器，`IJobScheduler.TriggerAsync("testJobExecutor")` 手动触发" |

**统一回滚原则**：全部改动是"配置 + 校验 + 门禁"，**无数据迁移**；回滚 = 还原配置与代码，Redis 库号是唯一可能影响缓存命中的项（见上表）。

---

## 8. 不处置项（附理由，避免下轮重复讨论）

| 项 | 结论 | 理由 |
| --- | --- | --- |
| A5 `Scheduling:Broadcast` 8 个 RabbitMQ 参数零消费 | **保留** | 属"预期能力"（`Transport=RabbitMQ` 即生效），删除会让运维不知道键名。仅补注释"Transport=InProcess 时以下键不生效"，并在 F-01 manifest 标 `effect: conditional` |
| A6 `Workflow:Callback` 整节零消费 | **保留** | 同上，`Enabled=false` 时 `WorkflowSidecarPublisher.cs:28` 直接短路，是设计好的零开销 |
| A7 `Encryption` 其余键零消费 | **保留** | 仅 `Enabled=true` 时挂 AOP，刻意设计；由 T-07 补语义告警 |
| A4 Api 上 `InstanceRegistry/InstanceLeaseSeconds/InstanceHeartbeatSeconds` 恒无效 | **仅注释 + F-03 校验** | 代码条件（`!ManageOnly`）正确，属"配置放了不该放的地方"；F-03 的 `Single/ApiOnly` 规则可覆盖误配 |
| C8 `Message:Enabled=true` 且 Redis 缺失 | **不升级为 Error** | `SseSessionManager.cs:235-238` 已降级"仅本节点投递"，且首次安装前 Redis 必然为空——升级为 Error 会**堵死安装向导**（典型"过度收紧"陷阱）。保持 Warning + 补文档 |
| `appsettings.Install.json` 含本机路径 `D:\RuoYiInstallTest\ruoyi.db` | **不处置（运维提示）** | 该文件被 `.gitignore` 忽略且未跟踪（已核实），属运行期产物；因它以**高于** `appsettings.{Env}.json` 的优先级加载（`ConfigFileExtensions.cs:45-55`），排查"改了连接没生效"时必须先看它。写入 `docs/install-wizard-prd.md` 的运维 FAQ |
| 审计第 4 节"13 个整节等于代码默认值" | **收敛而非删除** | 决定 D-8 第三类：删"纯值"、留"键名 + 注释"，兼顾可发现性与去噪。目标形态见附录 B |

---

## 附录 A：审计结论 → 任务映射（35 项全覆盖）

| 审计项 | 摘要 | 任务 |
| --- | --- | --- |
| A1 | `FreeSql:SlaveEnabled` 缺位，从库永不生效 | **T-02** |
| A2 | `Sms:Provider`（根）死键 | T-09 |
| A3 | `jobLogClean` 无触发器，保留期不生效 | T-03 |
| A4 | Api 上实例注册表三键恒无效 | F-03 + 注释 |
| A5 | `Scheduling:Broadcast` 参数条件生效 | 不处置（§8） |
| A6 | `Workflow:Callback` 条件生效 | 不处置（§8） |
| A7 | `Encryption` 其余键条件生效 | 不处置（§8）+ T-07 |
| A8 | `Captcha:CharLength` 在 math 下无效 | T-09 |
| A9/A10 | SMS 占位值 + `DefaultConfigKey` 无意义 | T-09 |
| A11 | `Mail` 节缺失（无模板） | F-01 |
| A12 | `JustAuth`/`Translation:Cache`/`Install`/`MonitorScanMaxKeys` 无可见性 | F-01 |
| A13 | 网关主配置 `KillSwitch` 恒被覆盖 | **T-01** |
| A14 | `Serilog` 节缺失致 `ReadFrom.Configuration` 空转 | T-11 |
| A15 | `Oss:MaxFileSize=0` 语义失真 | T-11 |
| B1 | Redis 库号双键 | T-10 |
| B2 | 令牌有效期三处同值 | T-11 |
| B3 | `DefaultClientId` 双源 | T-11 |
| B4 | `sys.account.captchaEnabled` 废弃但可编辑 | T-09 |
| B5 | CORS 三键互斥（`AllowedOrigins` 被忽略） | T-06 |
| B6 | `Scheduling`/`Logging` 跨宿主重复无门禁 | F-01 |
| B7 | 三个体积上限口径不联动 | T-05 + F-01 |
| B8 | `Observability:ServiceName` 双源 | T-11 |
| B9 | AI 四提示词语义重叠且只暴露 2 个 | F-02（规则 11）+ F-01（模板补齐） |
| B10 | `Sms:Provider` 与 `Configs.*.Provider` 重叠 | T-09 |
| C1 | 网关 KillSwitch 双源冲突 | **T-01** |
| C2 | `KnownProxies=[]` 与网关部署冲突 | F-03（Profile 规则） |
| C3 | 开发态 CORS 组合在生产只告警 | T-06 |
| C4 | 单宿主假绿灯（`TimerEnabled`） | T-08 + F-03 |
| C5 | Demo 任务在生产执行 | T-04 |
| C6 | XSS 上限与上传上限 20MB 断层 | T-05 |
| C7 | `Encryption` 默认 Base64 非加密 | T-07 |
| C8 | `Message` 与 Redis 前置（已降级） | 不处置（§8） |
| C9 | ApiDecrypt 注释与事实冲突 | T-11 |
| C10 | 多实例三键必须同改，无校验 | F-03 |

---

## 附录 B：目标配置形态（本轮结束后的 `RuoYi.Api/appsettings.json` 骨架）

> 原则：**文件里出现的键 = 真的需要人决策的键**；纯默认值不写值，写在注释里（可发现性保留、漂移面收敛）。

```jsonc
{
  "Urls": "http://localhost:5000",

  // —— 必须显式决策：随部署形态变化 ——
  "Deployment": { "Profile": "Single" },                 // 新增（F-03）
  "Web": { "HttpsRedirection": false, "KnownProxies": [] },
  "Cors": { "Enabled": true, "AllowAnyOrigin": false, "AllowedOrigins": [], "AllowCredentials": false },
  "Auth": { "CaptchaEnabled": true },                    // 时长/DefaultClientId 收敛到注释（T-11）
  "ApiDecrypt": { "Enabled": false },                    // 密钥由环境变量注入
  "Encryption": { "Enabled": false },                    // 算法注释说明 BASE64 仅编码（T-07）
  "Message": { "Enabled": true, "MaxConnectionsPerUser": 10 },
  "Scheduling": { "InstanceId": "api-manager", "ManageOnly": true, "UseAdoStore": false, "Jobs": [] },
  "Seeds": { "AutoSync": true, "DisableOrphanedMenus": true },
  "Oss": { "RootPath": "upload", "PublicBase": "/upload", "MaxFileSize": 20971520 },
  "Excel": { "MaxImportRows": 5000, "MaxImportBytes": 10485760, "MaxExportRows": 50000 },
  "Xss": { "Enabled": true, "ExcludePaths": ["/resource/oss/download"], "MaxBodyBytes": 4194304 }, // T-05
  "FreeSql": { "SlaveConnectionString": "", "SlaveEnabled": false },                              // 新增模板（T-02）
  "RateLimit": { "Enabled": true, "ScalePercent": 100, "DefaultCount": 100, "DefaultSeconds": 60 }, // 新增（F-04）

  // —— 业务能力开关（默认关闭，按需开启）——
  "Sms": { "Enabled": false },                           // Configs 保留为模板，示例值注释（T-09）
  "Ai": { "Enabled": false, "BaseUrl": "...", "Model": "...", "TimeoutSeconds": 60,
          "UseMultiAgent": false, "UseSpecialistRouting": false,
          "OpsKeywords": [], "OpsPrompt": "", "GeneralPrompt": "", "PlannerPrompt": "" },          // 补齐（B9）
  "Workflow": { "Callback": { "Enabled": false } },      // TimerEnabled 已删除（T-08）
  "Mqtt": { "ClientId": "ruoyi-net-api", "Subscriptions": [...] },

  // —— 保留默认值，不写值（当前值与代码默认逐字相同）——
  // Captcha: Type=math, NumberLength=2, CharLength=4（仅 Type≠math 生效）
  // Localization: Enabled=true, DefaultCulture=zh-CN, SupportedCultures=[zh-CN,en-US]
  // Ip2Region: Enabled=true, XdbPath=ip2region_v4.xdb, CachePolicy=Content
  // ClientCheck: FailOpen=true
  // Jwt: Issuer=ruoyi, Audience=ruoyi（签名密钥必须由环境变量注入）
  "Logging": { "LogLevel": { "Default": "Information", "Microsoft.AspNetCore": "Warning" } }
}
```

共用节 `backend/appsettings.Shared.json`：`Outbox`、`Display`、`Observability`、`Mqtt`（连接参数）、**`Scheduling:Broadcast`（本轮上移，F-01 门禁覆盖）**。

---

## 附录 C：新增测试清单（可直接作为提交检查表）

| 测试类 | 所在项目 | 用例数 | 覆盖任务 |
| --- | --- | --- | --- |
| `StranglerConfigArchitectureTests` | ArchTests | 2 + 金丝雀 | T-01 |
| `SchedulingConfigArchitectureTests`「合并 T-03/T-04」 | ArchTests | 3 + 金丝雀 | T-03/T-04 |
| `ConfigManifestArchitectureTests` | ArchTests | 3 + 金丝雀 | F-01 |
| `ConfigConsistencyValidatorTests`（扩展） | UnitTests | +12，改 1（CORS 改断言 Error） | T-02/T-05/T-06/T-07/F-02/F-03/F-04 |
| `RedisConnectionFactoryTests` | UnitTests | 3 | T-10 |
| `SmsSenderRouterTests`（实际落在 `SmsTests`） | UnitTests | +1 | T-09 |
| `EncryptionOptionsTests`（已由 `EncryptFieldTests` 覆盖） | UnitTests | 已有 | T-07 |
| `RateLimitMiddlewareTests`（实际落在 `WebPipelineTests`） | IntegrationTests（离线） | +2 | F-04 |
| `XssMiddlewareTests`（实际落在 `WebPipelineTests`） | IntegrationTests（离线） | +1 | T-05 |
| `CacheAdminTests`（改断言 key） | UnitTests | 改 1 | T-09（B4） |
| `FlowEngineSqliteTests`（调整） | Modules.Workflow.Tests | 改 1 删 1 | T-08 |
| `DeploymentProfileTests`（已并入 `ConfigConsistencyValidatorTests`） | UnitTests | 6 | F-03 |
| `openapi.baseline.json`（重新生成） | ContractTests | 基线 diff | T-08（`timerEnabled` 删除） |
| 前端 `pnpm typecheck` / `pnpm lint` | frontend/admin | — | T-08（`EventWaitItem.timerEnabled` 删除） |

---

## 附录 D：实施记录（v1.1 已落地）

| 批次 | 任务 | 状态 | 关键落点 |
| --- | --- | --- | --- |
| 1 | T-01 网关 KillSwitch | 完成 | `strangler.override.json` → `strangler.override.sample.json`（false）；`StranglerRouter` 记录 `KillSwitchSource`；启动首行日志 + `/gateway/strangler` 返回来源；`StranglerConfigArchitectureTests` |
| 1 | T-02 读写分离 | 完成 | `appsettings.json` 增 `FreeSql` 模板；向导写 `slaveEnabled=false`；自检规则 7（双向） |
| 2 | T-03 调度日志清理 | 完成 | `JobWorker` 增 `job-log-clean`（`0 30 3 * * ?`）；**未改 JobLogCleanJob**（已打印清理条数） |
| 2 | T-04 Demo 任务 | 完成 | 从 `Scheduling:Jobs` 移除 `demo-job`；`SchedulingConfigArchitectureTests` 交集断言 |
| 2 | T-05 XSS 上限 | 完成 | `MaxBodyBytes` 1MB→4MB；超限跳过改为 Warning + 每路径每小时采样（`TimeProvider` 注入） |
| 2 | T-06 CORS 基线 | 完成 | 自检升级 Error（含环境变量逃生提示）；删除 `Program.cs` 重复告警；`Development.json` 注释补充"带到生产会启动失败" |
| 2 | T-07 加密告警 | 完成 | 自检规则 8（Base64 仅编码）；`appsettings` 注释改写 |
| 2 | T-08 TimerEnabled | 完成 | 删 `WorkflowOptions` 类 + `Configure` + DTO 字段 + 前端类型 + 查询参数；`/monitor/job/list` 已覆盖"执行端是否在跑" |
| 2 | T-11 注释与死键 | 完成 | 去掉三处无效 `ReadFrom.Configuration`；改写 ApiDecrypt/Oss/Observability 注释；删除 `Auth:DefaultClientId` 与两个令牌有效期键（默认值由 `AuthOptions` 提供，自检按默认值比较） |
| 3 | T-09 短信 | 完成 | 删根级 `Sms:Provider`（`SmsOptions.Provider`、`SmsSenderRouter` 分支同步）；模板值清空；`CharLength` 仅非 math 校验；删除 `sys.account.captchaEnabled` 种子行（`CacheAdminTests` 改用 `sys.account.registerUser`） |
| 3 | T-10 Redis 库号 | 完成 | 新增 `RedisConnectionFactory`（唯一构造入口，强制 `DefaultDatabase=Redis:Database`）；向导不再写 `defaultDatabase`；启动打印生效库号；HybridCache 复用同一 multiplexer（`RedisCache` 无参 `GetDatabase()` 取 `DefaultDatabase`，`DatabaseNumber` 不参与） |
| 3 | F-02 自检 12 条 | 完成 | 规则 1~14（其中原规则 10 按评审 O-6 删除）；`Error` 拒绝启动、`Warning` 打印 |
| 3 | F-03 部署画像 | 完成 | 新增 `DeploymentOptions`（Single/ApiOnly/Cluster）+ 自检规则 14；`appsettings` 默认 `Single` |
| 3 | F-04 限流开关 | 完成 | 新增 `RateLimitOptions`；中间件支持 `Enabled` / `ScalePercent` / `Default*`；自检规则 13 |
| 4 | F-01 配置清单 | 完成 | `backend/config.manifest.json`（自动扫描初稿 + 人工归属审计，53 条目 / 161 键覆盖全部叶子键）；`ConfigManifestArchitectureTests` 三向门禁；`docs/config-manifest.md`；**`Scheduling:Broadcast` 9 键上移共享文件**，`ConfigConsumptionArchitectureTests` 新增嵌套共享节门禁（宿主再次复制即红） |

**门禁结果（2026-11-21 复核）**：`dotnet build` 0 error；ArchTests 57 / UnitTests 710 / ContractTests 39 / Demo 22 / Workflow 306 / 离线 Integration 196 全绿；`openapi.baseline.json` 仅删除 `timerEnabled` 一行。前端 `pnpm` CLI 在本机仍因 pnpm store 路径失效不可用，改用 `node_modules/.bin` 直跑：`vue-tsc --noEmit --skipLibCheck` 通过、`vitest run --dom` 354 通过；`node scripts/lint.mjs` 仍有 35 个**既有**错误（均在未改动的 `tree.ts`/`base64Conver.ts`/`sort-imports` 等文件），本次未扩大 diff 处理。`grep` 确认全仓库无 `timerEnabled` 残留引用。
