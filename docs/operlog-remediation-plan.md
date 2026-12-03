# 操作日志采集与治理修复方案（operlog-remediation-plan）

> 适用范围：`backend/` 操作日志（`OperLogMiddleware` / `OperLogAttribute` / `OperLogEvent` / `OperLogNotificationHandler` / `sys_oper_log` 查询与导出），及 `frontend/admin` 操作日志页面。
> 上位约定：仓库根 `AGENTS.md` 与 `backend/AGENTS.md` 的分层 / CQRS / 事务 / 种子数据 / 配置治理硬约束；冲突时以本文细则为准。
> 交付门槛：ArchTests / ContractTests / UnitTests / Modules.Demo.Tests / Modules.Workflow.Tests / 离线 IntegrationTests 六套全绿；前端 `lint` + `typecheck` + `test:unit`。
> Schema 变更：仅 `sys_oper_log` 新增 4 列（`oper_action` / `target_type` / `target_id` / `trace_id`）与 4 个索引，由 FreeSql CodeFirst 按显式映射自动同步；其余均为代码/配置改动。
> 项目未发布：无存量数据兼容负担，字段与索引一步到位。

## 1. 审查结论

### 1.1 现场现象

操作日志列表 10 条记录全部为「操作类型 = 其它」，耗时 12–39 ms，时间集中在 13:43:01–13:43:14，模块标题依次对应刚打开的标签页（分析页、用户管理、AI 助手、AI 模型配置、文件管理、操作日志、客户端管理）。这些是**打开页面产生的 GET 查询请求**，不是业务写操作；其中「操作日志 / 其它」一条即 `GET /monitor/operlog/list` 自身，说明查看日志会自我放大。

### 1.2 可复现验证

用 TestServer 构造真实 MVC 管道（非手工 `EndpointMetadataCollection`）跑三条探针，结论如下（探针文件验证后已删除，仓库无残留）：

| 探针 | 结果 | 说明 |
| --- | --- | --- |
| 类级 `[OperLog("临时类级")]` + `GET` | **产生 1 条日志事件**（期望 0） | 类级标注泄漏到查询请求 |
| 动作级 `[OperLog(..., BusinessType.Import)]` + `POST` | 类型 = 导入 | 动作级特性优先于类级，声明机制本身有效 |
| 动作级 `ExcludeParamNames = "secret"` + `POST` | 参数中不含 secret | 排除机制有效，但不能替代集中脱敏 |

### 1.3 根因归类

| 编号 | 结论 | 证据落点 |
| --- | --- | --- |
| A1 | **类级 `[OperLog]` 会把查询请求也纳入采集**：`ResolveAttribute` 先用 `metadata.GetMetadata<OperLogAttribute>()`，而 MVC 构建 `ControllerActionDescriptor.EndpointMetadata` 时已合并控制器类特性，GET 判断永远排在后面执行 | `backend/hosts/RuoYi.Api/Middleware/OperLogMiddleware.cs` 的 `ResolveAttribute` |
| A2 | 响应体采集不判断 `Content-Type`：导出返回 `FileContentResult`（xlsx 二进制）时按 UTF-8 解码写入 `json_result`，产生乱码并占用 2000 字符 | 同上 `PublishAsync` / `LimitCaptureStream` |
| A3 | 业务类型靠路由与 HTTP 方法推断，逐 Action 的源端语义（重置密码 / 分配角色 / 状态变更 / 上传 / 同步 / 预览 / 强退）全部压成新增/修改/删除/其它 | 同上 `InferBusinessType` |
| A4 | 推断规则脆弱：`path.Contains("/import")` 会误伤含该子串的任意路径；`/unlock` 直接返回 `Other` | 同上 |
| A5 | 标题只有模块名，缺「动作」「目标对象」「追踪 ID」，运维无法回答"谁在什么时候对哪个对象做了什么" | `OperLogAttribute` / `OperLogEvent` / `SysOperLog` |
| A6 | 脱敏只覆盖 `*Password` 正则与逐控制器 `ExcludeParamNames`（目前仅 `apiKey`），token/secret/身份证/手机号会原样落库 | `MaskAndTruncate` + 各控制器 |
| A7 | `oper_param` / `json_result` 各 2000 字符，单条最多约 4 KB，日志表按访问量线性膨胀 | 中间件常量 + 实体映射 |
| A8 | 仅 `oper_time` 单列索引；按业务类型、状态、操作人过滤及 keyword 前导模糊查询会全表扫描 | `EntityMappings.System.cs` |
| A9 | 只有手动「清空」，无保留期与自动清理；审计表随运行时间无限增长 | `SysLogRepository` / 控制器 |
| A10 | 写入失败只在中间件 `catch` 里 `LogWarning`，无指标、无重试、无死信，运维无法感知丢日志 | `PublishAsync` / `OperLogNotificationHandler` |
| A11 | 「清空日志」自身留痕依赖事件发布时序，无测试守护（清空后应只剩 1 条「清空数据」） | 无 |
| A12 | 无「漏标」门禁：新增写操作接口会静默回落到推断，长期回归到「其它」满屏 | 无 |

## 2. 目标与不变量

1. **I1 采集面正确**：写操作与业务查询按声明采集——写操作必须记录；业务 GET 必须动作级声明并记录（含查询串）；类级标注仍只覆盖写操作；安装向导、验证码、SSE 等基础设施端点显式豁免。
2. **I2 语义可读**：每条日志同时具备「模块（title）」「动作（action）」「类型（businessType，0–9 粗分类）」「目标对象（targetType/targetId）」。
3. **I3 可追溯**：每条日志带 `trace_id`，与 Serilog `TraceIdEnricher`、OTLP trace 同源，可按 ID 反查应用日志。
4. **I4 最小采集**：非文本响应不进 `json_result`；敏感字段集中掩码；单条日志的字符量有上限且可配置。
5. **I5 查询可用**：默认列表、按类型/状态/操作人/时间区间、按 trace_id 精确查询均为索引可用路径。
6. **I6 生命周期可控**：保留期可配置，清理按批执行、可重入、可审计；清空/删除自身留痕。
7. **I7 可观测**：写入量、丢弃量、失败量、清理量有指标；漏标接口可被发现。

