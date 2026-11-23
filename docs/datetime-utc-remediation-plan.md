# 日期时间 UTC 化整改方案（存储基准 · 边界归一 · 前端时区）

> **修订（2026-11-23）**：基础设施拆分已落地，文中"RuoYi.Infrastructure/xxx、类型位于 Infrastructure 目录"等路径为拆分前快照；现行程序集边界与类型归属以 [infrastructure-decomposition-plan.md](./infrastructure-decomposition-plan.md) 为准（Persistence.FreeSql / Caching.Redis / Documents / Identity / Ai / Platform / Infrastructure.Abstractions / 组合根）。

- 版本：v2.1（2026-11-19，评审修订并已实施；替代 v1.0）
- 适用范围：`backend/`（Api / JobWorker / Infrastructure / Application / Domain / modules）、`frontend/admin/`
- 关联文档：`dotnet10-migration-plan.md` §报文精确复刻、`transaction-refactor-plan.md`、`aggregate-event-registry-plan.md`、`workflow-remediation-plan.md` §8
- 修订基调：**项目未发布，无存量数据兼容义务**。删除 v1.0 的数据迁移、旧格式兼容与双跑分支，一步到位重构。

---

## 0. 评审结论（先看这里）

### 0.1 四条评审结论

| 维度 | 结论 | 说明 |
|---|---|---|
| 问题真实性 | **全部属实** | 9 个 P 级问题均有代码证据，见 §2 |
| 方案可行性 | **可行，但 v1.0 有明显冗余** | 三边界归一 + TimeProvider 方向正确；`LegacyInputZone`、JSON `Legacy` 开关、`RuoYi.DbMigrator`、`parseServerDate` 并行 API 属多余（§0.2） |
| 架构合理性 | **主体合理，但有 1 处设计缺陷** | 「所有时间列一律 UTC」会破坏**日历日期**语义（`test_leave.start_date/end_date`），必须引入日期/时刻区分（§3.5） |
| 测试方案 | **不完整** | 未覆盖 DTO 投影读取、既有测试断言旧格式、日历日期不偏移；已补齐（§7） |

### 0.2 v1.0 必须修正的冗余与遗漏

| 项 | v1.0 主张 | v2.0 处理 | 理由 |
|---|---|---|---|
| 数据迁移 | 新增 `RuoYi.DbMigrator`、Phase 6 迁移 | **整章删除** | 项目未发布，无存量数据；保留即纯冗余 |
| 旧格式入站兼容 | `Time:LegacyInputZone` + 无偏移按服务器本地解释 | **删除**；统一 ISO 8601，无偏移视为浮空（Unspecified） | 无旧客户端；两套解释规则是双倍歧义 |
| JSON `Legacy` 开关 | 保留旧格式常量 | **删除** | 无双跑期需求 |
| 前端 `parseServerDate` | 新增平行解析 API | **不新增独立语义**：在既有 `utils/date.ts` 内扩展 `parseDate`，`formatDate` 复用 | 现有 `formatDate` 对带偏移 ISO 已能正确转浏览器时区，另起 API 只会产生第二套入口 |
| `build/vite/utils/date.ts` | 「保留但不再作为依赖」 | **直接删除** | 全仓无引用（死代码），且 `dayjs.tz.setDefault('Asia/Shanghai')` 与「按浏览器时区显示」目标冲突 |
| 日历日期 | 未区分 | **新增** `[CalendarDate]` + 浮空序列化（§3.5） | 假期日期跨时区会被整体平移一天 |
| 清单遗漏 | 未列 | 补 `SysMessageQueryHandlers`、`Modules.Demo` 账单任务、`InstallStateStore`、`RuoYiJob` 计时、`TestLeave.CurrentApplyCode`、`FlowForm` 领域方法 | 见 §4 全量清单 |

### 0.3 与现有架构的关系