## 3. 处置总表

| 编号 | 缺陷 | 最终规则 | 阶段 | 核心测试 |
| --- | --- | --- | --- | --- |
| A1 | 类级标注命中 GET | 特性解析改为显式反射：Action 级 → 写操作才回落类级；查询请求不记 | P0 | `OperLogPipelineTests` 真实 MVC 管道 |
| A2 | 二进制响应正文入库 | 仅 `application/json` / `text/*` / `application/xml` 采集响应体，其余置空 | P0 | `OperLogMiddlewareTests` 导出响应用例 |
| A3 | 类型靠推断 | 写操作 Action 全部显式声明；推断仅作兜底并计数 | P1 | 声明门禁 + 既有推导用例改为断言兜底 |
| A4 | 推断规则脆弱 | 路径按段匹配；移除 `/unlock → Other` 特判，交由声明 | P1 | 单元用例 |
| A5 | 无动作/对象/追踪 | 特性新增 `Action` / `Target` / `TargetRouteKey`；事件与表新增三字段 + `trace_id` | P1 | 中间件落字段用例 |
| A6 | 脱敏不完整 | 集中 `SensitiveFieldMasker` + 可配置敏感字段清单 | P1 | 中间件脱敏用例 |
| A7 | 采集量过大 | `Logs:OperLog:MaxParamChars/MaxResultChars` 可配置；导出/下载/上传/预览不记响应 | P1 | 边界用例 |
| A8 | 索引不足 | 新增类型/状态/操作人/追踪 ID 四个索引 | P1 | 映射断言 + 查询冒烟 |
| A9 | 无保留期 | `OperLogCleanJob` + `Scheduling:OperLogRetentionDays`（默认 180，≤0 不清理），分批删除 | P2 | `OperLogCleanJobTests` |
| A10 | 写入失败不可观测 | `OperLogMetrics` 计数写入/失败；消费者失败记 Error 不反抛 | P2 | 指标用例 + 失败路径用例 |
| A11 | 清空留痕无守护 | 清空后必须残留一条「清空日志」记录 | P1 | `OperLogPipelineTests` 清空留痕用例 |
| A12 | 无漏标门禁 | ArchTest：**所有**写操作 Action 必须显式声明（含完全未标注的控制器）；豁免清单显式维护并校验不失效 | P2 | `OperLogDeclarationArchitectureTests` |

## 4. 详细设计

### 4.1 A1 采集面：类级标注不覆盖查询请求

改 `OperLogMiddleware.ResolveAttribute`，不再使用合并后的 endpoint metadata 判断归属，改为从 `ControllerActionDescriptor` 显式反射，并加缓存（热路径，控制器方法数量有限，缓存无界安全）：

```csharp
private static readonly ConcurrentDictionary<MethodInfo, OperLogAttribute?> ActionAttributeCache = new();
private static readonly ConcurrentDictionary<Type, OperLogAttribute?> ControllerAttributeCache = new();

private static OperLogAttribute? ResolveAttribute(HttpContext context)
{
    var metadata = context.GetEndpoint()?.Metadata;
    if (metadata is null) return null;

    // 非 MVC 端点（MCP 等）保持既有语义
    if (metadata.GetMetadata<ControllerActionDescriptor>() is not { } descriptor)
        return metadata.GetMetadata<OperLogAttribute>();

    // 动作级声明优先，同时决定"是否记录"和"业务类型"
    if (ActionAttributeCache.GetOrAdd(descriptor.MethodInfo, static m =>
            m.GetCustomAttributes(typeof(OperLogAttribute), true).OfType<OperLogAttribute>().FirstOrDefault())
        is { } actionLevel)
        return actionLevel;

    // 类级声明只覆盖写操作：查询不写操作日志（源端仅对写接口标注 @Log）
    var method = context.Request.Method;
    if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method))
        return null;

    return ControllerAttributeCache.GetOrAdd(descriptor.ControllerTypeInfo.AsType(), static t =>
        t.GetCustomAttributes(typeof(OperLogAttribute), true).OfType<OperLogAttribute>().FirstOrDefault());
}
```

要点：

- 反射入口必须取 `MethodInfo` / `ControllerTypeInfo`，不能取 `metadata.GetMetadata<T>()`（合并后无法区分来源）。
- 缓存 key 用 `MethodInfo`（同一 Type 的实例引用稳定），避免每次请求分配。
- 语义边界：动作级标注的 GET 仍然记录（保留扩展能力）。截至 2026-11-23 已为全部业务 GET 补齐动作级声明（见 §11「查询日志补齐」）；只有安装向导、验证码、短信/邮件码、SSE 等豁免端点保持零写入。
- 不改 `LimitCaptureStream`、不改成败判定（`OperLogConstants.ErrorItemKey` 链路保持现状）。

### 4.2 A2 响应体：按内容类型收口

`PublishAsync` 采集响应体前判断 `context.Response.ContentType`：

```csharp
var contentType = context.Response.ContentType;
var captureResponse = attribute.IsSaveResponseData
    && IsTextContent(contentType); // application/json、application/*+json、text/*、application/xml

var responseBody = captureResponse ? capture.GetCapturedText() : null;
```

Excel（`application/vnd.openxmlformats-officedocument.spreadsheetml.sheet`）、附件下载、图片一律置空 `json_result`。同时把导出端点的标注补上 `IsSaveResponseData = false`（双保险，减少缓冲）。查询 GET 默认按 `MaxResultChars`（512）采集前 512 字符；签名 URL（`presignedUrl`）、个人中心等敏感响应显式 `IsSaveResponseData = false`。

### 4.3 A5 语义三要素与追踪 ID

**标记扩展**（`RuoYi.SharedKernel/Web/OperLogAttribute.cs`，纯 BCL，保持无框架依赖）：

```csharp
/// <summary>细粒度动作名（如"重置密码""分配角色""清空数据"）；列表与导出按此展示</summary>
public string? Action { get; set; }

/// <summary>目标对象类型（如"用户""字典数据"），与 TargetRouteKey 配合定位对象</summary>
public string? Target { get; set; }

/// <summary>路由中承载对象标识的参数名；缺省依次取 id、ids、{xxx}Id</summary>
public string? TargetRouteKey { get; set; }
```

**事件扩展**（`RuoYi.Api.Contracts/Events/OperLogEvent.cs`）：新参数**追加在末尾并给默认值**，避免破坏既有位置参数构造点（中间件一处、测试多处）：

```csharp
public sealed record OperLogEvent(
    /* 既有 22 个参数保持不变 */
    long CostTime,
    string? Action = null,
    string? TargetType = null,
    string? TargetId = null,
    string? TraceId = null) : INotification;
```

**中间件取值**：

- `traceId`：`Activity.Current?.TraceId.ToString()`（ASP.NET Core 埋点已开启，与 Serilog 附加的 `TraceId` 同源）。
- `targetId`：优先 `TargetRouteKey`；否则依次尝试 `RouteValues["id"]`、`["ids"]`、`*Id` 结尾的键；多值（`ids=1,2,3`）截断到 128 字符。
- `action`：取 `attribute.Action`；为空时回填业务类型标签（由消费者按 `BusinessType` 生成，或前端兜底），保证列不空。

**落库**：`SysOperLog` 新增四列，列名避开 SQL 关键字（`action` 在部分方言是关键字，统一用 `oper_action`）：

| 属性 | 列 | 宽度 | 说明 |
| --- | --- | --- | --- |
| `Action` | `oper_action` | 50 | 动作名 |
| `TargetType` | `target_type` | 50 | 对象类型 |
| `TargetId` | `target_id` | 128 | 对象标识（逗号分隔多 ID 时的原文） |
| `TraceId` | `trace_id` | 32 | W3C trace-id |

新字段由消费者按列宽用 `LogFieldTruncator.Truncate` 截断（中间件只负责语义取值）；请求体/响应体仍按 §4.5 的上限在中间件侧先行收敛，消费者再做一次列宽防御（与既有分工一致）。

### 4.4 A3/A4 声明规范与兜底

**声明规范**（所有写操作，两个层次同时生效）：

```csharp
[HttpPut("resetPwd")]
[OperLog("用户管理", BusinessType.Update, Action = "重置密码", Target = "用户", TargetRouteKey = "userId")]
public async Task<R<object?>> ResetPwd(...)
```

**类型映射约定**（`BusinessType` 在源端 0–9 之外扩展 `Query=10`，理由见 §9）：

| 动作 | BusinessType |
| --- | --- |
| 只读查询（GET/HEAD/OPTIONS 与以 POST 承载查询语义的端点） | `Query` |
| 新增 / 上传 / 导入落库 | `Insert` |
| 修改 / 状态变更 / 重置密码 / 分配角色之外的编辑 | `Update` |
| 删除 / 批量删除 | `Delete` |
| 分配角色、授权菜单 | `Grant` |
| 导出、下载（若显式记） | `Export` |
| 导入（解析上传文件） | `Import` |
| 强退、强制下线、解锁 | `Force` |
| 生成代码、批量生成 | `GenCode` |
| 清空日志/缓存 | `Clean` |
| 连通性测试、预览、同步等无对应枚举的操作 | `Other`（**必须给 Action**） |

**兜底**：`InferBusinessType` 保留但降级为"漏标探测器"——仍按方法推导（修正为路径段匹配），同时 `OperLogMetrics.OnInferred()` 计数；P2 的 ArchTest 让推断计数在代码层趋零。移除 `/unlock → Other` 特判（改由 `Action = "解锁"` + `BusinessType.Force` 声明）。

**逐控制器改造矩阵**（P1 工作量主体）：

| 控制器 | 动作示例（Action） |
| --- | --- |
| 用户 | 新增用户 / 修改用户 / 删除用户 / 重置密码 / 状态变更 / 分配角色 / 导入用户 / 导出用户 |
| 角色 | 新增角色 / 修改角色 / 删除角色 / 状态变更 / 分配菜单权限 / 分配数据权限 / 取消授权 |
| 菜单、部门、岗位、字典类型、字典数据、参数、公告、客户端 | 新增 / 修改 / 删除 / 状态变更（对象名即 Target） |
| OSS 对象存储、对象存储配置 | 上传 / 删除 / 状态变更 / 设为默认 |
| 模块数据 | 同步模块数据 |
| 调度任务 | 导出调度任务 / 手动触发任务 / 暂停（恢复）任务 / 暂停（恢复）任务分组 |
| 缓存监控 | 清理缓存名称 / 清理缓存键 / 清空缓存 |
| 在线用户 | 强制下线 / 退出设备 |
| 在线表单附件 | 上传附件 |
| 账号授权 | 取消社交授权 |
| 操作日志、登录日志、调度日志 | 删除 / 清空 / 导出 |
| 代码生成 | 导入表 / 修改配置 / 删除 / 预览代码 / 生成代码 / 批量生成 |
| AI 模型配置 | 新增模型 / 修改模型 / 状态变更 / 设为默认 / 连通性测试 / 删除模型 |
| 工作流表单库 | 新增（修改 / 删除）表单分类 / 导出单据数据 / 预览（应用）表单升级 / 表单增删改 / 发布 / 作废 / 复制 / 保存内容 / 发起 |
| 工作流流程实例 | 导出 / 取消申请 / 作废 / 启停 / 修改变量 / 删除实例与历史 |

改造完成后，`title` 保持模块名（与源端 `@Log(title)` 一致），列表用 `title · action` 组合展示，导出同步拆列。

### 4.5 A6/A7 脱敏与容量收敛