- 不与分层/事务/Outbox 架构冲突：`TimeProvider` 为 BCL 抽象，Domain 仍不取当前时间（时间由调用方传入），持久化归一留在 Infrastructure AOP。
- FreeSql 3.5.311 已提供 `Aop.AuditDataReader`（`FreeSql.xml` 中 `E:FreeSql.IAop.AuditDataReader`、`AuditDataReaderEventArgs.Value` 可写），方案的读侧归一**技术可行**。
- 注意：本项目 FreeSql 使用 `UseNoneCommandParameter(true)`（[FreeSqlConfigurator.cs](file:///e:/temp/RuoYiPlusNet/backend/src/RuoYi.Infrastructure/Persistence/FreeSqlConfigurator.cs#L54)），值由 FreeSql 直接内联为 SQL 字面量，**驱动层 `DateTimeKind` 选项不参与转换**。因此写入归一必须落在 AOP，不能依赖连接串。

---

## 1. 目标与非目标

### 1.1 目标

1. **单一存储基准**：所有**时刻型**（instant）时间列存 UTC 墙上时间；**日历型**（calendar date）字段保持浮空语义，不参与时区换算。
2. **边界明确**：入站（JSON/Query）、持久化（FreeSql AOP）、出站（JSON/Excel）各只有一处归一逻辑，业务代码不感知时区。
3. **前端正确显示**：接口输出 ISO 8601；带偏移值按**浏览器时区**渲染，无偏移值按浮空原样展示；列表/详情/相对时间统一走 `utils/date.ts`。
4. **修掉已确认的功能缺陷**：结束日期漏查、OSS 筛选参数名不匹配、安装向导时钟误判、`SysUser.LoginDate` 不更新、工作流 `Timezone` 存而不用。
5. **可验证**：新增架构门禁禁止本地时钟原语；新增「UTC 写入 → DTO 读出 → 输出 → 前端解析」自动化用例。

### 1.2 非目标

- 不引入 `DateTimeOffset` 作为持久化列类型（跨 5 种 Provider 方言差异大）。
- 不改动 Outbox / Inbox / JWT / Redis 会话 / SSE 时间戳的既有 UTC 语义（它们已正确）。
- 不重构 Quartz 存储引擎或工作流引擎结构，仅修正时间来源与时区解释。
- **不做存量数据迁移、不做旧格式兼容、不做 Java 双跑期兼容分支**（项目未发布）。
- 不引入自造 `IClock`（BCL `TimeProvider` 已足够，且 `Microsoft.Extensions.TimeProvider.Testing` 已在 CPM 中）。

---

## 2. 现状证据（已逐项核对）

| 编号 | 问题 | 代码证据 | 结论 |
|---|---|---|---|
| P0-1 | 业务时间写本地时间 | [FreSqlConfigurator.cs `AuditAop`](file:///e:/temp/RuoYiPlusNet/backend/src/RuoYi.Infrastructure/Persistence/FreeSqlConfigurator.cs#L112)；[OperLogMiddleware.cs](file:///e:/temp/RuoYiPlusNet/backend/hosts/RuoYi.Api/Middleware/OperLogMiddleware.cs#L100)；[PasswordAuthStrategy.cs](file:///e:/temp/RuoYiPlusNet/backend/src/RuoYi.Infrastructure/Identity/PasswordAuthStrategy.cs#L155)；[SysOssCommands.cs](file:///e:/temp/RuoYiPlusNet/backend/src/RuoYi.Application/System/SysOssCommands.cs#L52)；[WarmFlowEngine.cs](file:///e:/temp/RuoYiPlusNet/backend/modules/RuoYi.Modules.Workflow/Application/WarmFlowEngine.cs#L1717) | 属实 |
| P0-2 | 无统一时钟端口 | 全仓 `DateTime.Now/Today/DateTimeOffset.Now` 共 **74 处生产代码**（31 个文件），未注册 `TimeProvider` | 属实 |
| P0-3 | 接口时间无时区标记 | [DateTimeFormatConverter.cs](file:///e:/temp/RuoYiPlusNet/backend/hosts/RuoYi.Api/Serialization/Json/DateTimeFormatConverter.cs#L12) 固定 `yyyy-MM-dd HH:mm:ss`；[date.ts](file:///e:/temp/RuoYiPlusNet/frontend/admin/src/utils/date.ts#L31) 对无偏移串 `.tz()` 等于空转 | 属实 |
| P1-1 | 结束日期漏查 | 前端 [user-search.vue](file:///e:/temp/RuoYiPlusNet/frontend/admin/src/views/system/user/user-search.vue#L43) 用 `DateRangePicker`（无 `showTime`）→ 结束值为当日 00:00:00；后端 [SysUserQueryHandlers.cs](file:///e:/temp/RuoYiPlusNet/backend/src/RuoYi.Infrastructure/ReadModels/System/SysUserQueryHandlers.cs#L33) 用 `<=` | 属实 |
| P1-2 | OSS 筛选失效 | 前端 [oss-search.vue](file:///e:/temp/RuoYiPlusNet/frontend/admin/src/views/system/oss/oss-search.vue#L41) 发 `beginCreateTime/endCreateTime`；后端 [SysOssController.cs](file:///e:/temp/RuoYiPlusNet/backend/hosts/RuoYi.Api/Controllers/Resource/SysOssController.cs#L29) 绑 `params[beginTime]` | 属实 |
| P1-3 | 安装向导时钟误判 | [InstallDtos.cs](file:///e:/temp/RuoYiPlusNet/backend/src/RuoYi.Api.Contracts/Dtos/Install/InstallDtos.cs#L131) `ServerTime` 为 `DateTimeOffset`，却经无偏移格式器输出；前端 [install/index.vue](file:///e:/temp/RuoYiPlusNet/frontend/admin/src/views/_core/install/index.vue#L295) `Date.parse` 按浏览器本地解释 | 属实（跨时区必误报） |
| P2-1 | `LoginDate/LoginIp` 不更新 | [SysUser.RecordLogin](file:///e:/temp/RuoYiPlusNet/backend/src/RuoYi.Domain/System/SysUser.cs#L215) 无生产调用方（仅单测） | 属实 |
| P2-2 | 工作流 `Timezone` 存而不用 | [FlowEventWait.cs](file:///e:/temp/RuoYiPlusNet/backend/modules/RuoYi.Modules.Workflow/Domain/FlowEventWait.cs#L116) 列存在；[WorkflowEventTriggers.cs](file:///e:/temp/RuoYiPlusNet/backend/modules/RuoYi.Modules.Workflow/Domain/WorkflowEventTriggers.cs#L15) `ComputeNextTrigger` 无时区参数 | 属实 |
| P2-3 | 混用与歧义 | `OccurredOn`(UTC) vs `OperTime`(本地)；[DateTimeFormatConverter.ReadDateTime](file:///e:/temp/RuoYiPlusNet/backend/hosts/RuoYi.Api/Serialization/Json/DateTimeFormatConverter.cs#L28) `RoundtripKind` 接受 `Z` 后仍可能写入本地列 | 属实 |

### 2.1 v1.0 清单外的补充项（已核实）

| 位置 | 现状 | 影响 |
|---|---|---|
| [SysMessageQueryHandlers.cs](file:///e:/temp/RuoYiPlusNet/backend/src/RuoYi.Infrastructure/ReadModels/System/SysMessageQueryHandlers.cs#L45) | `DateTime.Now.AddDays(-BoxDays)` 作为查询截止 | 存储改 UTC 后必须同步 |
| [TestLeave.cs](file:///e:/temp/RuoYiPlusNet/backend/modules/RuoYi.Modules.Workflow/Domain/TestLeave.cs#L73) | `DateTimeOffset.Now.ToUnixTimeMilliseconds()` | 时间戳本身与时区无关，但违反门禁；改 `UtcNow` |
| [FlowForm.cs](file:///e:/temp/RuoYiPlusNet/backend/modules/RuoYi.Modules.Workflow/Domain/FlowForm.cs#L56) | 领域方法内 `UpdateTime = DateTime.Now` | 违反「领域不取当前时间」 |
| `Modules.Demo/Jobs/{Wechat,Alipay}BillTask.cs` | `DateUtils.Format(DateTime.Now)` 生成账单日期 | 跨时区生成错日 |
| [InstallStateStore.cs](file:///e:/temp/RuoYiPlusNet/backend/src/RuoYi.Infrastructure/Install/InstallStateStore.cs#L141) | 损坏状态备份文件名用本地时间 | 门禁误报，与业务无关 |
| [RuoYiJob.cs](file:///e:/temp/RuoYiPlusNet/backend/src/RuoYi.Infrastructure/Scheduling/RuoYiJob.cs#L54) | 计时用 `DateTimeOffset.Now` | 仅耗时统计，无业务缺陷，改 `UtcNow` |
| [Worker.cs](file:///e:/temp/RuoYiPlusNet/backend/workers/RuoYi.JobWorker/Worker.cs#L11) | 日志时间 | 无业务影响，可保留并加门禁白名单 |
| `JsonPipelineTests` | 断言 `"2026-01-02 03:04:05"` | 契约变更后必须同步改断言 |

---

## 3. 总体设计

### 3.1 基准与契约（Decision Record）

| 决策 | 结论 | 理由 |
|---|---|---|
| 存储类型 | `DateTime` 列，**时刻值 = UTC 墙上时间** | 跨 5 种 Provider 稳定 |
| 日历日期 | `DateTime` + `[CalendarDate]` 标记，**值 = 浮空墙上时间（Kind=Unspecified）**，不转 UTC | 假期等业务日期是「日历」而非「时刻」 |
| 读出语义 | 时刻列 `SpecifyKind(Utc)`；日历列保持 `Unspecified` | 让序列化器与 `ToLocalTime()` 有据可依 |
| 出站格式 | 时刻：`yyyy-MM-dd'T'HH:mm:ss.fff'Z'`；日历：`yyyy-MM-dd'T'HH:mm:ss`（无偏移）；`DateTimeOffset`：`yyyy-MM-dd'T'HH:mm:ss.fffzzz` | 无偏移即「浮空」，与日历语义一致 |
| 入站规则 | 带 `Z`/偏移 → 归一 UTC；无偏移 → `Kind=Unspecified`（浮空），不猜测服务器时区 | 规则唯一、无隐式猜测 |
| 查询区间 | **半开区间** `[begin, end)`；纯日期 `end` 自动 `+1 天` | 索引友好，彻底解决结束日漏查 |
| 时钟端口 | BCL `TimeProvider`，注册 `TimeProvider.System`；测试用 `FakeTimeProvider` | 依赖已存在 |
| 显示时区 | 浏览器本地（dayjs 默认行为），不设固定默认 | 满足「按系统当前时区显示」 |
| 导出时区 | `Display:TimeZone`（默认 `Asia/Shanghai`） | 服务端文件无法获知用户时区 |

> 关键约束：**不允许**出现「无偏移输入按服务器本地时区解释」的分支。无偏移只有一种含义——浮空。

### 3.2 分层职责

```
Domain / 领域方法      ← 不取当前时间；时间由调用方以参数传入（推广 CreateWait(..., now)）
Application / Handler  ← 注入 TimeProvider，UtcNow 后调用领域
Infrastructure         ← AOP 兜底（写转 UTC / 读标 UTC，跳过 [CalendarDate]）；Quartz/工作流取 TimeProvider
Api 宿主               ← JSON / Query / Excel 三个边界转换；日志与审计取 TimeProvider
Frontend               ← 只做「带偏移值 → 浏览器时区」展示；日历值原样展示
```

### 3.3 时钟端口

```csharp
// InfrastructureExtensions.OnAddRuoYiInfrastructure（两宿主共用）
services.TryAddSingleton(TimeProvider.System);
```

- `GetUtcNow()` 返回 `DateTimeOffset`，需要 `DateTime` 时统一 `.UtcDateTime`（`Kind=Utc`）。
- 领域方法不注入 `TimeProvider`，继续接收 `nowUtc` 参数。
- 测试用 `FakeTimeProvider`，杜绝真实等待。

### 3.4 三个边界归一

#### 3.4.1 入站（HTTP）

- **JSON 体**（`DateTimeFormatConverter.Read`）：
  - 字符串带 `Z` 或 `±HH:mm` → 解析后 `ToUniversalTime()`，`Kind=Utc`；
  - 无偏移 → `DateTime.SpecifyKind(parsed, DateTimeKind.Unspecified)`（浮空，供日历字段使用）；
  - 数字 → 按 Unix 毫秒转 UTC。
- **Query**：新增 `QueryDateRange.Parse(begin, end)`，支持 `yyyy-MM-dd`、`yyyy-MM-dd HH:mm:ss`、ISO 8601；统一返回 `(BeginUtc, EndExclusiveUtc)`；纯日期 `end` 自动 `+1 天`。
- 10 个 Controller 的私有 `ParseDate` 全部删除，改为调用共享帮助类。

#### 3.4.2 持久化（FreeSql AOP）

在 `FreeSqlConfigurator` 内、加密 AOP 之前注册两个事件：

```csharp
fsql.Aop.AuditValue += (_, e) =>
{
    if (e.Value is not DateTime dt) return;
    if (e.Property.GetCustomAttribute<CalendarDateAttribute>() is not null) return; // 日历列不转
    e.Value = dt.Kind switch
    {
        DateTimeKind.Utc   => dt,
        DateTimeKind.Local => dt.ToUniversalTime(),
        _                  => DateTime.SpecifyKind(dt, DateTimeKind.Utc) // 漏网按 UTC（Development 告警+计数）
    };
};

fsql.Aop.AuditDataReader += (_, e) =>
{
    if (e.Value is not DateTime dt || dt.Kind != DateTimeKind.Unspecified) return;
    if (e.Property?.GetCustomAttribute<CalendarDateAttribute>() is not null) return;
    e.Value = DateTime.SpecifyKind(dt, DateTimeKind.Utc);
};
```

- `AuditAop` 的 `now` 改由 `TimeProvider` 注入（AOP 为进程级回调，注册时从容器取单例）。
- **必测**：`AuditDataReader` 对**读模型 DTO 投影**（`ISelect<Entity>().ToList<Dto>()`）同样生效。这是页面展示的主路径，不能只测实体读取。

#### 3.4.3 出站（JSON / Excel）

- `DateTimeFormatConverter` 输出按 `Kind` 分支：
  - `Utc` → `yyyy-MM-dd'T'HH:mm:ss.fff'Z'`
  - `Unspecified` → `yyyy-MM-dd'T'HH:mm:ss`（浮空，日历/未归一值）
  - `Local` → 先 `ToUniversalTime()` 再输出 `Z`
- `DateTimeOffset` → 保留偏移输出 `zzz`（修复安装向导）。
- `RuoYiJsonOptions.Create` 去掉 `dateTimeFormat` 参数（不再需要格式可配）。
- Excel：`ExcelExporter` 写 `DateTime` 前按 `Display:TimeZone` 转换（`Kind=Unspecified` 与 `[CalendarDate]` 原样输出）；`ExcelColumn.DateFormat` **决定单元格样式**（受支持子集内写原生日期单元格 + 该格式，子集外退化为文本输出），默认 `yyyy-MM-dd HH:mm:ss`，详见 `docs/excel-import-export-remediation-plan.md` WP-4。
- **导出文件名使用展示时区时间戳**：用户下载后要能和页面上的时间对上，故经 `IExportNaming` 注入 `TimeProvider` + `Display:TimeZone`（方案 I7）；**OSS 对象路径仍用 UTC**——那是存储侧标识，不依赖服务器时区，也不承诺用户可读的本地时间。
- `InstallDtos.ServerTime` 保持 `DateTimeOffset`，格式化后自然带偏移。

### 3.5 日期（calendar）与时刻（instant）的区分【v2 新增】

- 新增 `RuoYi.SharedKernel.Attributes.CalendarDateAttribute`（纯标记）。
- **实体与 DTO 投影属性都必须标注**：`ISelect<Entity>().ToList<Dto>()` 时 `AuditDataReader` 拿到的是 DTO 的 `PropertyInfo`，只标实体不会生效。
- 当前仅 `TestLeave.StartDate/EndDate` 与其读模型 `TestLeaveVo` 需要标注（全仓领域层唯一的日历字段，已核实）。
- 语义：
  - 存储：`2026-11-19 00:00:00`（浮空），AOP 不转 UTC；
  - 输出：`2026-11-19T00:00:00`（无偏移）；
  - 前端：dayjs 解析为浏览器本地 00:00 → 任何时区都显示 11-19；
  - 提交：前端发送 `YYYY-MM-DD` 或 `YYYY-MM-DD HH:mm:ss`（无偏移）。
- 若将来出现新的日历字段，标注同一特性即可，不需要改 AOP。

### 3.6 查询区间统一半开区间

```csharp
public readonly record struct QueryDateRange(DateTime? BeginUtc, DateTime? EndExclusiveUtc)
{
    public static QueryDateRange Parse(string? begin, string? end) { ... }
}
```

- 所有读侧 `WhereIf` 改 `a.X >= Begin` / `a.X < EndExclusive`。
- 前端：`beginTime` 取当日 00:00 的 ISO，`endTime` 取**次日 00:00** 的 ISO（显式排他上界），后端不再依赖日期启发式；纯日期入参仍 `+1 天` 兜底。
- `SysOssController` 绑定名保持 `params[beginTime]/params[endTime]`，前端 `oss-search.vue` 改回 `beginTime/endTime`。

### 3.7 前端时区策略

**不新增第二套解析 API**，在既有 [date.ts](file:///e:/temp/RuoYiPlusNet/frontend/admin/src/utils/date.ts) 上收敛：

```ts
/** 解析服务端时间：带偏移/UTC 串 → 按浏览器时区；无偏移 → 浮空原样 */
export function parseDate(value?: FormatDate): dayjs.Dayjs | undefined { ... }

export function formatDate(time?: FormatDate, format: Format = 'YYYY-MM-DD'): string { ... }
export function formatDateTime(time?: FormatDate): string { ... }
export function toIsoString(time?: FormatDate): string | undefined { ... } // 提交用，带偏移
export function dateColumn(field: string, title: string, width = 180) { ... } // vxe 列配置
```

落地要求：

1. `formatDate` 直接 `dayjs(time).format(format)`，**移除 `.tz()` 与 timezone 插件依赖**（带偏移串 dayjs 默认即转浏览器时区；无偏移串保持浮空）。
2. 删除 `frontend/admin/build/vite/utils/date.ts`（全仓无引用）。
3. 时间列统一 `formatter: ({ cellValue }) => formatDateTime(cellValue)`，覆盖 operlog/logininfo/notice/user/oss/dept/dict/menu/post/gen/spel/category/leave/online 列表。
4. `user-info-modal.vue` 相对时间：`loginDate` 为空显示 `-`，否则 `parseDate` 后 `diff`。
5. `workflow/leave` 列表用 `formatDate`；提交时 `startDate/endDate` 发送 `YYYY-MM-DD`（日历语义，不用 `toISOString()`）。
6. 安装页**无需改动**（后端输出带偏移后 `Date.parse` 自然正确），仅补回归用例。
7. Vitest 固定 `TZ=Asia/Shanghai`，新增「UTC 输入在 UTC+8 显示 +8h」「`America/New_York` 下日期不串天」「日历日期在纽约时区仍显示原日期」。

### 3.8 调度与工作流

1. **Quartz**：`SchedulingOptions` 新增 `TimeZone`（默认 `Asia/Shanghai`，与运维直觉一致），`WithCronSchedule(cron, b => b.InTimeZone(tz))`；当前 `Scheduling:Jobs` 为空，属**低优先**增强，不阻塞主线。
2. **工作流**：`WarmFlowEngine`、`FlowEventCommands`、`WorkflowTimerStartService`、`WorkflowNodeEventConfig`、各仓储全部改用 `TimeProvider`；领域方法接收 `nowUtc`。
3. **`FlowEventWait.Timezone` 生效**：仅对 `POINT_IN_TIME` 有语义（`AFTER/FIXED` 是时长，与时区无关）。
   - 保存时 `TimeZoneInfo.TryFindSystemTimeZoneById` 校验，非法值报错；
   - `POINT_IN_TIME` 按该时区解释后转 UTC 存储；未配置回退 `Scheduling:TimeZone`。
4. **领域事件消费者**：直接使用 UTC `OccurredOn`，不 `ToLocalTime()`。

---

## 4. 改造清单（全量）

| ID | 位置 | 改动 |
|---|---|---|
| D-01 | `InfrastructureExtensions.cs` | 注册 `TimeProvider.System` |
| D-02 | `FreeSqlConfigurator.cs` | `AuditAop` 注入 `TimeProvider`；新增 UTC 写/读 AOP（跳过 `[CalendarDate]`） |
| D-03 | `DateTimeFormatConverter.cs` | 入站归一；出站按 `Kind` 输出 ISO / 浮空；`DateTimeOffset` 保留偏移 |
| D-04 | `RuoYiJsonOptions.cs` | 去掉格式参数，固定 ISO 契约 |
| D-05 | `DateUtils.cs` | 新增 `EnsureUtc`；删除无消费方的 `GetTodayHour` 两个重载 |
| D-06 | `RuoYi.SharedKernel/Utils/QueryDateRange.cs`（新增；原位于 `RuoYi.Api/Helpers`，后上移供 Workflow 复用） | 统一 query 解析 + 半开区间 |
| D-07 | 9 个列表 Controller + 对应 Query DTO/ReadModels | 删除私有 `ParseDate`；`<=` 改 `<` |
| D-08 | `SysOssController` + `oss-search.vue` | 参数名统一 `beginTime/endTime` |
| D-09 | `OperLogMiddleware`、5 个登录策略、`RegisterCommands` | `DateTime.Now` → `TimeProvider` |
| D-10 | 登录策略 | 成功登录回写 `sys_user.login_ip/login_date`（UTC） |
| D-11 | `SysOssCommands`、`GenCodeRenderer`、`ExcelFileNames`、`InstallController`/`InstallService`/`InstallStateStore` | 时间来源改 UTC；OSS 对象路径用 UTC，Excel 单元格与**导出文件名**按 `Display:TimeZone`（`ExcelFileNames` 已改为纯函数，时钟由 `IExportNaming` 注入） |
| D-12 | 工作流模块 14+ 处 | 仓储/引擎/命令/服务注入 `TimeProvider`，`DateTime.Now` 全部替换；`FlowForm` 领域方法不再赋 `UpdateTime` |
| D-13 | `FlowEventWait.Timezone` | 保存校验 + `POINT_IN_TIME` 换算 |
| D-14 | `JobSchedulerBootstrap` + `SchedulingOptions` | cron 时区化（低优先） |
| D-15 | `ExcelExporter` | 按 `Display:TimeZone` 转换 |
| D-16 | `frontend/admin/src/utils/date.ts` | 扩展 `parseDate/formatDate/toIsoString/dateColumn`，移除 `.tz()` |
| D-17 | 前端 15 个列表 data 文件 + 详情/相对时间 | 统一格式化 |
| D-18 | 前端搜索表单（5 处） | 区间参数改为 ISO 显式排他上界；OSS 改名 |
| D-19 | `tests/RuoYi.ArchTests/DateTimeArchitectureTests.cs`（新增） | 扫描源码禁止 `DateTime.Now/Today`、`DateTimeOffset.Now`；白名单随阶段清空 |
| D-20 | 测试 | 见 §7 |
| D-21 | `Attributes/CalendarDateAttribute.cs`（新增） | 日历日期标记（仅 `TestLeave` 使用） |
| D-22 | `SysMessageQueryHandlers.cs`、`Modules.Demo` 账单任务、`RuoYiJob`、`TestLeave.CurrentApplyCode` | 时间来源归一 |
| D-23 | `frontend/admin/build/vite/utils/date.ts` | 删除（死代码） |

---

## 5. 数据迁移

**不适用**：项目未发布，无存量数据。`db/` 下的种子脚本不含字面时间戳（已核实），CodeFirst 会按显式映射重建结构，无需迁移工具、无需停写窗口、无需回滚手册。

> 发布注意：由于存储基准变化，**后端与前端必须同批发布**；不存在「只发一端」的兼容形态。

---

## 6. 实施阶段与验收

### Phase 0：基线与门禁（先行）

- 落地 `DateTimeArchitectureTests`，存量文件登记白名单，随阶段递减至空。
- 冻结新增 `DateTime.Now/Today/DateTimeOffset.Now`。

**验收**：门禁可运行，白名单与 §4 清单一一对应。

### Phase 1：时钟与持久化（D-01/02/05/21）

- `TimeProvider` 注册；写/读 AOP；`[CalendarDate]` 生效。
- 单测（SQLite 内存库 + `FakeTimeProvider`）：
  - 插入实体 → `CreateTime.Kind==Utc`；
  - 读取实体 → `Kind==Utc`；
  - **读取 DTO 投影 → `Kind==Utc`**；
  - `TestLeave.StartDate/EndDate` 写入读出均保持 `Unspecified`。

**验收**：三种读取形态（实体 / DTO / 匿名对象）行为一致。

### Phase 2：接口契约（D-03/04/09/10/11/22）

- 转换器入/出改造；日志、登录、OSS、安装、代码生成去本地时钟。
- 集成测试 `DateTimePipelineTests`：
  - 带 `Z` 入参不二次偏移；无偏移入参保持浮空；
  - 出站 `DateTime`（UTC）以 `Z` 结尾；`Unspecified` 无偏移；`DateTimeOffset` 保留偏移；
  - `InstallPrecheckVo.ServerTime` 可被 `Date.parse` 正确还原。

**验收**：响应中不再出现「无偏移的业务时刻」；安装预检跨时区不误报。

### Phase 3：查询区间（D-06/07/08）

- 半开区间落地；OSS 参数名修正。
- 测试：结束日当天 23:59 的记录可查到；`endTime=2026-11-19` 含 11-19 全天。

**验收**：9 个列表与导出区间行为一致。

### Phase 4：前端（D-16/17/18/23）

- `parseDate/formatDate/toIsoString/dateColumn`；逐页替换；删除死代码。
- Vitest（`TZ=Asia/Shanghai` 与 `America/New_York` 两组）。

**验收**：`pnpm lint`、`typecheck`、`test:unit` 全绿；切换浏览器时区列表随之变化，日历日期不串天。

### Phase 5：调度与工作流（D-12/13/14）

- `TimeProvider` 替换工作流全部本地时钟；`FlowEventWait.Timezone` 生效；Quartz 时区化。
- `RuoYi.Modules.Workflow.Tests`：固定时钟下的超时/定时触发；`POINT_IN_TIME` 带时区换算。

**验收**：工作流测试全绿；时区配置有单测覆盖。

---

## 7. 测试与门禁

| 类型 | 用例 | 要点 |
|---|---|---|
| ArchTests | `DateTimeArchitectureTests` | 源码扫描 `DateTime.Now|DateTime.Today|DateTimeOffset.Now`；白名单只允许日志/测试；`UtcNow` 放行 |
| UnitTests | AOP / 转换器 / `QueryDateRange` | `FakeTimeProvider`；DST 时区；非法输入；日历字段不偏移 |
| IntegrationTests | `DateTimePipelineTests`；**更新 `JsonPipelineTests`** | 旧断言 `2026-01-02 03:04:05` 必须改为 ISO |
| Modules.Workflow.Tests | 定时/超时/时区 | 固定时钟，不依赖真实等待 |
| Frontend Vitest | `date.test.ts` 扩展 | 固定 `TZ`；UTC→本地、旧/浮空输入、日历日期、非法值返回 `''` |
| 回归 | 四套后端 + 前端三件套 | `dotnet test` ×4、`pnpm lint/typecheck/test:unit` |

**门禁文案（写入 `backend/AGENTS.md`）**：

- 业务代码禁止 `DateTime.Now/DateTime.Today/DateTimeOffset.Now`，统一 `TimeProvider`。
- 时刻列一律 UTC；日历列必须标注 `[CalendarDate]`。
- 时间序列化统一 ISO 8601：时刻带 `Z`/偏移，日历无偏移。
- 查询区间统一半开 `[begin, end)`。

---

## 8. 风险与对策

| 风险 | 等级 | 对策 |
|---|---|---|
| 写 AOP 把浮空日历值误判为 UTC | 中 | `[CalendarDate]` 排除；单测锁定 |
| 读 AOP 只覆盖实体、漏掉 DTO 投影 | 中 | Phase 1 强制三形态测试 |
| `UseNoneCommandParameter(true)` 下字面量格式差异 | 中 | AOP 归一 + 集成测试覆盖真实仓储路径 |
| `Unspecified` 业务时刻漏网 | 中 | 入站唯一规则 + Development 告警；ArchTests 收紧生产者 |
| Excel 导出时区期望不一致 | 低 | `Display:TimeZone` 配置化并写入文档 |
| 前端遗漏裸渲染列 | 中 | 逐文件清单（§4 D-17）+ code review 检查 |
| 工作流 `Timezone` 生效引入回归 | 中 | 先校验后计算；保留单测 |

---

## 9. 配置与代码骨架

### 9.1 新增配置节

```jsonc
"Display": {
  "TimeZone": "Asia/Shanghai"   // 仅 Excel / 文件名 / OSS 路径
},
"Scheduling": {
  "TimeZone": "Asia/Shanghai"   // Quartz cron 解释时区（低优先）
}
```

> 不新增 `Time:LegacyInputZone` / `Time:Storage`：无兼容分支，存储基准由代码保证。

### 9.2 关键骨架

```csharp
// Attributes/CalendarDateAttribute.cs —— 纯标记
[AttributeUsage(AttributeTargets.Property)]
public sealed class CalendarDateAttribute : Attribute;

// SharedKernel/Utils/QueryDateRange.cs
public readonly record struct QueryDateRange(DateTime? BeginUtc, DateTime? EndExclusiveUtc)
{
    public static QueryDateRange Parse(string? begin, string? end)
    {
        var b = DateUtils.TryParseDateTime(begin);
        var e = DateUtils.TryParseDateTime(end);
        // 纯日期上界 → 次日 00:00（半开）
        return new(b?.Value, e is { IsDateOnly: true, Value: var d } ? d.AddDays(1) : e?.Value);
    }
}
```

```csharp
// 领域方法：时间由调用方传入
public static FlowEventWait Create(..., DateTime nowUtc)
```

### 9.3 文档同步

- `backend/AGENTS.md`：新增「时间与时钟」小节（§7 门禁文案），并把全局 JSON 描述中的 `yyyy-MM-dd HH:mm:ss` 改为 ISO 8601。
- `workflow-remediation-plan.md` §8：改为「按节点 `Timezone` 换算，未配置回退 `Scheduling:TimeZone`」。
- `dotnet10-migration-plan.md`：补充「日期时区契约已升级为 ISO 8601」。
- `install-wizard-prd.md`：时钟校验口径改为「浏览器与服务器 UTC 偏差」。

---

## 10. 交付物清单

1. 后端：`TimeProvider` 接线、读写 AOP、转换器、区间帮助类、`[CalendarDate]`、调度/工作流改造、门禁测试。
2. 前端：`utils/date.ts` 收敛、15 个列表格式化、搜索区间参数、相对时间修正、单测、删除死代码。
3. 测试：ArchTests 门禁 + 单测/集成/模块测试 + 前端 Vitest，并修正 `JsonPipelineTests` 旧断言。
4. 文档：本方案、AGENTS 约定、工作流与安装 PRD 口径更新。

---

## 11. 实施记录（2026-11-19）

### 11.1 已完成

| 阶段 | 落地内容 |
|---|---|
| Phase 1 | `TimeProvider.System` 注册；`UtcAop`（写归一/读标 Kind/跳过 `[CalendarDate]`）；`AuditAop` 改用 `TimeProvider`；`CalendarDateAttribute`；`DateUtils.TryParseDateTime/EnsureUtc`（删除无用的 `GetTodayHour`） |
| Phase 2 | JSON 转换器改为 ISO 契约（Utc 带 Z / 浮空无后缀 / DateTimeOffset 保留偏移）；`RuoYiJsonOptions.Create()` 去参数；`OperLogMiddleware`、5 个登录策略、`RegisterCommands`、`SysOssCommands`、`GenCodeRenderer`、安装链路、`SysMessageQueryHandlers`、Demo 账单任务、`RuoYiJob` 去本地时钟；登录成功回写 `sys_user.login_ip/login_date`（`LoginRecordWriter`） |
| Phase 3 | `QueryDateRange`（半开区间 + 纯日期上界 +1 天）；9 个列表 Controller 去私有 `ParseDate`；读模型 `<=` 全部改 `<`；OSS 前端参数改回 `beginTime/endTime` |
| Phase 4 | `utils/date.ts` 收敛为 `parseDate/formatDate/formatDateTime/dateCell/dayCell/toIsoString/toDayRangeParam`，移除 `.tz()`；删除死代码 `build/vite/utils/date.ts`；20 个时间列加格式化；6 个搜索表单改用 `toDayRangeParam`；用户详情相对时间与登录时间修正；请假单按日历日期提交 |
| Phase 5 | 工作流引擎/命令/仓储/定时启动全部改用 `TimeProvider`；`FlowForm` 领域方法去时间赋值；`FlowEventWait.Timezone` 对 `POINT_IN_TIME` 生效并校验；Quartz `Scheduling:TimeZone` + `InTimeZone` |

### 11.2 实施中发现并修正的两点

1. **DTO 投影不会带实体特性**：`AuditDataReader` 的 `Property` 是目标 DTO 属性，必须在 DTO 上同样标注 `[CalendarDate]`，否则日历字段会被误标 UTC。
2. **STJ 默认编码器会把偏移中的 `+` 转义为 `\u002B`**：JSON 解析后仍为 `+08:00`，前端 `Date.parse` 不受影响；测试按转义后的形态断言。

### 11.3 验证结果

- 后端：`dotnet build RuoYi.Net.slnx` 0 error；ArchTests 37、UnitTests 333、Modules.Demo.Tests 22、Modules.Workflow.Tests 250、离线 IntegrationTests 103 全绿。
- 前端：`pnpm typecheck`、`pnpm lint`（0 error）、`pnpm test:unit`（245）全绿。

### 11.4 复核补充修正（2026-11-19 第二轮）

| 项 | 修正 |
|---|---|
| 工作流时区回退 | `POINT_IN_TIME` 未配置节点时区时回退 `Scheduling:TimeZone`（`WorkflowNodeEventConfig.ToWait/ToStartWait` 接收默认时区）；复活等待行同样按 `FlowEventWait.Timezone` → 回退解析，避免复活后排期与创建时不一致 |
| 工作流任务查询区间 | `FlowTaskController` 改收 ISO 字符串并按 UTC 半开区间解析（纯日期上界 +1 天）；读模型 `<=` 全部改 `<` |
| JSON 数字时间 | 入站数字按 Unix 毫秒转 UTC（`DateTime` / `DateTimeOffset` 两条路径） |
| 前端遗漏列 | 用户详情「创建时间」、办理人选择弹窗「创建时间」改为统一格式化，避免裸渲染 ISO 串 |
| 前端单测 | `date.test.ts` 固定 `Asia/Shanghai`，新增 UTC→+8 展示、`America/New_York` 不串天、区间显式 UTC 断言 |
| 工作流单测 | 新增 `POINT_IN_TIME` 时区换算、`Scheduling:TimeZone` 回退、夏令时/冬令时换算用例 |
| 配置 | `appsettings.json` 显式落地 `Display:TimeZone` 与 `Scheduling:TimeZone` |
| 文档同步 | `backend/AGENTS.md` 全局 JSON 描述改 ISO 8601；`workflow-remediation-plan.md` §6/§8 时区口径；`dotnet10-migration-plan.md` §5.4；`install-wizard-prd.md` 时钟校验口径 |

### 11.5 合并新代码后复核（2026-11-19 第三轮）

本轮合并引入契约门禁（`RuoYi.ContractTests`）、XSS/限流/clientid 中间件、SMS、S3 存储、工作流拿回与跨栈回调等；复核中修复：

| 项 | 修正 |
|---|---|
| 黄金报文契约冲突 | `GoldenPayloadTests` 与 `Baselines/golden-payloads.json` 仍按源端 `yyyy-MM-dd HH:mm:ss` 断言，与 ISO 8601 契约冲突 → 改为 `2026-11-19T10:30:05.000`（Kind=Unspecified 浮空无偏移） |
| clientid 路径校验 | `ClientIdCheckMiddleware` 在 `access_path` 越权分支缺少 `return`，写出拒绝响应后仍会执行下游端点（二次写响应）→ 补齐短路，并加测试断言 `next` 未被调用 |
| 回调幂等一致性 | `WorkflowCallbackCommandHandler` 先 SETNX 再回写；回写抛异常导致事务回滚时幂等键残留，重投会被误判重复而丢事件 → 异常路径释放幂等键并加回归用例 |
| XSS 分块绕过 | JSON 清洗依赖 `Content-Length`，`Transfer-Encoding: chunked`（长度未知）直接跳过 → 改为有界流式读取，超 `MaxBodyBytes` 才跳过；加分块清洗用例 |
| OSS 配置轮换 | `OssProviderResolver` 配置指纹未包含 `SecretKey`，仅轮换密钥时仍复用旧客户端 → 指纹纳入密钥 |
| 本地化默认文化 | `RequestLocalization` 忽略 `Localization:DefaultCulture`（固定取支持列表首项）→ 按配置设置默认文化并保证其在支持列表内 |
| 连接串一致性 | 合并误把 MySQL 默认密码改为本地值 `letmein`，与仓库文档 `root/root` 不一致 → 恢复 `root` |
| 验证结果 | 架构 37、契约 20、单测 352、Demo 22、工作流 263、离线集成 131 全绿；前端本轮未改动 |