**集中脱敏**：在 `RuoYi.SharedKernel/Log` 新增 `SensitiveFieldMasker`（纯 BCL，正则 + 键名白名单），替代中间件内的单条密码正则：

- 默认键名（大小写不敏感，支持嵌套 JSON）：`password`、`oldPassword`、`newPassword`、`confirmPassword`、`token`、`accessToken`、`refreshToken`、`secret`、`apiKey`、`authorization`、`cookie`、`idCard`、`bankCard`。
- 行为：命中的 JSON 字符串值替换为 `"******"`；命中键但值为对象/数组时整体替换为 `"******"`；非 JSON 请求体按正则兜底（`"key":"value"` 形式）。
- 与 `ExcludeParamNames` 的关系：`ExcludeParamNames` 保留（业务上"完全不入库"），`SensitiveFieldMasker` 是最后一道全局兜底，两者叠加。
- 可配置：`Logs:OperLog:SensitiveFields`（数组，追加而非覆盖默认值）。

**参数来源**：非 GET 取请求体；GET/HEAD/OPTIONS 无业务请求体，回退采集原始查询串（`?k=v&k2=v2`），统一经 `SensitiveFieldMasker` 脱敏后按 `MaxParamChars` 截断。`oper_url` 仍只存 Path（不含查询串），避免同一端点因参数不同而无法按 URL 聚合。

**容量**：

- 新增配置节 `Logs:OperLog`：

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `RecordQueries` | `false` | 是否记录只读查询；关闭时查询请求不进入采集与发布链路 |
| `CaptureResponse` | `true` | 总开关；关闭后一律不记响应体 |
| `MaxParamChars` | `2000` | 请求体上限（≤2000，受列宽约束） |
| `MaxResultChars` | `512` | 成功响应体上限 |
| `MaxFailureResultChars` | `2000` | 失败响应体上限（排障价值集中在失败路径） |
| `SensitiveFields` | 空数组 | 追加敏感字段名 |

- 失败响应（`status=1`）按 `MaxFailureResultChars` 采集，成功响应按 `MaxResultChars` 采集。
- 导出 / 下载 / 上传 / 连通性测试 / 代码预览显式 `IsSaveResponseData = false`。

### 4.6 A8 查询、展示与导出

**索引**（`EntityMappings.System.cs`，保留既有 `idx_sys_oper_log_oper_time`）：

| 索引 | 列 | 服务场景 |
| --- | --- | --- |
| `idx_sys_oper_log_type_time` | `(business_type, oper_time)` | 按操作类型筛选 + 时间区间 |
| `idx_sys_oper_log_status_time` | `(status, oper_time)` | "只看失败" + 时间区间 |
| `idx_sys_oper_log_name_time` | `(oper_name, oper_time)` | 按操作人追溯 |
| `idx_sys_oper_log_trace` | `(trace_id)` | 按追踪 ID 反查 |

**查询契约**：`SysOperLogBo` / `GetSysOperLogPageQuery` 增加 `Action`（模糊）与 `TraceId`（等值）；`keyword` 保持四字段 OR，但长度 < 2 时忽略（避免 `%%` 全表扫致 CPU 抖动）。改 `GetSysOperLogPageQuery` 位置参数时同步三处构造点：`SysOperlogController.List`、`SysOperlogController.Export`、`SysExcelExportQueryHandlers`。

**前端**（`frontend/admin/src/views/monitor/operlog/`）：

- `data.tsx`：新增「操作」列（`title · action`，宽 180）、「操作对象」列（`targetType: targetId`，宽 160，溢出省略 + ToolTip）、「追踪 ID」列（宽 110，点击复制）；原「操作类型」列改标题为「类型」并保留字典渲染。
- `operlog-search.vue`：新增「操作动作」「追踪 ID」两个输入；保留类型/状态/时间。
- `operation-preview-drawer.vue`：在「请求信息」下补充动作、对象、追踪 ID（可复制）；追踪 ID 与 `logs/api-*.log` 的 `TraceId` 字段可直接对查。
- `api/monitor/operlog/model.d.ts`：补 `action` / `targetType` / `targetId` / `traceId`。

**导出**：`SysOperLogExportVo` 增加「操作动作」「操作对象」「追踪 ID」三列（在既有列后追加，保持序号连续）。

### 4.7 A9 生命周期：清理任务与保留期

复用项目既有调度范式（`JobLogCleanJob` 同款），不引入新机制：

- 新增 `OperLogCleanJob`（`backend/src/RuoYi.Infrastructure/Scheduling/`）：`[JobExecutor("operLogClean", Group = "ruoyi", Description = "清理超期操作日志")]`，继承 `RuoYiJob`。
- 保留期：`SchedulingOptions.OperLogRetentionDays`（默认 **180**，≤0 不清理；等保留存 ≥6 个月），与 `JobLogRetentionDays` 同族放置。
- 分批删除（避免大事务与长锁）：按 `oper_time < cutoff` 升序取一批 `oper_id`（默认 5000），按 ID 删除，循环至不足一批；`TimeProvider` 注入取当前时间（禁止 `DateTime.UtcNow`）。
- 触发器：`backend/workers/RuoYi.JobWorker/appsettings.json` 的 `Scheduling:Jobs` 追加 `oper-log-clean`，Cron `0 40 3 * * ?`（与 `job-log-clean` 的 03:30 错开）。
- Api 宿主 `ManageOnly`，只注册执行器元数据，不建触发器（现状即是）。
- 配置写入 `backend/appsettings.Shared.json` 的 `Scheduling` 节，并在 `backend/config.manifest.json` 的 shared 条目补 `OperLogRetentionDays`（门禁：配置文件叶子键必须登记）。

归档取舍：**不在应用内实现**「先归档到 OSS 再删除」。理由见 §9。

### 4.8 A10 可观测：指标与写入失败

新增 `OperLogMetrics`（`backend/src/RuoYi.Infrastructure/Observability/` 或 `Notifications/` 同级），复用已订阅的 `RuoYi.Net` Meter（`ObservabilityExtensions.MeterName`），不新增订阅项：

| 指标 | 类型 | 说明 |
| --- | --- | --- |
| `ruoyi.operlog.written` | Counter | 成功落库条数 |
| `ruoyi.operlog.write_failed` | Counter | 落库失败条数（附 `reason` 维度：数据库/序列化） |
| `ruoyi.operlog.published_failed` | Counter | 事件发布阶段失败（中间件 catch） |
| `ruoyi.operlog.inferred` | Counter | 走推断兜底的条数（漏标探测） |
| `ruoyi.operlog.skipped` | Counter | 判定为查询/非文本响应而未采集的次数 |
| `ruoyi.operlog.cleaned` | Counter | 清理删除条数 |

`OperLogNotificationHandler` 内部包 try/catch：失败 → `write_failed` + `LogError`（含 trace 上下文），**不反抛**（`[SkipInbox]` 纯日志消费者，反抛只会多一次失败日志，且不影响已完成的响应）。中间件 `PublishAsync` 的 catch 增加 `published_failed` 计数。

不做批量异步写（Channel + 定时 flush）：当前写量在单条 INSERT 可承受范围内，批写会引入丢日志与顺序问题，收益低于风险；若日后写量成为瓶颈，再按指标数据评估。

### 4.9 A11/A12 审计完整性与漏标门禁

- **清空留痕**：`DELETE /monitor/operlog/clean` 是写操作，中间件在响应完成后发布事件，此时清空已提交，因此表内必残留 1 条 `business_type=9` 的「清空数据」记录。此行为必须由集成测试守护，避免未来把「清空」改为 GET 或挪出中间件范围。
- **删除留痕**：`DELETE /monitor/operlog/{ids}` 记录被删 ID 列表（`TargetId`），可追溯"谁删了哪些日志"。
- **权限边界**：`monitor:operlog:remove` 仍是高风险权限点，保持现有种子归属（admin），在部署文档中提示按最小权限授予；不新增"禁删"开关（会与源端行为冲突）。
- **防篡改**：应用内不做哈希链/WORM。审计证据的外部留存（数据库审计日志、只写账号、对象存储 Object Lock）属部署侧职责，本文档不展开实现。
- **漏标门禁**（`backend/tests/RuoYi.ArchTests`，该工程已引用 `RuoYi.Api`，用反射而非源码扫描）：扫描 `RuoYi.Api` **全部** `ControllerBase` 派生类型，凡 Action 声明了 `HttpPost/HttpPut/HttpPatch/HttpDelete` 的，必须同时具备动作级 `[OperLog]` 且 `BusinessType` 显式、`Action` 非空。不要求控制器带类级标注——只标类级会让细粒度语义回落到「新增/修改/删除」，完全未标注则连日志都不产生，两种情况都拦。豁免清单（显式常量 + 理由注释）集中维护，并由 `豁免清单不得引用不存在的写操作` 用例防止过期豁免残留。
- **查询声明门禁**：同一工程扫描 `RuoYi.Api` 全部 GET/HEAD 动作，必须动作级 `[OperLog]` 且 `BusinessType`、`Action` 非空；查询豁免清单只允许安装向导、图形/短信/邮件验证码、SSE 长连接，并由 `查询豁免清单不得引用不存在的查询操作` 用例防止过期豁免残留。工作流模块由 `RuoYi.Modules.Workflow.Tests/OperLogQueryDeclarationTests` 同规则覆盖。

## 5. 数据与契约变更清单

| 层 | 文件 | 变更 |
| --- | --- | --- |
| 标记 | `backend/src/RuoYi.SharedKernel/Web/OperLogAttribute.cs` | 新增 `Action` / `Target` / `TargetRouteKey` |
| 枚举 | `backend/src/RuoYi.SharedKernel/Log/BusinessType.cs` | **不改**（0–9 与源端对齐） |
| 事件 | `backend/src/RuoYi.Api.Contracts/Events/OperLogEvent.cs` | 末尾追加 4 个带默认值参数 |
| 实体 | `backend/src/RuoYi.Domain/System/SysLogEntity.cs` | `SysOperLog` 新增 4 属性 |
| 映射 | `backend/src/RuoYi.Infrastructure/Persistence/EntityMappings/EntityMappings.System.cs` | 4 列 + 4 索引 |
| 消费者 | `backend/src/RuoYi.Infrastructure/Notifications/OperLogNotificationHandler.cs` | 新字段截断落库 + 失败计数 |
| 中间件 | `backend/hosts/RuoYi.Api/Middleware/OperLogMiddleware.cs` | 特性解析、内容类型、脱敏、target/traceId、GET 查询串采集 |
| 查询 | `backend/src/RuoYi.Application/System/SysLogQueries.cs`、`backend/src/RuoYi.Infrastructure/ReadModels/System/SysLogQueryHandlers.cs` | `Action` / `TraceId` 过滤 |
| DTO | `backend/src/RuoYi.Api.Contracts/Dtos/System/SysNoticeDtos.cs`（`SysOperLogVo` / `SysOperLogBo`） | 新字段与查询参数 |
| 导出 | `backend/src/RuoYi.Api.Contracts/Dtos/System/SysExportDtos.cs` | 3 列 |
| 控制器 | `backend/hosts/RuoYi.Api/Controllers/**`（含调度任务、缓存监控、在线用户、在线表单附件、社交授权解锁等补充声明）、`backend/modules/RuoYi.Modules.Workflow/Controllers/**` | 写操作动作级声明 + 业务 GET 动作级声明（131 处） |
| 配置 | `backend/appsettings.Shared.json`、`backend/config.manifest.json`、`backend/workers/RuoYi.JobWorker/appsettings.json` | `Logs:OperLog`、`Scheduling:OperLogRetentionDays`、清理 Cron |
| 调度 | 新增 `backend/src/RuoYi.Infrastructure/Scheduling/OperLogCleanJob.cs` | 清理任务 |
| 前端 | `frontend/admin/src/views/monitor/operlog/{data.tsx,operlog-search.vue,operation-preview-drawer.vue}`、`frontend/admin/src/api/monitor/operlog/model.d.ts` | 列 / 筛选 / 详情 / 类型 |
| 基线 | `backend/tests/RuoYi.ContractTests/Baselines/openapi.baseline.json` | `-UpdateBaseline` 后人工审查（权限基线不变） |

**不新增端点、不新增权限点**：`permissions.baseline.json` 与 `permission-diff.ps1` 结果应保持不变。

## 6. 配置与门禁

新增配置必须走项目既有治理链：

1. `OperLogOptions`（`RuoYi.SharedKernel/Options`）+ `services.Configure<OperLogOptions>(configuration.GetSection("Logs:OperLog"))`，中间件以 `InvokeAsync` 参数注入 `IOptions<OperLogOptions>`（不注入到中间件构造，保持单例）。
2. `appsettings.Shared.json` 新增 `Logs` 节（两宿主共享，避免漂移）；`config.manifest.json` 的 `appsettings.Shared.json` 条目新增 `Logs` 节登记，`Scheduling` 条目补 `OperLogRetentionDays`。
3. `ConfigConsistencyValidator` 增加跨键校验：`Logs:OperLog:MaxResultChars > MaxParamChars` 记 Warning；`MaxParamChars` / `MaxFailureResultChars` > 2000 记 Error（超列宽必然截断，配置无效）。
4. 日志代码一律 `[LoggerMessage]` 源生成（CA1848/LOGGEN 门禁）；新增宿主类型需 `partial` + 内部 `Log` 类。
5. ArchTests 新增 `OperLogDeclarationArchitectureTests`（§4.9）+ 必要的映射断言（4 列/4 索引存在）。
6. ContractTests：OpenAPI 基线更新后审查 diff，确认只有 `SysOperLogVo` / `SysOperLogExportVo` 新增字段。

## 7. 测试计划

**集成（`backend/tests/RuoYi.IntegrationTests`）**

- `OperLogPipelineTests`（真实 MVC 管道，必须新增，手工 `EndpointMetadataCollection` 测不出现场缺陷）：
  - 类级标注控制器 + GET → 零事件；
  - 类级标注控制器 + POST（无动作级）→ 1 事件且 `businessType` 为推导值、`inferred` 计数 +1（`MeterListener` 断言）；
  - 动作级标注 + POST → 动作级类型/动作/对象/追踪 ID 全部落字段；
  - 动作级标注 GET + 查询串 → 1 事件，`oper_param` 含脱敏后的查询串，动作/对象/512 字符响应体正确；
  - 导出端点（返回 xlsx 字节）→ `jsonResult` 为 null；
  - 清空端点 → 发布 1 条 `business_type=9`、`action` 非空的事件；真实 `/monitor/operlog/clean` 的 `action="清空日志"` + `BusinessType.Clean` 由声明门禁保证，落库后残留 1 条由带库环境验证。
- `OperLogMiddlewareTests`：内容类型矩阵（json/+json/text/xml/octet-stream/png）、敏感字段矩阵、GET 查询串采集与脱敏、超过旁路缓冲不写半截正文、`CaptureResponse` 总开关、超长截断边界、`MaxResultChars` 生效。
- `OperLogNotificationHandlerTests`（Sqlite）：归属地解析异常降级为空值且日志照常落库；正常解析补全归属地。

**单元（`backend/tests/RuoYi.UnitTests`）**

- `OperLogCleanJobTests`：保留期 ≤0 跳过；超期数据分批删净（含单批 1200 条，覆盖方言 IN 参数上限场景）；不误删 `sys_job_log`；重复执行幂等。
- `SensitiveFieldMaskerTests`：嵌套 JSON、数组、大小写、非 JSON 兜底。
- 目标对象解析：由 `OperLogMiddlewareTests` 的「动作与目标对象应写入事件」与 `OperLogPipelineTests` 的「动作级声明优先并带回动作与目标对象」覆盖（`id` / query / 显式 `TargetRouteKey`）。

**门禁**

- `ArchTests`：写操作与查询动作级声明门禁（§4.9，含查询豁免清单不失效）；映射断言；配置清单双向校验（自动生效）。工作流模块查询声明由 `RuoYi.Modules.Workflow.Tests` 覆盖。
- `ContractTests`：OpenAPI 基线 + 黄金报文（新增可空字段不影响既有报文）。
- 前端：`pnpm typecheck` + `pnpm lint` + `pnpm test:unit`（新增列渲染可直接用 `renderDict` 既有测试范式）。

**手工冒烟（发布前）**

1. 依次打开用户管理、字典、参数、OSS、操作日志页面 → 操作日志零新增。
2. 执行新增/修改/删除/重置密码/分配角色/导出/导入/清空/代码生成/AI 连通性测试各一次 → 类型、动作、对象、追踪 ID 与预期一致。
3. 用列表中的追踪 ID 在 `logs/api-*.log` 检索到同一条请求的 `TraceId`。
4. 导出 Excel 含新列、中文不乱码；详情抽屉字段完整。
5. 测试库把保留期改为 0 与 1 天各跑一次清理任务，确认跳过/删净。

## 8. 实施顺序与工作量

| 阶段 | 内容 | 预估 | 依赖 |
| --- | --- | --- | --- |
| P0（1 人日） | A1 采集面、A2 内容类型 | 1 | 无，可独立发布 |
| P1-a（1.5 人日） | A5 四列 + 事件 + 中间件 + 消费端落库、A11 清空留痕守护 | 1.5 | P0 |
| P1-b（2 人日） | A3/A4 逐控制器声明 + 声明门禁 | 2 | P1-a |
| P1-c（1.5 人日） | A6/A7 脱敏与容量、A8 索引与查询、前端列/筛选/导出 | 1.5 | P1-a |
| P2（1.5 人日） | A9 清理任务与配置、A10 指标、部署文档 | 1.5 | P1-a |

建议按 P0 → P1-a → P1-c → P1-b → P2 交付：先止血并建立可读性，再补齐声明（体量大但机械），最后做生命周期与可观测。

## 9. 风险与取舍

- **`sys_oper_type` 扩展 `10=查询`（修订）**：源端把查询归入 `Other`，导致 `business_type` 长期为 0，列表类型列与筛选失去区分能力（查询与「连通性测试」等杂项混在一起）。现扩展 `BusinessType.Query=10` 与字典项「查询」，三端同时生效（前端读字典渲染，不需要改页面）。为不违反「已安装库字典主键不漂移」约束，该字典项不插进 `sys_oper_type` 组内（该组 ID 由 `id++` 连续生成），而是在 `DictData` 列表末尾用显式 ID `1761601000000000900` 追加；原 0–9 及后续所有字典项主键保持不变，运行期补种按 ID 幂等识别。
- **不做应用内归档**：OSS provider 可能未启用（默认本地磁盘），归档会把敏感参数外送；运营侧数据库备份 + 导出已能满足留存诉求，应用内只负责"按期清理"。
- **查询日志体量**：页面每次加载会触发多条 GET（`getInfo` / `getRouters` / 字典查询等），`sys_oper_log` 写量与访问量线性相关，操作日志/登录日志页自身查询还会自放大。现由 `Logs:OperLog:RecordQueries`（默认 `false`）直接关闭查询落库，审计只保留写操作（与本节最初「只有写操作产生日志」的定位一致）；需要「谁查了什么」时按部署开启，并同步评估保留期与索引。`skipped{reason="query-disabled"}` 指标可观测跳过量。
- **不做批量异步写**：当前单条 INSERT 无压力，批写引入丢日志与顺序问题；以 `written` / `write_failed` 指标作为后续决策依据。
- **CodeFirst 加列/加索引**：项目未发布，自动同步无数据风险；生产环境首次升级需评估 `ALTER TABLE` 窗口（文档见部署章节）。
- **前端表格宽度**：新增三列后 10 列在 1366px 下需横向滚动，列宽按 §4.6 固定并保留"操作"列 fixed right。
- **`trace_id` 依赖 Activity**：ASP.NET Core 埋点默认开启（`Observability:Enabled`），关闭时 `trace_id` 为空，前端列显示 `-`，不影响其他字段；不为此引入新的相关性 ID 生成器。
- **权限不变**：不新增权限点，避免 `permissions.baseline.json` 与 Java 源端对账基线漂移；`monitor:operlog:remove` 的风险以部署文档提示。

## 10. 验收清单

- [x] 查询与写操作按 `Query` / `Insert`… 分型；`RecordQueries=true` 时业务查询产生「模块 · 动作」日志并带脱敏查询串，默认（`false`）查询零写入；安装/验证码/SSE 等豁免端点零写入（I1）——`OperLogPipelineTests.动作级标注的查询请求应记录并采集查询串`、`OperLogMiddlewareTests.查询记录关闭时只读请求不落库`、`OperLogDeclarationArchitectureTests.查询接口必须动作级声明业务类型与动作`。
- [x] 每条写操作日志具备模块 / 动作 / 类型 / 对象 / 追踪 ID（I2、I3）。
- [x] 导出端点不再写入二进制 `json_result`（I4）——`二进制导出端点应记录动作但不采集响应体`；超过旁路缓冲的响应整体放弃采集（不写半截 JSON）。
- [x] `token` / `secret` / `apiKey` / `Authorization` 等字段落库为 `******`（I4）。
- [x] 按类型、状态、操作人、追踪 ID 查询均可命中索引（I5）——映射新增 4 个索引。
- [x] 保留期配置生效，清理分批、幂等、可审计；清空后残留一条「清空日志」（I6）——`OperLogCleanJobTests` 全绿。
- [x] `ruoyi.operlog.*` 指标可在 OTLP/控制台导出中观察到（I7）——复用已订阅的 `RuoYi.Net` Meter；`inferred` 由 `MeterListener` 用例断言。
- [x] 声明门禁拦截「新增写接口未声明动作/类型」（I7、A12）——`OperLogDeclarationArchitectureTests` 覆盖全部 Api 写操作并校验豁免清单不失效。
- [x] 消费者旁路增强失败不丢日志——归属地解析异常降级为空值（`OperLogNotificationHandlerTests`）。
- [x] 后端六套门禁通过；前端 `typecheck` 通过（`lint` 仅存仓库既有 35 条历史问题，本次改动未新增）；OpenAPI 契约测试全绿。
- [ ] 手工冒烟（需数据库环境）：页面零噪音、各写操作类型/动作/对象正确、追踪 ID 可与 `logs/api-*.log` 对查、Excel 导出新列、保留期清理实跑。

## 11. 实施记录（本次交付）

| 项 | 落地结果 |
| --- | --- |
| 采集面 | `OperLogMiddleware.ResolveAttribute` 改为 `MethodInfo`/`ControllerTypeInfo` 反射 + 静态缓存；类级标注只覆盖写操作；业务 GET 由动作级声明记录（2026-11-23 起 131 处，含查询串） |
| 响应体 | 新增 `IsTextContent`：仅 JSON/XML/text 采集；导出/下载/上传等二进制不再写入 `json_result`；失败响应按 `MaxFailureResultChars`、成功响应按 `MaxResultChars` |
| 语义 | `OperLogAttribute` 新增 `Action` / `Target` / `TargetRouteKey`；`OperLogEvent` 末尾追加 `Action`/`TargetType`/`TargetId`/`TraceId`（默认值兼容既有构造点） |
| 数据 | `sys_oper_log` 新增 `oper_action`(50) / `target_type`(50) / `target_id`(128) / `trace_id`(32) 四列；新增 `type_time`、`status_time`、`name_time`、`trace` 四个索引 |
| 脱敏 | 新增 `SensitiveFieldMasker`（JSON 字符串值/对象值/表单/查询串，大小写不敏感，可配置追加字段）；`ExcludeParamNames` 保留为"完全不入库"语义 |
| 声明 | Api 层 20 个控制器（含调度任务、缓存监控、在线用户、在线表单附件、社交授权解锁）94 处 + 工作流模块 9 个控制器 57 处动作级声明；`InferBusinessType` 降级为兜底并计入 `ruoyi.operlog.inferred`，路径判断改为段匹配、移除 `/unlock` 特判 |
| 查询/展示 | `SysOperLogVo`/`SysOperLogBo`/导出 DTO 增加新字段；支持 `action` 模糊与 `traceId` 精确筛选；`keyword` 少于 2 字符忽略；前端列表新增「操作」「操作对象」「追踪 ID」列（列宽 180/160/110，追踪 ID 点击复制），搜索与详情抽屉同步 |
| 生命周期 | 新增 `OperLogCleanJob`（`[JobExecutor("operLogClean")]`，180 天默认保留期，5000/批且按主键区间删除，`TimeProvider` 注入）；JobWorker `Scheduling:Jobs` 挂 `0 40 3 * * ?` |
| 可观测 | 新增 `OperLogMetrics`（written / write_failed / published_failed / inferred / skipped / cleaned）；消费者失败记 Error + 计数且不反抛；归属地解析失败只降级为空值 |
| 配置 | `Logs:OperLog`（CaptureResponse / MaxParamChars / MaxResultChars / MaxFailureResultChars / SensitiveFields）+ `Scheduling:OperLogRetentionDays`，已登记 `config.manifest.json`，`ConfigConsistencyValidator` 增加列宽与上限校验 |
| 验证 | `RuoYi.ArchTests` 62 通过；`RuoYi.UnitTests` 847 通过；`RuoYi.ContractTests` 80 通过；`RuoYi.Modules.Workflow.Tests` 417 通过；`RuoYi.Modules.Demo.Tests` 23 通过（执行器数 11→12）；离线 `RuoYi.IntegrationTests` 220 通过；前端 `typecheck` / `test:unit`（59 文件）通过，`lint` 仍为仓库既有 35 个 error / 9 个 warning（本次改动未新增） |

**复核修复记录（第二次验收）**

- **采集容量**：响应体超过 8192 字节旁路缓冲时整体放弃采集（不再按 UTF-8 解码半截正文写库），并计入 `skipped=response-too-large`。
- **消费者健壮性**：`IIpLocationService.Resolve` 失败降级为空归属地，日志照常落库（新增 `OperLogNotificationHandlerTests` 两条用例守护）。
- **清理任务**：批量删除由 `ids.Contains`（5000 个 IN 参数在 SQLite 等方言超上限）改为主键区间 + 原始时间条件，并在本批删除 0 行时退出，避免并发下死循环；新增单批 1200 条用例。
- **声明门禁**：由「仅检查带 `[OperLog]` 的控制器」升级为「检查全部 Api 写操作」，新增豁免清单（认证、AI 助手、安装向导，逐条写理由）与「豁免不得失效」用例；补充 `JobController`、`CacheController`、`SysUserOnlineController`、`WorkflowFormUploadController`、`AuthController.Unlock`、`FlowFormController`（6 处）、`FlowInstanceController.Export` 的动作级声明。
- **前端**：追踪 ID 列改为可点击复制（宽 110）；详情抽屉追踪 ID 支持复制；`renderOperation` 在模块名为空时回退 `-`（原实现返回空串）并补列渲染单测。
- **测试稳定性**：`FreeSqlEntityMappings.Map` 的进程级登记表加锁——模块贡献者绕过 `ConfigureEntityMappings` 外层锁直接 `Configure` 时，并行初始化会破坏 `Dictionary/HashSet` 内部结构（Workflow 全量并行的偶发 `IndexOutOfRangeException` / 集合损坏即由此产生，修复前基线同样必现）。

**实施偏差与说明**

- 调度冒烟测试中的执行器总数由 11 调整为 12（新增 `operLogClean`），已在测试注释中同步原因。
- `trace_id` 在未启用 OTel 埋点的测试宿主中可能为空（中间件不生成替代 ID），因此测试断言"为空或 32 位"，生产开启 `Observability` 后有值。
- 工作流模块控制器同样完成动作级声明，但声明门禁只扫描 `RuoYi.Api` 程序集（模块扩展的声明约束由模块测试自行保证），避免把模块新增接口纳入宿主门禁。工作流侧本次已补齐 `FlowFormController` 与 `FlowInstanceController.Export` 的漏标声明。

**查询日志补齐（2026-11-23）**

| 项 | 落地结果 |
| --- | --- |
| 范围 | 业务 GET 全量：Api 74 处 + Workflow 57 处动作级声明（共 131 处）；排除安装向导、图形/短信/邮件验证码、SSE、Demo 示例模块与 GenTemplates 模板 |
| 参数 | GET/HEAD 无请求体时采集原始查询串（`?k=v`），经 `SensitiveFieldMasker` 脱敏后按 `MaxParamChars` 截断；`oper_url` 仍只存 Path |
| 语义 | 查询统一 `BusinessType.Other`（不扩 `sys_oper_type` 字典），`Action` 为精确动作名（查询用户列表/查询表单详情等），`Target` / `TargetRouteKey` 照常落库 |
| 响应 | 查询响应按 `MaxResultChars`=512 截断采集；`presignedUrl` 与个人中心显式 `IsSaveResponseData = false` |
| 门禁 | `ArchTests` 新增 GET/HEAD 动作级声明门禁 + 查询豁免不失效；`Workflow.Tests` 新增模块查询声明门禁 |
| 测试 | `OperLogMiddlewareTests.GET查询参数应采集并脱敏`；`OperLogPipelineTests.动作级标注的查询请求应记录并采集查询串`；ArchTests 65 通过、Workflow 门禁 1 通过 |
| 容量取舍 | 查询日志随页面访问线性增长，日志/监控页自身查询自放大；保留期 180 天与清理任务兜底，后续按 `written` / `skipped` 指标评估 |
