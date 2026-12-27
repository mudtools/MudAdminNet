# 操作日志 Bug 修复与功能完善方案（PRD-OPERLOG-01）

| 项 | 内容 |
|---|---|
| 文档版本 | v1.2（实施方案完成：M1、M2 已落地并补齐测试与门禁；实施记录见 §8） |
| 状态 | 评审完成 / M1、M2 已实施（M3 待评估） |
| 适用代码 | 前端 `frontend/admin/src/views/monitor/operlog/`（`index.vue`、`data.tsx`、`operlog-search.vue`、`operation-preview-drawer.vue`、`__tests__/`）、`frontend/admin/src/api/monitor/operlog/`、`frontend/admin/src/views/monitor/logininfo/data.tsx`、`frontend/admin/src/utils/`、`frontend/packages/ui/src/ui/grid/`、`frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/{common,monitor/operlog,monitor/logininfo}.json`；后端 `backend/hosts/MudAdmin.Api/Program.cs`、`Middleware/OperLogMiddleware.cs`、`Middleware/CurrentUserScopeMiddleware.cs`、`Middleware/{ClientIdCheck,RateLimit,RepeatSubmit}Middleware.cs`、`Authentication/AuthenticationExtensions.cs`、`Filters/{ResultFilters,GlobalExceptionHandler,PermissionAuthorizationFilter,RequireAiToolActionPermissionAttribute}.cs`、`OperLog/`、`backend/framework/MudAdmin.SharedKernel/{Constants/OperLogConstants.cs,Domain/R.cs}`、`backend/framework/MudAdmin.Api.Contracts/Dtos/System/SysNoticeDtos.cs`、`backend/framework/MudAdmin.Application/System/Monitor/{SysLogQueries.cs,SysExcelExportQueries.cs}`、`backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/System/{Monitor/SysLogQueryHandlers.cs,Exports/SysExcelExportLogQueryHandlers.cs}`、`backend/hosts/MudAdmin.Api/Controllers/Monitor/SysOperlogController.cs` 及相关测试 |
| 前置依据 | 本次「操作日志」产品/架构审查结论（本方案 §0）；`docs/需求说明-01-系统基础设施.md` FR-5.1、§9 数据口径（「一次写操作一条；失败也记录；带追踪 ID」）、§10 验收标准第 5 条；根 `AGENTS.md` §4 / §5；`backend/AGENTS.md` 分层 / CQRS / 事件 / 时间 / 日志 / 配置约束；`frontend/AGENTS.md` 共享包与请求约束 |
| 约束前提 | 项目未发布，可修正失败判定口径，不保留旧语义兼容层；不新增表、不新增权限码、不新增字典值、不新增配置键；`sys_oper_log.status` 仍为 `0 正常 / 1 异常`，客户端中断统一记为异常并在 `error_msg` 说明；保留现有请求体解密（`ApiCryptoMiddleware`）与 XSS 清洗（`XssMiddleware`）先于操作日志采集的顺序；新增查询过滤参数属加法变更，需按契约门禁更新 OpenAPI 基线并人工审查 diff |
| 交付边界 | M1 失败采集真实性与三端字段/查询契约（后端为主 + 契约基线 + API 测试）；M2 三端展示、搜索、交互、排版与抽屉（前端 + i18n + 页面测试）；M3 可选体验与门禁加固（不阻塞交付） |

---

## 0. 审查结论与方案总览

### 0.1 现象与根因链

用户反馈「操作日志不能真实反映三端用户操作失败情况」。审查确认不是单点 UI 缺陷，而是「采集面缺失 + 成败判定失真 + 三端维度未消费 + 交互状态漏洞 + 测试缺口」五类问题叠加：

1. **采集面缺口（核心）**：`Program.cs` 的管道顺序为 `UseAuthentication → ClientIdCheck → UseAuthorization → CurrentUserScope → RateLimit → RepeatSubmit → OperLogMiddleware`。令牌过期/无效（401）、客户端停用/域不匹配/IP 白名单/访问路径拒绝、限流拒绝、防重复提交拒绝均在 `OperLogMiddleware` 之前短路返回，直接不产生操作日志。三端真实高频失败场景（APP 令牌过期后操作、弱网双击触发防重、业务端越权/客户端策略拒绝）因此不可见。
2. **成败判定失真**：
   - 现有判定只看 `OperLogConstants.ErrorItemKey` 标记与 HTTP 状态码。`GlobalExceptionFilter` / `GlobalExceptionHandler` 遇到 `IsClientAbort`（超时、关闭页面、网络切换）直接 return 且不写标记，HTTP 默认 200，最终被记成「成功」；移动端切后台/弱网最常见。
   - 控制器直接 `return R.Fail(...)`（如 `JobController` 多条参数/管理性校验分支）返回 HTTP 200 + 业务失败码，不经异常过滤器，也不写标记，被记成「成功」。
   - `OnChallenge` 将 401 包装为 HTTP 200 + `R.Fail` 后不写标记，认证失败在此链路上同样会被判成功（前移采集位置后必须显式标记）。
3. **失败原因不可读**：模型校验 400 / 参数绑定失败只有 HTTP 状态码，`errorMsg` 为空；失败原因只藏在 `jsonResult` 的 ProblemDetails 中；列表无失败摘要，详情抽屉在 `errorMsg` 为空时隐藏「异常信息」行，管理员看到「失败」却无从定位。
4. **三端维度未消费**：后端事件与 `SysOperLogVo` 已落 `ClientKey / DeviceType / Browser / Os`，但前端 `OperationLog` 模型缺失这些字段，表格、搜索、抽屉、导出均未展示或筛选；`SysOperLogBo` / 查询 Handler 也没有 `clientKey` / `deviceType` 过滤；`OperatorType` 在中间件恒定 `0/1`，从未区分手机端（2）。与登录日志页（已有平台/设备列、筛选与 `CLIENT_IDS` 映射）体验割裂。
5. **页面交互与排版漏洞**：
   - 「操作动作」列与右侧操作列都使用 `pages.common.action`（「操作」），表头重复；
   - `getCheckedRows()` 合并当前页与 reserve 选中未按 `operId` 去重（登录日志已按 ID 去重并注明原因），删除确认数量与提交 IDs 可能重复；
   - `handleClear()` 清空后未清勾选，reserve 残留导致删除按钮仍可用且可能指向已删记录；删除后调用 `query()` 而非 `reload()`，删空末页不回退；
   - traceId 链接未阻止冒泡，表格配置 `trigger: 'row'`，点击复制会同时切换行勾选；
   - 搜索缺少来源终端/设备类型/操作人/IP 独立筛选；关键词不足 2 字符被后端静默忽略无提示；
   - 同一字段多处命名不一致（操作日期/操作时间、操作耗时/请求耗时、IP信息/IP Location），抽屉 `info` 展示实际是账号拼接行，`target` 渲染逻辑重复实现；
   - 抽屉缺少客户端、设备、浏览器、操作系统、操作类别等三端排查必需信息。
6. **测试与门禁缺口**：前端该目录仅 `__tests__/data.test.ts` 覆盖 `renderOperation` / `renderTarget` 两个纯函数，页面、搜索、抽屉、API 均无测试；后端 `OperLogMiddlewareTests` / `OperLogPipelineTests` 只单独挂 `OperLogMiddleware`，无法发现真实管道顺序导致的漏记；缺客户端中断、直接 `R.Fail`、三端字段与筛选、模型校验失败的用例。

若只修前端展示，页面仍会漏记与误记；M1 先修后端采集面、判定链与查询/导出契约，M2 再修展示、筛选、交互与排版。

### 0.2 缺陷 / 增强清单（与审查结论映射）

| 编号 | 问题 | 等级 | 本质 | 归属工作包 |
|---|---|---|---|---|
| O1 | 认证/客户端策略/授权/限流/防重拒绝发生在操作日志中间件之前，失败无记录 | 严重 | 采集面小于用户可达失败面 | WP-B1（M1） |
| O2 | 客户端中断（超时/关页/断网）被记成成功 | 严重 | 异常分流未写入日志失败标记 | WP-B3（M1） |
| O3 | 控制器直接 `R.Fail` 返回 200 被记成成功 | 严重 | 成败判定依赖零散标记，未覆盖响应信封 | WP-B2（M1） |
| O4 | `OnChallenge` 401 包装为 200；`OnForbidden` 无失败标记 | 高 | 认证挑战/拒绝未进入判定协议 | WP-B1/WP-B2（M1） |
| O5 | 模型校验 400 / 失败原因在 `errorMsg` 为空，抽屉隐藏异常行 | 高 | 失败信息未补齐、呈现信息缺失 | WP-B2/WP-B3、WP-F2（M1/M2） |
| O6 | 三端字段（clientKey/deviceType/browser/os）前端未消费，后端查询无端筛选，导出无端列，OperatorType 未区分手机端 | 高 | 后端已采集、展示与筛选链路断裂 | WP-B4（M1）、WP-F1（M2） |
| O7 | 表格「操作动作」与「操作」两列同标题 | 中 | 列定义误用通用 i18n 键 | WP-F2（M2） |
| O8 | 合并选中未去重；清空后残留选中；删除后 `query()` 不停留/不回退；无操作 loading | 高 | 交互状态无单一真源 | WP-F3（M2） |
| O9 | 点击 traceId 复制同时切换行勾选 | 中 | 行级事件冒泡未阻止 | WP-F2（M2） |
| O10 | 搜索缺来源终端/设备/操作人/IP 筛选；关键词 <2 字符静默失效；类型单选与后端多选能力不一致 | 中 | 筛选信息架构不完整 | WP-F4（M2） |
| O11 | 文案不统一（日期/时间、耗时、IP 归属地、info/account）；抽屉目标拼接重复 | 低 | i18n 与渲染逻辑未收敛 | WP-F2/WP-F5（M2） |
| O12 | 抽屉缺三端/设备/浏览器/系统信息；长 method/参数展示缺少换行滚动策略；失败无兜底说明 | 中 | 详情信息层级不完整 | WP-F5（M2） |
| O13 | 列表列宽/对齐/溢出与工具栏层级与同级登录日志页不一致 | 低 | 排版与视觉一致性 | WP-F2（M2） |
| O14 | `OperationLog` 类型（status/businessType 为 string）与后端实际 int 漂移；导出参数类型误用 `Partial<OperationLog>` | 中 | 类型契约漂移 | WP-F1（M2） |
| O15 | 前端仅 2 个纯函数测试；后端缺真实管道与失败判定测试；Workflow 写操作未纳入 ArchTests 扫描 | 中 | 质量门禁缺口 | WP-T、WP-D（M1/M2） |

### 0.3 目标形态（里程碑）

- **M1 失败采集与判定止血（必做，后端为主）**：
  1. `OperLogMiddleware` 前移至 `UseStaticFiles` 之后、`UseAuthentication` 之前，覆盖认证、客户端校验、授权、当前用户作用域、限流、防重复提交、MVC 全链路；身份信息改从 `HttpContext.Items[TokenConstants.LoginUserKey]` 读取（兜底 `ICurrentUser`），保证外层采集仍能拿到已认证用户与三端字段；
  2. 统一失败标记协议 `OperLogOutcome`，所有拒绝/异常出口显式标记（`OnChallenge`/`OnForbidden`、客户端校验、限流、防重、异常过滤器与处理器、权限过滤器、敏感词守卫）；MVC 结果过滤器识别 `R` 信封 `code != 200` 与模型校验失败；中间件保留「响应信封解析 + HTTP 状态码」兜底；客户端中断记失败并明确文案；
  3. `OperatorType` 语义修正（未登录 0 / 后台用户 1 / 手机端用户 2）；查询与导出支持 `clientKey` / `deviceType` 过滤；导出补充三端与 UA 列；
  4. 补齐真实管道组件测试、失败判定测试、查询 Handler 测试；更新 OpenAPI 基线并人工审查加法 diff。
- **M2 三端展示、交互与排版完善（必做，前端为主 + i18n）**：
  1. 前端模型补全三端字段并修正类型；共享平台映射/选项抽取到 `admin/src/utils/client-platform.ts`，平台名称 i18n 移至 core `pages/common`，登录日志页改为复用（外部 API 与既有测试保持兼容）；
  2. 列表与搜索增加来源终端（平台）、设备类型、操作人、操作 IP 筛选与列展示；失败状态悬停展示 `errorMsg`；列标题/日期/耗时/IP 归属地文案统一；traceId 复制阻止冒泡并增加明确可点击态；
  3. 抽取 `@mud/ui/grid` 通用 `useTableSelection`（按 key 去重、统一 `clearSelection`、所有勾选事件同步），操作日志页接入；搜索/重置/清空/删除后清理选中；删除后空页回退上一页；补充清空/删除 loading 与按钮层级；
  4. 抽屉复用 `renderOperation` / `renderTarget`，补齐来源终端、设备类型、浏览器、操作系统、操作人/部门/IP/归属地分项、失败原因兜底与长文本换行滚动；
  5. 新增页面行为、搜索表单、抽屉、API 参数与共享组合式函数测试，zh-CN/en-US 词条双向同步。
- **M3 可选增强 / 门禁加固（不阻塞 M1/M2）**：
  1. 将 `Workflow` 模块写操作纳入 `OperLogDeclarationArchitectureTests` 扫描（外部 Webhook 回调显式豁免并写明理由）；
  2. 操作日志失败率/落库失败指标看板告警接入运维手册；
  3. 若产品后续需要「查询类操作失败也留痕」，仅调整 `Logs:OperLog:RecordQueries` 部署值并评估容量，不改代码口径。

### 0.4 可复用的既有架构能力（方案立足点）

| 能力 | 位置 | 本方案用法 |
|---|---|---|
| 操作日志中间件、非阻塞队列与异步落库 | `OperLogMiddleware.cs`、`OperLogDispatcher.cs`、`OperLogDispatchService.cs`、`OperLogNotificationHandler.cs`、`MonitorLogStore.cs` | 不新增事件类型/写入路径；仅在采集位置、成败判定、字段口径上增强，继续复用队列与后台独立作用域落库 |
| 跨层失败交接常量 | `SharedKernel/Constants/OperLogConstants.cs`（`ErrorItemKey`） | 保留键名与既有测试兼容；在 Api 层新增 `MudAdmin.Api.OperLog.OperLogOutcome` 统一读写，禁止各处散写 `Items[...]` |
| 统一响应信封 | `SharedKernel/Domain/R.cs`、`R<T>` | 增加非泛型 `IResultEnvelope`（`int Code` / `string? Msg`）由 `R<T>` 实现；结果过滤器与响应解析据此统一判成败，不改变序列化形态 |
| JWT 挑战/拒绝入口 | `AuthenticationExtensions.cs`（`OnChallenge`；新增 `OnForbidden`） | 在 401/403 输出前写失败标记并携带面向用户的中文原因；客户端断开分支写「客户端已中断请求」 |
| 登录用户上下文交接 | `CurrentUserScopeMiddleware.cs`、`TokenConstants.LoginUserKey`、`JwtBearerEvents.OnTokenValidated` | 认证成功即写入 `HttpContext.Items`，不依赖 `AsyncLocal` 生命周期；`OperLogMiddleware.Dispatch` 从 Items 读取，兜底 `ICurrentUser`（兼容直接调用单测与 MCP 场景） |
| 早期拒绝中间件 | `ClientIdCheckMiddleware.RejectAsync`、`RateLimitMiddleware`、`RepeatSubmitMiddleware`、`PermissionAuthorizationFilter`、`RequireAiToolActionPermissionAttribute`、`SensitiveTerm*Rewriter` | 在各拒绝写出点调用 `OperLogOutcome.MarkFailure`，复用同一失败协议；不改拒绝响应体与 HTTP 语义 |
| 查询与导出读模型 | `GetSysOperLogPageQueryHandler`、`GetSysOperLogExportQueryHandler`、`OrderByMapper`、`ReadOnlyDatabase` | 追加 `ClientKey` / `DeviceType` 等值过滤，导出复用分页 Handler 保持筛选一致；排序白名单与读写分离不变 |
| 三端标识与设备字典 | `@mud/foundation` `CLIENT_IDS`；后端 `InstallSeedData` `sys_device_type`（pc/app/xcx）；`DictEnum.SYS_DEVICE_TYPE` | 平台筛选选项与名称映射唯一来源为 `CLIENT_IDS`；设备类型走既有字典渲染，不新增字典值/硬编码选项 |
| 登录日志三端展示范式 | `views/monitor/logininfo/data.tsx`（平台映射/选项/OS 截断）、`logininfo-search.vue`、`login-info-modal.vue` | 抽取共享平台映射与通用选中组合式函数，操作日志复用同一口径；不复制第二套映射 |
| 搜索与表格编排 | `SearchForm`（默认关键词 + 声明式 `fields`，折叠高级筛选）、`useTableQuery` / `resolveQueryFormValues`、`withDefaultVxeGridOptions`（列标题 i18n 集中翻译） | 新增筛选字段只做声明；查询/重置/删除后统一走 `query`/`reload` 完成回调刷新选中 |
| 共享 UI 网格工具 | `frontend/packages/ui/src/ui/grid/`（`useTableQuery`、`useDualViewList`） | 在此新增 `useTableSelection`；登录日志 `use-logininfo-selection.ts` 改为复用（保留其对外 API 与 `canUnlock` 语义） |
| 测试与门禁 | `OperLogPipelineTests`、`LoginInfoQueryHandlerTests`、`logininfo/__tests__/*`、`OperLogDeclarationArchitectureTests`、`pnpm check:i18n` / `check:dup` / `check:api-drift`、`./tools/contract-gate.ps1` | 复用测试桩与组合模式；新增管道顺序架构门禁、页面行为测试与契约基线审查流程 |

### 0.5 关键口径与非目标

- **失败口径**：一次被 `[OperLog]` 覆盖的请求，只要最终未以业务成功（`R.code == 200`）完成，即 `status=1`；包含认证失败（401）、授权拒绝（403）、客户端策略拒绝、限流拒绝、防重复提交拒绝、参数校验失败（400）、业务异常/业务 `R.Fail`/`R.Warn`、未处理异常与客户端中断。
- **三端口径**：`clientKey` 区分管理端（`mud-admin-2026`）/业务工作台（`mud-biz-2026`）/移动端（`mud-app-2026`）；`deviceType` 区分 pc/app/xcx；`OperatorType` 说明操作类别：未登录 0、后台用户 1（admin/biz 的 PC 会话）、手机端用户 2（app/xcx 设备会话）。历史记录不改写（项目未发布，无存量依赖）。
- **明确不在本期操作日志范围**：
  - `InstallGateMiddleware`：安装期无数据库/用户上下文，安装报告单独留证；
  - `ApiCryptoMiddleware` / `XssMiddleware`：位于请求体解密与清洗阶段，必须先于日志采集以保证采集到明文与清洗后的参数；其拒绝/异常由访问日志与平台指标观测，不进入操作日志（后续如需纳入，单独评估「请求网关拒绝审计」）；
  - 登录/登出/刷新与入口票据兑换的认证事件：按既有设计归 `sys_login_info`；
  - 前端未发出的失败（表单校验、离线、令牌刷新失败）：操作日志仅审计到达服务端的请求，需在前端埋点/访问日志侧解决；
  - 查询类操作默认不记录（`Logs:OperLog:RecordQueries=false`，FR-5.1 既有设计），部署打开后自动按同一失败口径记录。

### 0.6 四视角评审结论与修订点（v1.1）

#### 0.6.1 产品经理视角：问题真实性与业务链条

- 文档 §0.1 的 15 项缺陷经逐项对照当前代码全部成立（管道顺序见 `Program.cs:241-250`；`IsClientAbort` 静默返回见 `GlobalExceptionFilter.OnException` / `GlobalExceptionHandler.TryHandleAsync`；`OnChallenge` 写 200 无标记见 `AuthenticationExtensions`；`OperatorType` 恒 0/1 见 `OperLogMiddleware.Dispatch`；`SysOperLogBo` 无端筛选且导出仅 18 列；前端模型缺三端字段、类型漂移、两列同标题、`getCheckedRows` 未去重、清空/删除未清理选中、traceId 未阻止冒泡、搜索缺端/设备筛选、文案不一致均与代码一致）。
- 业务链条补齐：`OperLogOutcome` 判定优先级（显式标记 > `R` 信封 > HTTP 状态码 > 成功）覆盖了认证/策略/授权/限流/防重/校验/业务失败/异常/客户端中断全部用户可达失败面；`R.Warn` 亦归为失败；正常下载/导出（非 R 响应且无标记）保持成功，不产生误判。
- **范围收敛（产品判断）**：
  - WP-F4 原列 9 个筛选字段中的 `operName` / `operIp` 与通用关键词（后端已覆盖 title/operName/operIp/operUrl）重复，且同级登录日志页也刻意由关键词覆盖账号/IP/地点，**删除这两个独立筛选**，仅保留 7 个字段：操作动作、追踪 ID、操作类型、操作状态、来源终端、设备类型、操作时间；
  - `businessType` 前端保持单选：后端 `businessTypes` 为既有批量筛选契约，前端单选已满足管理诉求，不引入多选控件扩大范围；
  - 关键词单字符：界面提示「关键词至少 2 个字符」并**不回传**单字符条件（避免误以为条件生效），后端 `Length >= 2` 规则不变；
  - 项目未发布，不保留兼容别名/旧词条：平台映射直接统一命名为 `CLIENT_PLATFORM_OPTIONS` / `resolveClientPlatformLabel`，登录日志页与测试同步改引用，旧 `pages.monitor.logininfo.platform*` 与废弃的 `account`/`info`/`operDate`/`requestCost`/`type` 词条直接删除。
- 必要性与最优性：采集面缺失与成败失真无法靠前端展示修复，先 M1 再 M2 的顺序必要且最小；方案复用现有中间件、队列、落库与读模型，不在各早期中间件重复建采集链路，是当前架构下的最优路径。

#### 0.6.2 系统架构师视角：链路完整性与架构一致性

- 管道前移可行：`UseRouting` 位于 `UseApiCrypto` 之前，端点元数据在 `OperLogMiddleware` 移动后已可解析；`UseStaticFiles` 在日志外层避免静态资源噪声；`UseApiCrypto`/`UseMudAdminXss` 在日志前保证采集明文与清洗后参数；`OnTokenValidated` 已把 `LoginUser` 写入 `HttpContext.Items[TokenConstants.LoginUserKey]`，外层日志可读取已认证用户与三端字段。
- 需修正的架构细节（已落入下文 AD/WP）：
  1. `ICurrentUser.LoginUser` 读取 `CurrentUserAmbient`，而 `CurrentUserScopeMiddleware` 在 `finally` 中清理环境值；生产链路回到 `OperLogMiddleware.finally` 时回落值已为空（Items 为主路径不受影响）。回落仅作为直接 `new` 中间件的单测兼容，文档按实际行为表述；
  2. `OperLogOutcomeResultFilter` 必须实现 `IAlwaysRunResultFilter`（授权过滤器短路、模型校验短路时普通结果过滤器不保证执行）；always-run 与普通结果过滤器分属不同管线段，注册顺序不决定执行先后，过滤器只读取结果并写标记，不改响应体；
  3. 响应信封解析增加防误判条件：顶层必须同时存在**数字 `code`** 与 **`msg` 属性**，且 `code != 200`；仅解析文本 JSON；成功响应 `data` 内含 `code` 字段不受影响；
  4. `MarkFailure` 采用「首个非空标记优先」，避免后续兜底覆盖更具体的业务原因（异常映射、敏感词守卫、认证挑战文案）；
  5. 中间件 `Resolve` 读取旁路缓冲文本不复用「入库响应体采集」开关（`CaptureResponse=false` / `IsSaveResponseData=false` 时仍可用信封兜底，但不写入 `json_result`）；
  6. `AccessLogMiddleware` 复用同一 `ErrorItemKey`，直返 `R.Fail`/模型校验/拒绝标记落地后访问日志同步获得更准确业务错误摘要，属正向收益，无需改动访问日志结构；
  7. 导出列 `DeviceType` 补 `DictType = "sys_device_type"`，与登录日志导出口径一致；
  8. 可选索引保留 `idx_sys_oper_log_client_time (client_key, oper_time)`，仅服务「端 + 时间」组合；`device_type` 单筛在日志量级上可走时间索引，不额外扩索引；
  9. 不新增配置键/权限码/字典值/表/SQL，不改 JSON 序列化选项（信封解析用 `JsonDocument`），时间仍走 `TimeProvider`，与现有均无冲突。
- 前端：共享包边界满足（`@mud/ui/grid` 已有 `exports`，管理端经 `@/components/vxe-table` 复用；`client-platform.ts` 留在 `admin/src/utils`，不读 `import.meta.env`）；新增 `useTableSelection` 与 `useTableQuery.refreshAfterRemove`（把登录日志已验证的空页回退范式下沉共享），操作日志与登录日志共用，避免第二套选中/回退实现。

#### 0.6.3 高级程序员视角：重复与冗余

- 无第二套采集/落库路径；无第二套平台映射（登录日志改为引用共享实现）；无第二套选中合并逻辑（登录日志内部委托 `useTableSelection`，保留 `canUnlock` 与 `dedupeLoginLogsById` 导出供既有测试）；无第二套「删除后空页回退」（下沉 `useTableQuery.refreshAfterRemove`）；抽屉复用 `renderOperation` / `renderTarget`；后端拒绝写入点统一收敛到 `OperLogOutcome`，删除各处散写 `Items[ErrorItemKey]`。
- 删除冗余项：`OperationLog.businessTypes?: any` 字段（前端未消费）、`operlog.json` 废弃词条、`logininfo/data.tsx` 旧映射定义（改引用共享）；`SysOperLogBo` 不新增前端不使用的查询参数。

#### 0.6.4 测试工程师视角：测试方案补强

- 原方案测试矩阵方向完整，补强以下用例后落地为 WP-T：
  - `OperLogOutcome` 判定优先级与边界（标记覆盖、数字 code 非 200、缺 `msg` 不误判、成功体 `data.code=500` 不误判、非 JSON/空体、HTTP 状态码兜底文案、`MarkFailure` 首个标记优先）——并入中间件/管道测试；
  - 结果过滤器：`IResultEnvelope` 非 200（含 `R.Fail` / `R.Warn` / `IsSaveResponseData=false`）、`ValidationProblemDetails`、`SerializableError`、`R.Ok` 不标记；
  - 客户端中断：`GlobalExceptionFilter`/`GlobalExceptionHandler` 写中断标记、中间件 `OperationCanceledException + RequestAborted` 归一；
  - 认证：`OnChallenge` 写过期/无效标记、断开分支写中断标记、`OnForbidden` 写「没有访问权限」；
  - 早期拒绝：`ClientIdCheck` / `RateLimit` / `RepeatSubmit` 真实拒绝写出 `OperLogEvent(Status=1)` 且消息一致；
  - 管道顺序门禁扫描 `Program.cs`；查询/导出 Handler 新过滤与导出透传；前端选中/回退/搜索/抽屉/API/i18n 与登录日志回归；
  - 契约基线仅允许新增 `clientKey` / `deviceType` 查询参数（人工审查 diff）。
- 结论：修订后方案覆盖产品、架构、代码质量与测试门禁，可按 M1 → M2 分阶段实施，M3 按需评估。

---

## 1. 关键架构决策（ADR）

### AD-1 采集位置前移至认证之前、请求体加工之后

**决策**：`OperLogMiddleware` 从 `RepeatSubmitMiddleware` 之后移到 `UseStaticFiles` 之后、`UseAuthentication` 之前，顺序变为：`UseRouting → InstallGate → UseApiCrypto → Xss → Localization → StaticFiles → OperLogMiddleware → Authentication → ClientIdCheck → Authorization → CurrentUserScope → RateLimit → RepeatSubmit → SensitiveTerms → Controllers`。

**理由与约束**：
- 必须包住认证、客户端校验、授权、限流、防重与 MVC，才能采集这些链路上的用户可见失败；
- 必须位于 `UseApiCrypto` / `XssMiddleware` 之后：两者会读取并整体替换请求体（解密为明文、XSS 清洗），`OperLogMiddleware` 在进入时即读取请求体，放在其外侧会记录密文/未清洗原文并可能干扰重读；
- `UseStaticFiles` 在日志外层：静态资源与私有文档 404 短路不产生日志，避免噪声；
- 身份交接：`OperLogMiddleware.Dispatch` 在 `finally` 阶段读取 `context.Items[TokenConstants.LoginUserKey] as LoginUser`，取不到再回退注入的 `ICurrentUser.LoginUser`（兼容 `OperLogMiddlewareTests` 直接 new 中间件与 MCP 场景）。`CurrentUserScopeMiddleware` 仍保持认证/授权之后，仅清理其 `AsyncLocal`，不影响 Items 中的 `LoginUser`；
- 同步修正 `CurrentUserScopeMiddleware` 类注释中「必须位于操作日志之前」的过时表述，并在 `Program.cs` 对应位置写明显式顺序约束注释；
- 新增架构门禁测试锁定顺序，防止后续再被挪到认证之后。

**拒绝的替代方案**：在各早期中间件里直接发布 `OperLogEvent`。否决原因：需要重复实现请求体捕获、脱敏、截断、目标解析与派发，且无法覆盖认证 401 与 MVC 异常，必然形成第二套采集逻辑。

### AD-2 统一成败判定协议：显式标记优先，信封与状态码兜底

**决策**：新增 `MudAdmin.Api.OperLog.OperLogOutcome`（依赖 `HttpContext`，位于 Api 层，不污染纯 BCL 的 `SharedKernel`）作为唯一读写入口：
- `MarkFailure(HttpContext, string message)`：写入既有 `OperLogConstants.ErrorItemKey`（保留键名以兼容既有测试与共享常量约定），**首个非空标记优先**，后续兜底不覆盖更具体的原因；
- `MarkClientAbort(HttpContext)`：写入固定文案「客户端已中断请求（超时或主动取消）」；
- `Resolve(HttpContext, int httpStatusCode, string? capturedBody)`：返回最终 `(Status, ErrorMsg)`。
判定优先级固定为：
1. `ErrorItemKey` 标记（异常过滤器/处理器、权限过滤器、认证挑战/拒绝、早期中间件拒绝、敏感词守卫、结果过滤器）——保留业务可读消息；
2. 捕获的 JSON 响应信封：顶层同时存在数字 `code` 与 `msg` 属性且 `code != HttpStatus.Success (200)`（含 `Warn=601`）→ 失败，`errorMsg` 取 `msg`（缺失走业务码兜底）；解析用 `JsonDocument`，禁止新建 `JsonSerializerOptions`（遵守 `JsonSerializationArchitectureTests`）；仅解析文本 JSON，成功响应 `data` 内同名 `code` 字段不受影响；
3. HTTP 状态码 `>= 400` → 失败，`errorMsg` 取标记/信封消息，缺失时用状态兜底文案（400「请求参数校验失败」、401「未认证或登录已过期」、403「没有访问权限」、404「请求地址不存在」、405「请求方法不允许」、429「请求过于频繁」、5xx「服务端处理异常」）；
4. 其余情况成功（`status=0`、`errorMsg=null`）。
`Resolve` 读取的旁路缓冲文本独立于入库响应体采集开关（`CaptureResponse=false` / `IsSaveResponseData=false` 仍可做信封兜底，但不写入 `json_result`）。

**客户端中断**：`GlobalExceptionFilter` / `GlobalExceptionHandler` 的 `IsClientAbort` 分支、`OnChallenge` 客户端已连接断开分支、`OperLogMiddleware` 捕获 `OperationCanceledException` 且 `RequestAborted` 已取消时统一 `MarkClientAbort`，不再直接静默返回；保持原有不写响应、不记 Error 日志的行为（只把分类交给操作日志）。

**代价与兼容**：`status` 仍为 0/1，不新增字典值、不改表结构；`OperLogPipelineTests` 既有断言（「业务异常转 200 后日志仍应记失败」等）保持成立，只新增客户端中断与 `R.Fail` 直返用例。

### AD-3 失败原因补齐：MVC 结果过滤器识别信封与模型校验

**决策**：
- 在 `SharedKernel/Domain` 新增 `IResultEnvelope { int Code { get; } string? Msg { get; } }`，`R<T>` 实现之（仅内存接口，不改变 JSON 输出）。
- 新增 `OperLogOutcomeResultFilter : IAlwaysRunResultFilter`（`backend/hosts/MudAdmin.Api/Filters/`），在 `Program.cs` 的 MVC 全局过滤器列表中注册：
  - `ObjectResult` / `BadRequestObjectResult` 的 `Value` 为 `IResultEnvelope` 且 `Code != 200` → `MarkFailure(ctx, Msg ?? "操作失败")`；
  - `Value` 为 `ValidationProblemDetails` / `SerializableError` → 汇总校验错误（取前 3 条、拼接中文提示）写入标记，保留原响应体形态不变。
- 中间件在 `Dispatch` 中先采集响应文本再调用 `OperLogOutcome.Resolve`；对 `IsSaveResponseData=false` 的端点，结果过滤器与显式标记仍可判定，信封解析仅作可用时的兜底；
- 最终保证进入库的失败记录 `errorMsg` 非空（显式消息优先，缺失走状态兜底），前端不再出现「失败但无原因」。

**不选方案**：仅改中间件解析响应体。否决原因：`IsSaveResponseData=false`、响应体超限丢弃（8KB 上限）、二进制/非 JSON 端点都会失去解析依据，且正常控制器直返 `R.Fail` 也依赖该开关，不够可靠。

### AD-4 三端维度：消费既有字段，只做加法契约

**决策**：
- 后端保持 `sys_oper_log` 字段不变（`client_key/device_type/browser/os/operator_type` 已存在）；仅修正 `OperatorType` 写入语义（依据 `LoginUser.DeviceType`：`app`/`xcx` → 2，其余已登录 → 1，未登录 → 0）；查询与导出补齐 `ClientKey`、`DeviceType` 等值过滤；`SysOperLogVo` 追加客户端/设备/浏览器/系统列导出（`[ExcelColumn(..., Order = 19..22)]`，既有 1~18 列不变）；
- 新增可选索引 `idx_sys_oper_log_client_time (client_key, oper_time)`（实体映射声明，CodeFirst 自动同步；不写 SQL、不改 `db/`）；
- 前端把平台名称映射/选项/解析函数从 `logininfo/data.tsx` 抽到 `frontend/admin/src/utils/client-platform.ts`，i18n 键迁移到 core 命名空间 `pages/common`（`platformAdmin/platformBiz/platformApp`），登录日志页改为引用共享实现，避免两页各维护一套三端映射；
- 搜索增加平台（`clientKey`）与设备类型（`deviceType`）声明式筛选，复用既有 `SearchForm` + 后端查询；设备类型走 `DictEnum.SYS_DEVICE_TYPE`，不写硬编码选项；
- 列表「来源终端」列合并展示「平台友好名 + 设备类型标签」，Tooltip 保留原始 `clientKey/deviceType`，避免多列挤压；抽屉分项展示 `clientKey`、`deviceType`、`browser`、`os`。

### AD-5 前端交互状态单一真源：共享 `useTableSelection`

**决策**：在 `frontend/packages/ui/src/ui/grid/use-table-selection.ts` 新增通用组合式函数并从 `@mud/ui/grid` 导出：
- 入参：`getTable: () => VxeGridInstance | null | undefined`、`getRowKey: (row) => string | number`；
- 输出：`checkedRows`、`syncCheckedRows()`、`clearSelection()`；合并 `getCheckboxRecords() + getCheckboxReserveRecords()` 后按行键去重（使用 `Map` 保序），`clearSelection()` 同时清理表格行选中、reserve 并重置 `checkedRows`；
- 登录日志 `use-logininfo-selection.ts` 内部改为调用该实现（保持 `canUnlock` 与 `dedupeLoginLogsById` 导出/测试不变），消除重复实现；
- 同步在 `frontend/packages/ui/src/ui/grid/use-table-query.ts` 为 `useTableQuery` 增加 `refreshAfterRemove()`（先 `query()`，当前页非第一页且无数据回退上一页），登录日志与操作日志共同使用，删除两页各自实现；
- 操作日志页所有状态变更点：`checkboxAll` / `checkboxChange` 同步；搜索提交/重置、清空、批量删除成功后 `clearSelection()`；删除后调用共享 `refreshAfterRemove()`；
- 批量删除确认数量使用去重后的 `checkedRows.length`；清空/删除/批量删除增加 `clearing/batchDeleting` 防重复点击与按钮 `loading`；清空按钮使用危险色与 `confirmDeleteModal` 的 `confirmText` + `warningText`（「清空全部操作日志（不受筛选影响）」）。

### AD-6 页面信息架构与排版：对齐同级登录日志页

**决策**：
- 列标题去重：第一列使用 `pages.monitor.operlog.action`（「操作动作」，内容保持「模块 · 动作」），最右固定操作列保留 `pages.common.action`（「操作」）；`businessType` 列统一使用 `pages.monitor.operlog.businessType`（「操作类型」）。
- 列表列顺序与宽度（横向滚动可接受，操作列 `fixed: 'right'` 固定宽 80，不再 `width: 'auto'`）：勾选 55 → 序号 55 → 操作动作 `minWidth 200` → 操作类型 95 → 操作对象 `minWidth 140` → 操作人员 100 → 来源终端 140（平台 + 设备字典标签）→ IP/归属地 `minWidth 170`（两行：IP + 浅色归属地，`showOverflow: 'tooltip'`）→ 操作状态 90（失败时 `Tooltip` 展示 `errorMsg`，缺省兜底文案）→ 操作时间 165（可排序）→ 操作耗时 95（可排序，空值显示 `-`）→ 追踪 ID 130（短标识 + 完整 Tooltip + 复制图标，点击 `@click.stop`）→ 操作 80。
- 对齐与溢出：参照 `logininfo/data.tsx` 统一 `align: 'center'` + `headerAlign: 'center'`，长文本列显式 `showOverflow: 'tooltip'`；工具栏按钮层级统一为「清空（danger）→ 导出（默认）→ 批量删除（danger，无选中禁用）」，与登录日志页一致。
- 抽屉：复用 `data.tsx` 的 `renderOperation` / `renderTarget`，不再内联第二套拼接；信息项顺序为 日志编号、操作结果、操作模块/动作/类型、操作对象、操作人员、所属部门、来源终端（友好名 + 原始标识）、设备类型（字典）、浏览器、操作系统、IP 地址、IP 归属地、请求信息、追踪 ID、异常信息（失败时始终展示，`errorMsg` 为空显示兜底说明）、方法、请求参数、响应参数、操作耗时、操作时间；`method`、`errorMsg`、参数/响应块设置 `break-all / break-words` 与最大高度滚动；移除语义不符的 `account` 合并行（或保留键并改为分项，按 i18n 门禁同步清理）。
- 文案统一（zh-CN / en-US 双向）：`操作日期` 统一为 `操作时间`；`操作耗时` 与抽屉 `请求耗时` 统一为 `操作耗时`；`ipLocation` 中文改为 `IP归属地`；`action` 列「操作动作」与最右列「操作」区分；`info` 标签若保留须与内容一致（拆分后不再需要）。

### AD-7 测试策略与门禁

**决策**：
- 后端不只测中间件单元：新增真实管道组件测试，组装 `OperLogMiddleware` 包裹认证挑战、客户端校验、限流、防重复提交与 MVC；新增 `Program.cs` 管道顺序架构测试；补直接 `R.Fail`、模型校验 400、客户端中断、`R.Warn`、三端字段与 `OperatorType`、查询过滤/排序/导出筛选测试；
- 前端复用登录日志页的测试桩范式（`vi.mock` API 层、`SearchForm` / `VxeGrid` 桩、mock `window.modal.confirm`），新增 `index.test.ts`、`operation-preview-drawer.test.ts`、`operlog-search.test.ts`、API 测试，扩展 `data.test.ts`；共享 `useTableSelection` 在 `@mud/ui/grid/__tests__` 补单测，并回归 `logininfo` 既有测试；
- 契约：`SysOperLogBo` 新增查询参数属 OpenAPI 加法变更，执行 `./tools/contract-gate.ps1 -UpdateBaseline` 后人工审查 diff（只允许新增 `clientKey` / `deviceType` 查询参数，不得出现删除或权限基线变化）；
- 文档：同步需求说明 §9 与验收标准口径、字典消费方索引（操作日志页新增消费 `sys_device_type`）、根 `AGENTS.md` 如需补充管道顺序约束（仅在门禁无法表达时）。

---

## 2. 工作包

### WP-B1 操作日志采集中间件前移与身份交接（P0，M1）

- **落点**：`backend/hosts/MudAdmin.Api/Program.cs`、`Middleware/OperLogMiddleware.cs`、`Middleware/CurrentUserScopeMiddleware.cs`、测试 `backend/tests/MudAdmin.ArchTests/Api/OperLogPipelineOrderArchitectureTests.cs`（新）
- **内容**：
  1. `Program.cs` 将 `app.UseMiddleware<OperLogMiddleware>()` 移到 `app.UseStaticFiles(...)` 之后、`app.UseAuthentication()` 之前；删除原 `RepeatSubmitMiddleware` 之后的位置；补充顺序约束注释（覆盖认证/客户端/授权/限流/防重；保持在 ApiCrypto/XSS 之后以采明文与清洗后参数；位于静态文件之后避免资源日志）；
  2. `OperLogMiddleware.Dispatch` 的登录用户取值优先 `context.Items[TokenConstants.LoginUserKey] as LoginUser`，为 null 时回退注入的 `ICurrentUser.LoginUser`；`OperName/UserId/DeptId/DeptName/ClientKey/DeviceType` 均由该 `loginUser` 取值；未认证请求（401 等）以匿名失败记录落库（`OperatorType=0`）；
  3. `CurrentUserScopeMiddleware` 注释更新（不再要求位于操作日志之前）；确认 `CurrentUserAmbient` 清理不影响 Items；
  4. 架构门禁 `OperLogPipelineOrderArchitectureTests` 扫描 `Program.cs`（沿用 ArchTests 源码扫描方式）：断言 `OperLogMiddleware` 位于 `UseStaticFiles` 与 `UseAuthentication` 之间，且早于 `UseMudAdminClientIdCheck`、`UseAuthorization`、`UseMudAdminRateLimit`、`RepeatSubmitMiddleware`；并位于 `UseApiCrypto`/`UseMudAdminXss` 之后。
- **验收点**：认证失败 401、客户端停用/域不匹配、无权限 403、限流拒绝、重复提交拒绝均产生 `status=1` 的操作日志；已认证请求失败仍携带正确 `operName/clientKey/deviceType`；正常成功/业务异常既有行为不变；静态资源请求不产生日志。
- **测试**：新增管道顺序架构测试；既有 `OperLogMiddlewareTests` 全绿（验证回退 `ICurrentUser` 兼容）。

### WP-B2 统一失败标记与 MVC 结果级判定（P0，M1）

- **落点**：`backend/hosts/MudAdmin.Api/OperLog/OperLogOutcome.cs`（新）、`backend/framework/MudAdmin.SharedKernel/Domain/{IResultEnvelope.cs（新）,R.cs}`、`backend/hosts/MudAdmin.Api/Filters/OperLogOutcomeResultFilter.cs`（新）、`Program.cs`（注册过滤器）、`Filters/{ResultFilters.cs,GlobalExceptionHandler.cs,PermissionAuthorizationFilter.cs,RequireAiToolActionPermissionAttribute.cs}`、`Middleware/{ClientIdCheckMiddleware.cs,RateLimitMiddleware.cs,RepeatSubmitMiddleware.cs}`、`Authentication/AuthenticationExtensions.cs`、`Middleware/SensitiveTermRequestRewriter.cs`、`Middleware/SensitiveTermResponseRewriter.cs`
- **内容**：
  1. 新增 `OperLogOutcome`（Api 层）：`MarkFailure` / `MarkClientAbort` / `Resolve`；`ErrorItemKey` 键名不变，统一由该 Helper 读写；
  2. `R<T>` 实现 `IResultEnvelope`（`Code`、`Msg` 已具备属性，仅加接口声明）；
  3. `OperLogOutcomeResultFilter` 在 `Program.cs` 全局过滤器列表中登记于 `TranslationResultFilter` 之后：识别 `IResultEnvelope` 非 200 与 `ValidationProblemDetails/SerializableError`，写入失败标记；`GlobalExceptionFilter` / `GlobalExceptionHandler` 正常异常分支改用 `OperLogOutcome.MarkFailure(response.Message)`（保持原 `ErrorItemKey` 兼容）；
  4. `AuthenticationExtensions`：`OnChallenge` 在写 200 + `R.Fail(401, message)` 前调用 `OperLogOutcome.MarkFailure`；客户端断开分支调用 `MarkClientAbort`；新增 `OnForbidden` 事件写入「没有访问权限」；
  5. `ClientIdCheckMiddleware.RejectAsync`、`RateLimitMiddleware` 拒绝分支、`RepeatSubmitMiddleware` 拒绝分支在写出响应前 `MarkFailure(message)`；`PermissionAuthorizationFilter`、`RequireAiToolActionPermissionAttribute`、`SensitiveTerm*Rewriter` 统一改用 `OperLogOutcome.MarkFailure`（行为不变）；
  6. 中间件 `Resolve` 优先级按 AD-2：显式标记 > 捕获 JSON 信封 `code != 200` > HTTP `>=400` > 成功；`errorMsg` 必有值。
- **验收点**：控制器直返 `R.Fail`（如调度任务缺参/不可管理）记为失败并带控制器原消息；`R.Warn` 记为失败并带提示；模型校验 400 记为失败并带校验摘要；401/403 带中文原因；成功 `R.Ok` 仍为成功。
- **测试**：`OperLogPipelineTests` 新增直接 `R.Fail`、`R.Warn`、模型校验 400、成功对照用例；`AuthenticationExtensionsTests` 补 `OnChallenge`/`OnForbidden` 标记断言；`ClientIdCheck`/`RateLimit`/`RepeatSubmit` 拒绝组件测试（可在 WP-T 集中）。

### WP-B3 客户端中断与异常失败信息归一（P0，M1）

- **落点**：`Filters/ResultFilters.cs`、`Filters/GlobalExceptionHandler.cs`、`Middleware/OperLogMiddleware.cs`、`OperLog/OperLogOutcome.cs`
- **内容**：
  1. `GlobalExceptionFilter` / `GlobalExceptionHandler` 的 `IsClientAbort` 分支先 `OperLogOutcome.MarkClientAbort(httpContext)` 再保持原有 return/不写响应；
  2. `OperLogMiddleware` 的 `catch` 分支：异常为 `OperationCanceledException` 且 `RequestAborted.IsCancellationRequested` 时 `errorMsg` 归一为客户端中断文案；其余异常保留原 `ex.Message` 并记录失败标记；
  3. 对 `finally` 中 `Resolve` 结果再做一次空 `errorMsg` 兜底（状态码文案），确保失败落库可读；不对成功记录写 `errorMsg`。
- **验收点**：慢请求客户端超时/关闭页面/移动端切后台取消后，操作日志为失败且原因明确为客户端中断；服务端业务异常原因保持原映射消息；正常成功记录 `errorMsg` 为空。
- **测试**：`OperLogMiddlewareTests` 新增「下游抛 `OperationCanceledException` 且 `RequestAborted` 已取消→状态 1 + 中断文案」；`OperLogPipelineTests`/过滤单测覆盖 `IsClientAbort` 写标记；人工验收用慢接口 + 客户端断连验证。

### WP-B4 三端字段口径、查询过滤与导出（P1，M1）

- **落点**：`backend/framework/MudAdmin.Api.Contracts/Dtos/System/SysNoticeDtos.cs`、`backend/framework/MudAdmin.Application/System/Monitor/{SysLogQueries.cs,SysExcelExportQueries.cs}`、`backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/System/{Monitor/SysLogQueryHandlers.cs,Exports/SysExcelExportLogQueryHandlers.cs}`、`backend/hosts/MudAdmin.Api/Controllers/Monitor/SysOperlogController.cs`、`backend/framework/MudAdmin.Persistence.FreeSql/Persistence/EntityMappings/SystemAuditEntityMappings.cs`、`Middleware/OperLogMiddleware.cs`
- **内容**：
  1. 中间件计算 `OperatorType`：`loginUser is null → 0`；`loginUser.DeviceType` 为 `app`/`xcx` → `2`；其余（`pc`/未知）→ `1`（使用设备类型常量，避免魔法字符串散落）；
  2. `SysOperLogBo` 增加 `string? ClientKey`、`string? DeviceType`；`GetSysOperLogPageQuery` 尾部追加可选参数 `string? ClientKey = null, string? DeviceType = null`（保持既有位置参数调用兼容）；`GetSysOperLogExportQuery` 同步追加；控制器 `List` / `Export` 透传；
  3. 补充发现：`GetSysOperLogPageQueryHandler` 原有排序把默认 `OrderByDescending(OperId)` 放在最前，FreeSql 以首个 OrderBy 为主排序导致页面 `operTime` / `costTime` 远程排序实际无效（登录日志 Handler 已按「用户排序优先、主键降序兜底」实现）；本次一并调整为排序白名单优先、默认 `oper_id` 降序作 tiebreaker；`GetSysOperLogPageQueryHandler` 增加 `.WhereIf(!string.IsNullOrEmpty(query.ClientKey), a => a.ClientKey == query.ClientKey)` 与 `DeviceType` 等值过滤；保持关键词规则（`Length >= 2`）与半开时间区间不变；`GetSysOperLogExportQueryHandler` 传入新过滤，保证导出与列表筛选一致；
  4. `SysOperLogVo` 对 `ClientKey`（「来源终端」）、`DeviceType`（「设备类型」）、`Browser`（「浏览器」）、`Os`（「操作系统」）补 `[ExcelColumn(..., Order = 19..22)]`，不改变既有列顺序/标签；
  5. `SystemAuditEntityMappings` 增加可选索引 `idx_sys_oper_log_client_time (client_key, oper_time)`（CodeFirst 自动同步，不手写 SQL）。
- **验收点**：APP（app/pc 以外设备）操作 `OperatorType=2`，管理端/业务端为 1，匿名失败为 0；按 `clientKey`/`deviceType` 筛选分页与导出结果一致，可与关键词、动作、状态、时间组合；导出 Excel 含三端与 UA 列；排序白名单与默认 `oper_id` 降序不变。
- **契约**：OpenAPI 查询参数加法变更；执行 `./tools/contract-gate.ps1 -UpdateBaseline` 后人工审查 diff；权限基线不变。
- **测试**：`OperLogMiddlewareTests` 补 `OperatorType` 三态与 `ClientKey/DeviceType` 事件断言；新增 `SysOperLogQueryHandlerTests`（参照 `SysLoginInfoQueryHandlerTests`，Sqlite + `ReadOnlyDatabase`）验证过滤、时间区间、关键词长度、排序与导出复用（见 WP-T）。

### WP-F1 前端模型、共享平台映射与 i18n 基础（P1，M2）

- **落点**：`frontend/admin/src/api/monitor/operlog/{model.d.ts,index.ts}`、`frontend/admin/src/utils/client-platform.ts`（新）、`frontend/admin/src/views/monitor/logininfo/data.tsx`、`frontend/admin/src/views/monitor/logininfo/logininfo-search.vue`、`frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/{common,monitor/logininfo,monitor/operlog}.json`
- **内容**：
  1. `OperationLog` 模型对齐 `SysOperLogVo`：新增 `clientKey`、`deviceType`、`browser`、`os`、`operatorType`；`status: number`、`businessType: number`；可空字段标注 `?` 或 `string`；新增 `OperationLogQuery` 类型（`action`、`businessType`、`status`、`clientKey`、`deviceType`、`operName`、`operIp`、`traceId`、`keyword`、`params: { beginTime; endTime }`、分页与排序字段），`operLogList` / `operLogExport` 使用该类型，替换 `Partial<OperationLog>` 误用；
  2. 新增 `client-platform.ts`：迁出 `LOGIN_PLATFORM_LABEL_KEYS`、`LOGIN_PLATFORM_OPTIONS`、`resolveLoginPlatformLabel` 并直接统一命名为 `CLIENT_PLATFORM_LABEL_KEYS`、`CLIENT_PLATFORM_OPTIONS`、`resolveClientPlatformLabel`（项目未发布，不保留兼容别名）；平台名称 i18n 键迁至 `pages.common.platformAdmin/platformBiz/platformApp`（zh/en 同步，删除旧 `pages.monitor.logininfo.platform*`）；登录日志 `data.tsx`、`logininfo-search.vue`、`logininfo/__tests__/data.test.ts` 同步改引用新实现与新键；
  3. `operlog.json` 补齐/规范化词条（zh-CN、en-US 双向）：`action`（操作动作）、`businessType`（操作类型）、`sourceTerminal`（来源终端）、`deviceType`（设备类型）、`ipLocation`（IP归属地）、`operTime`（操作时间）、`cost`（操作耗时）、`keywordPlaceholder`（关键词：模块/操作人/IP/URL，至少 2 个字符）、`keywordMinLength`、`clearWarning`（清空全部操作日志，不受筛选影响）、`failReasonFallback`、`deptName`、`browser`、`os`；删除废弃的 `account` / `info` / `operDate` / `requestCost` / `type` 键并确认无悬空引用。
  4. 移除 `OperationLog.businessTypes?: any` 冗余字段（前端未消费）。
- **验收点**：`pnpm typecheck` 通过；模型字段与后端返回一致；登录日志与操作日志平台筛选选项值完全一致且均来自 `CLIENT_IDS`；i18n 中英双向无缺失。
- **测试**：更新 `logininfo/__tests__/data.test.ts` 期望的 i18n 键；新增 `api/monitor/operlog/__tests__/index.test.ts` 覆盖列表/删除/清空/导出参数（含嵌套 `params[beginTime]` 与多 ID 拼接）。

### WP-F2 列表列定义、排版与失败原因可见性（P1，M2）

- **落点**：`frontend/admin/src/views/monitor/operlog/data.tsx`
- **内容**：
  1. 第一列标题改为 `pages.monitor.operlog.action`；`businessType` 列标题改为 `pages.monitor.operlog.businessType`；
  2. 新增「来源终端」列（字段 `clientKey`）：`resolveClientPlatformLabel(row.clientKey)` + 设备类型 `renderDict(row.deviceType, DictEnum.SYS_DEVICE_TYPE)`，Tooltip 展示原始 `clientKey/deviceType`，未知客户端回退原文不崩溃；
  3. IP 与归属地合并为单列（字段 `operIp`，两行展示，归属地为空降级 `-`）；操作状态列失败时用 `Tooltip` 展示 `row.errorMsg || $t('pages.monitor.operlog.failReasonFallback')`；
  4. `operTime`/`costTime` 保持 `sortable` 远程排序，时间标题 `operTime`（操作时间），耗时 formatter 空值安全（`cellValue == null ? '-' : \`${cellValue} ms\``）；
  5. traceId 列改为短标识（前 8 位 + `…`）+ 完整 Tooltip + 复制图标，点击 `@click.stop` 阻止行选中；`copyTraceId` 保持成功提示；
  6. 所有列统一 `align: 'center'` + `headerAlign: 'center'`，长字段 `showOverflow: 'tooltip'`，宽度按 AD-6 分配；最右操作列 `width: 80`、`fixed: 'right'`、`resizable: false`；
  7. 导出 `renderOperation`、`renderTarget` 等纯函数继续供抽屉复用。
- **验收点**：无重复表头；三端记录可凭来源终端区分；失败行悬停可见原因；1440 宽度下关键列可读且表头内容对齐一致；点击复制追踪 ID 不误触发行勾选；排序正常。
- **测试**：扩展 `data.test.ts`：列字段唯一、标题键无重复、来源终端列渲染平台名/设备字典/未知回退、状态失败 Tooltip、耗时空值、对齐/溢出/固定操作列宽度配置。

### WP-F3 选中、清空、删除与工具栏交互修复（P1，M2）

- **落点**：`frontend/packages/ui/src/ui/grid/use-table-selection.ts`（新）、`frontend/packages/ui/src/ui/grid/index.ts`、`frontend/admin/src/views/monitor/logininfo/use-logininfo-selection.ts`、`frontend/admin/src/views/monitor/operlog/index.vue`
- **内容**：
  1. 新增共享 `useTableSelection`（见 AD-5）并导出；`use-logininfo-selection.ts` 改为内部复用，保留其对外的 `checkedRows/canUnlock/syncCheckedRows/clearSelection` 签名与 `dedupeLoginLogsById` 纯函数导出（若有测试直接引用）；
  2. 操作日志页接入：`getCheckedRows()` 使用去重结果；`syncCheckedRows` 绑定 `checkboxAll/checkboxChange`；`handleSearchSubmit` / `handleSearchReset` 先 `clearSelection()` 再 `reload(...)`；
  3. `handleClear` 使用 `confirmDeleteModal({ confirmText, warningText: $t('pages.monitor.operlog.clearWarning'), ... })`，成功后 `clearSelection()` + `reload()`；增加 `clearing` 防重复与 loading；
  4. `handleDelete` 使用去重后的 `checkedRows` 生成 `ids`（防御空数组）；确认后 `operLogDelete(ids)`、`clearSelection()`、`refreshAfterRemove()`（共享 `useTableQuery.refreshAfterRemove`）；增加 `batchDeleting` loading 与重复点击保护；
  5. 工具栏按钮顺序/颜色按 AD-6：清空 danger、导出默认、批量删除 danger + 禁用态；预览按钮保持 `@click.stop` 与 `monitor:operlog:list` 权限。
- **验收点**：单页/跨页勾选数量与提交 IDs 不重复；清空后删除按钮立即禁用；删除末页最后一条自动回退上一页；搜索/重置后不残留上一筛选的隐藏选中；清空/删除期间按钮 loading 不可重复提交。
- **测试**：新增 `@mud/ui/grid/__tests__/use-table-selection.test.ts`；新增 `views/monitor/operlog/__tests__/index.test.ts`（参照 `logininfo/__tests__/index.test.ts` 桩模式）覆盖跨页去重、清空后选中复位、删除空页回退、搜索/重置清空选中、loading 防重、确定调用参数；回归 `logininfo/__tests__/use-logininfo-selection.test.ts` 与 `index.test.ts`。

### WP-F4 搜索筛选与关键词提示完善（P1，M2）

- **落点**：`frontend/admin/src/views/monitor/operlog/operlog-search.vue`
- **内容**：
  1. 高级筛选字段声明（7 个，评审收敛）：`action`（操作动作）、`traceId`（精确追踪 ID）、`businessType`（操作类型，字典 `SYS_OPER_TYPE`，单选）、`status`（操作状态，字典 `SYS_COMMON_STATUS`）、`clientKey`（来源终端，选项 `CLIENT_PLATFORM_OPTIONS`）、`deviceType`（设备类型，字典 `SYS_DEVICE_TYPE`）、`operTime`（操作时间，`dateRange` + `transform: 'dayRange'`，字段名统一为 `operTime`）；操作人员/操作 IP/模块/URL 继续由关键词覆盖（与登录日志页一致，不重复设独立筛选，后端既有 `operName`/`operIp` 参数保持不变）；
  2. `SearchForm` 传 `:keyword="{ placeholder: 'pages.monitor.operlog.keywordPlaceholder' }"`，明确关键词覆盖范围与最少 2 字符要求；页面提交时若关键词长度为 1：提示 `keywordMinLength` 并从查询参数剔除该条件，保留后端 `Length >= 2` 规则不变（避免全表扫描）；
  3. 保持重置/提交走父组件统一清理选中与查询。
- **验收点**：来源终端/设备类型/操作人/IP 与关键词、状态、时间可任意组合，列表与导出结果一致；搜索单字符关键词时界面有明确最少字符提示（不回传无效条件误以为生效）；重置恢复默认并刷新。
- **测试**：新增 `operlog-search.test.ts` 验证字段声明、字典/选项引用、dateRange 转换字段名与关键词占位配置；API 参数测试覆盖 `params.beginTime/endTime` ISO 半开区间。

### WP-F5 详情抽屉信息层级与渲染复用（P2，M2）

- **落点**：`frontend/admin/src/views/monitor/operlog/operation-preview-drawer.vue`
- **内容**：
  1. 复用 `data.tsx` 的 `renderOperation` / `renderTarget`，删除抽屉内联重复拼接；
  2. 按 AD-6 重排信息项，新增来源终端（平台友好名 + 原始标识）、设备类型（`renderDict`）、浏览器、操作系统、操作人/部门/IP/归属地分项；
  3. 失败记录始终渲染「异常信息」行：`errorMsg` 为空时展示 `pages.monitor.operlog.failReasonFallback`；长异常 `whitespace-pre-wrap break-all` + 最大高度滚动；
  4. `method` 与 URL 使用 `break-all` 防止撑破抽屉；请求参数/响应参数继续复用 `renderJsonPreview` 并限制高度滚动；耗时空值安全展示；
  5. 抽屉宽度维持 600，`Descriptions` 保持单列小尺寸边框样式。
- **验收点**：三端失败记录在抽屉中可看到平台/设备/浏览器/系统/失败原因/参数响应；失败原因永不空白；长方法名与长 JSON 不撑破布局；成功记录不显示异常信息。
- **测试**：新增 `operation-preview-drawer.test.ts`（参照 `login-info-modal.test.ts`）：字段渲染、平台友好名与原始标识、失败原因有/无两分支、长文本样式/滚动容器、耗时空值、复用纯函数输出。

### WP-T 测试补强（贯穿，M1/M2 必做）

- **后端**：
  - 新增 `backend/tests/MudAdmin.ArchTests/Api/OperLogPipelineOrderArchitectureTests.cs`：锁定 `Program.cs` 中 `OperLogMiddleware` 位于 `UseStaticFiles` → `UseAuthentication` 之间且晚于 `UseApiCrypto`/`UseMudAdminXss`；
  - 扩展 `OperLogPipelineTests`：注册 `OperLogOutcomeResultFilter` 于测试 MVC 过滤器；新增直接 `R.Fail`（200 → 失败+原消息）、`R.Warn`、模型校验 400（失败+非空摘要）、成功 `R.Ok` 不受影响；
  - 扩展 `OperLogMiddlewareTests`：客户端取消异常归一失败、信封兜底（无标记但 body `code=500` 且带 `msg` → 失败；无 `msg`/成功体 `data.code=500` → 不误判）、成功不误判、`OperatorType` 0/1/2、Items 中 `LoginUser` 的 `ClientKey/DeviceType` 写入事件与优先级（Items 覆盖 ICurrentUser 回落）、`IsSaveResponseData=false` 且返回 `R.Fail` 仍失败（结果过滤器标记）；
  - 新增 `OperLogEarlyRejectionTests.cs`（IntegrationTests/Web）：以 `OperLogMiddleware` 包裹真实 `ClientIdCheckMiddleware`、`RateLimitMiddleware`、`RepeatSubmitMiddleware` 与最小控制器/认证挑战桩，逐一断言拒绝请求产生 `status=1` 且 `errorMsg` 为拒绝消息；另补 `OnChallenge` 写标记、断开写中断标记与 `OnForbidden` 写「没有访问权限」断言在 `AuthenticationExtensionsTests`；
  - 补 `GlobalExceptionFilter`/`GlobalExceptionHandler` 客户端中断写标记单测（可并入 `OperLogOutcome` / 中间件用例）；
  - 新增 `backend/tests/MudAdmin.UnitTests/SystemManagement/Logging/SysOperLogQueryHandlerTests.cs`（参照 `SysLoginInfoQueryHandlerTests`，Sqlite + 固定时区下注入 UTC 时间）：`clientKey`/`deviceType`/`status`/`action` 模糊/`traceId` 精确/`keyword`（含 <2 字符忽略）/半开时间区间、排序白名单与非法排序拒绝、导出 Handler 透传新过滤；
  - 既有 `OperLogNotificationHandlerTests`、`OperLogCleanJobTests`、`OperLogDispatcherTests`、`OperLogDeclarationArchitectureTests` 全量回归。
- **前端**：
  - 新增 `@mud/ui/grid/__tests__/use-table-selection.test.ts`（去重、跨页合并、清理表格与 reserve、空表安全）；补 `useTableQuery.refreshAfterRemove` 空页回退与首页不回退断言（可并入该测试）；
  - 扩展 `views/monitor/operlog/__tests__/data.test.ts`（列标题唯一、来源终端/失败 Tooltip/耗时/排序/对齐）；
  - 新增 `views/monitor/operlog/__tests__/index.test.ts`、`operlog-search.test.ts`、`operation-preview-drawer.test.ts`、`api/monitor/operlog/__tests__/index.test.ts`（断言要点见各 WP）；
  - 新增 `utils/__tests__/client-platform.test.ts` 或并入 `logininfo/__tests__/data.test.ts` 验证三端映射与未知回退；更新 `views/monitor/logininfo/__tests__/data.test.ts` 平台 i18n 键，回归登录日志全部测试。
- **契约与门禁**：更新 `backend/tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json` 并人工审查 diff（仅新增查询参数）；确认权限基线、字典登记、i18n 命名空间、边界/重复检查全绿。

### WP-D 文档与门禁同步（M1/M2 收口）

- `docs/需求说明-01-系统基础设施.md`：FR-5.1 补充采集面与失败口径（认证/客户端校验/授权/限流/防重/校验/业务失败/客户端中断纳入操作日志；`InstallGate`/`ApiCrypto`/`Xss` 与前端未发出失败不在范围）；§9 操作日志口径补充「失败也记录、客户端中断记失败、三端 clientKey/deviceType 可筛选导出」；§10 验收第 5 条同步。
- `docs/字典消费方索引.md`：登记操作日志页新增消费 `sys_device_type`（`sys_oper_type`、`sys_common_status` 已有则核对）。
- `backend/config.manifest.json`：不新增配置键，保持不变；`db/` 不新增 SQL；种子/菜单 i18n 键不变。
- `backend/tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json`：查询参数加法变更基线更新并人工审查；`frontend/packages/foundation` 权限文件不重生成（无新增权限码）。
- 可选（M3）：`OperLogDeclarationArchitectureTests` 扫描 Workflow 模块写操作（Webhook 回调显式豁免）。

---

## 3. 实施计划与门禁

### 3.1 里程碑

| 阶段 | 优先级 | 范围 | 完成定义（DoD） |
|---|---|---|---|
| M1 失败采集与判定止血 | P0 | WP-B1、WP-B2、WP-B3、WP-B4、WP-T（后端全部）、契约基线更新 | 认证/客户端/授权/限流/防重/校验/业务失败/客户端中断全部落为 `status=1` 且原因非空；控制器直返 `R.Fail`/`R.Warn` 判失败；`OperatorType` 与三端字段正确；查询/导出支持端筛选；`cd backend && ./tools/gate.ps1` 与 `./tools/contract-gate.ps1` 全绿 |
| M2 三端展示与页面交互完善 | P1 | WP-F1、WP-F2、WP-F3、WP-F4、WP-F5、WP-T（前端全部）、WP-D | 模型/类型对齐；来源终端与设备展示+筛选；失败原因列表可见与抽屉兜底；选中/清空/删除/回退/loading 无漏洞；列标题与文案统一；`pnpm lint && pnpm typecheck && pnpm test:unit` 全绿 |
| M3 可选加固 | P2 | Workflow 声明门禁扫描、失败率指标告警、查询记录容量评估 | 产品/架构确认后单独立项；`./tools/gate.ps1 -Coverage` 与 `pnpm gate` 全绿 |

### 3.2 关键命令门禁

- 后端窄测试：
  - `dotnet test tests/MudAdmin.ArchTests --filter "FullyQualifiedName~OperLog"`
  - `dotnet test tests/MudAdmin.IntegrationTests --filter "FullyQualifiedName~OperLog"`
  - `dotnet test tests/MudAdmin.UnitTests --filter "FullyQualifiedName~OperLog|FullyQualifiedName~SysOperLogQueryHandlerTests"`
- 后端交付：`cd backend && ./tools/gate.ps1`；接口契约：`./tools/contract-gate.ps1 -UpdateBaseline`（人工审 diff）后 `./tools/contract-gate.ps1`；发布前追加 `./tools/gate.ps1 -Profile Full`。
- 前端：`cd frontend && pnpm lint && pnpm typecheck && pnpm test:unit`（`lint` 已含边界/重复/API 漂移/权限/密钥/i18n/命名空间/组件预算/字典检查）；定向测试 `pnpm --dir admin test:unit src/views/monitor/operlog`；修改共享包/构建面后追加 `pnpm gate`。
- 文件规模：操作日志视图不在 `component-budgets.json` 受控目录，但 `index.vue` 的 `<script setup>`、抽屉与 `data.tsx` 仍按预算自律（SFC 600 行 / script setup 250 行 / 子组件 500 行 / TS 350 行），新增面板逻辑优先放共享组合式函数与纯函数。

---

## 4. 测试与验收策略

### 4.1 自动化测试矩阵

| 测试 | 类型 / 位置 | 断言要点 |
|---|---|---|
| 管道顺序门禁 | `ArchTests/Api/OperLogPipelineOrderArchitectureTests.cs`（新） | `OperLogMiddleware` 晚于 `UseStaticFiles`/`UseApiCrypto`/`UseMudAdminXss` 且早于 `UseAuthentication`/`ClientIdCheck`/`Authorization`/`RateLimit`/`RepeatSubmit` |
| 认证挑战/拒绝标记 | `IntegrationTests/Auth/AuthenticationExtensionsTests.cs`（改） | 401 challenge 写失败标记中文消息；禁用/客户端断开分支写中断标记；`OnForbidden` 写「没有访问权限」 |
| 早期拒绝落日志 | `IntegrationTests/Web/OperLogEarlyRejectionTests.cs`（新） | 客户端策略拒绝、限流拒绝、重复提交拒绝均产出 `OperLogEvent(Status=1)` 且 `ErrorMsg` 为对应文案；已认证时携带 `OperName/ClientKey/DeviceType` |
| 结果判定 | `IntegrationTests/Web/OperLogPipelineTests.cs`（改） | 直返 `R.Fail` → 失败+控制器消息；`R.Warn` → 失败；模型校验 400 → 失败+非空摘要；`R.Ok` → 成功；业务异常/权限拒绝既有断言保持 |
| 中间件失败/字段 | `IntegrationTests/Web/OperLogMiddlewareTests.cs`（改） | 客户端取消 → 失败+中断文案；无标记 body `code=500` → 兜底失败；Items 身份优先；`OperatorType` 0/1/2；`ClientKey/DeviceType` 入事件；`IsSaveResponseData=false` 直返失败仍判失败 |
| 查询/导出读模型 | `UnitTests/SystemManagement/Logging/SysOperLogQueryHandlerTests.cs`（新） | `clientKey/deviceType/status` 等值、`action` 模糊、`traceId` 精确、关键词（<2 忽略）、半开时间区间、默认 `oper_id` 降序、排序白名单、导出复用同一过滤 |
| 前端选中组合式函数 | `packages/ui/src/ui/grid/__tests__/use-table-selection.test.ts`（新） | 当前页+reserve 按 key 去重保序；`clearSelection` 清表格行/reserve/checkedRows；空表/无表安全；`refreshAfterRemove` 空页回退且首页不回退 |
| 前端操作日志页 | `views/monitor/operlog/__tests__/index.test.ts`（新） | 列表参数组装（含 `params.beginTime/endTime`、端/设备/状态/关键词/排序）；跨页去重计数；删除确认 IDs 无重复；清空后按钮禁用；删除末页回退；搜索/重置清空选中；loading 防重 |
| 前端列与映射 | `views/monitor/operlog/__tests__/data.test.ts`（改） | 列标题键唯一不重复；来源终端列映射三端/未知回退 + 设备字典；失败 Tooltip 文案/兜底；耗时空值；时间/耗时排序；对齐/溢出/操作列固定宽度 |
| 前端搜索表单 | `views/monitor/operlog/__tests__/operlog-search.test.ts`（新） | 7 个筛选字段声明、字典/`CLIENT_PLATFORM_OPTIONS` 选项、`dayRange` 输出 `params`、关键词占位提示；页面单字符关键词提示并剔除参数 |
| 前端抽屉 | `views/monitor/operlog/__tests__/operation-preview-drawer.test.ts`（新） | 平台/设备/浏览器/OS/人员/部门/IP 分项；失败原因有值/兜底两分支；长文本样式与滚动；复用 `renderOperation/renderTarget` |
| 前端 API | `api/monitor/operlog/__tests__/index.test.ts`（新） | 列表嵌套 params 序列化、删除多 ID 路径拼接、清空 DELETE、导出参数；类型与模型一致 |
| 回归 | 登录日志全部前端测试、后端既有 OperLog/登录日志/契约/架构测试 | 共享平台映射与 `useTableSelection` 抽取后全部保持绿色 |

### 4.2 人工验收（M1 + M2）

1. **认证失败留痕**：三端分别使令牌过期（或在开发环境使用过期 token）后执行一次写操作，操作日志出现失败记录，原因「登录已过期，请重新登录」，来源终端为空/匿名（`operName` 为空，不误归属他人）；刷新令牌后重试成功记录归属正确。
2. **策略与防重留痕**：管理端/业务工作台/移动端分别触发客户端停用/域不匹配、限流、连续双击防重，操作日志均出现失败记录且原因与前端提示一致；已认证失败记录带正确用户名与来源终端。
3. **业务失败留痕**：修改密码输错旧密码、无权限操作、调度任务缺参触发（直返 `R.Fail`）、表单必填/格式校验失败（400），操作日志均为失败，列表失败标签悬停可见原因，抽屉「异常信息」有可读内容。
4. **客户端中断留痕**：对慢写接口使用 `curl --max-time` 或中途关闭页面触发中断，操作日志记为失败且原因为客户端中断，不再显示成功。
5. **三端维度**：管理端/业务工作台/移动端各完成一次成功与一次失败操作，列表「来源终端」显示平台名 + 设备类型，可分别按平台、设备类型筛选，与关键词/状态/时间组合及导出结果一致；导出 Excel 含来源终端、设备类型、浏览器、操作系统列。
6. **失败可读性**：失败行在列表悬停可见错误消息；抽屉展示失败原因、请求参数/响应参数、方法、追踪 ID，并可复制 traceId 对查服务端日志；长 JSON/长异常不撑破抽屉。
7. **交互状态**：跨页勾选 3 条记录删除确认显示 3 条且请求 IDs 无重复；清空后删除按钮立即禁用；删除当前页最后一条自动回到上一页；搜索/重置后隐藏选中被清理；清空/删除期间按钮 loading 不可重复提交；点击 traceId 复制不切换行勾选。
8. **排版与文案**：表头无重复「操作」；日期/时间、耗时、IP 归属地等文案全页统一；中英文切换后中英文词条完整、无键名外露；1440 宽度下关键列可读、操作列固定右侧。
9. **既有回归**：查询记录默认关闭时页面刷新不产生查询日志；导出/清理/删除自身留痕正常；登录日志页三端平台筛选与展示经共享映射抽取后无回归。

---

## 5. 文件级变更清单

| 文件 | 变更 | 阶段 |
|---|---|---|
| `backend/hosts/MudAdmin.Api/Program.cs` | `OperLogMiddleware` 前移至 `UseStaticFiles` 后、`UseAuthentication` 前并补顺序注释；全局注册 `OperLogOutcomeResultFilter`（位于 `TranslationResultFilter` 之后） | M1 |
| `backend/hosts/MudAdmin.Api/Middleware/OperLogMiddleware.cs` | 身份从 `HttpContext.Items` 读取并回退 `ICurrentUser`；接入 `OperLogOutcome.Resolve`；客户端取消异常归一；`OperatorType` 0/1/2；失败消息兜底 | M1 |
| `backend/hosts/MudAdmin.Api/Middleware/CurrentUserScopeMiddleware.cs` | 更新过时的顺序注释（不再要求位于操作日志之前） | M1 |
| `backend/hosts/MudAdmin.Api/OperLog/OperLogOutcome.cs`（新） | 统一失败标记/客户端中断/结果解析（标记 > 响应信封 > HTTP 状态码），兼容既有 `ErrorItemKey` | M1 |
| `backend/framework/MudAdmin.SharedKernel/Domain/IResultEnvelope.cs`（新）、`R.cs` | 非泛型结果信封接口；`R<T>` 实现（无序列化变化） | M1 |
| `backend/hosts/MudAdmin.Api/Filters/OperLogOutcomeResultFilter.cs`（新） | 识别 `IResultEnvelope` 非 200 与 `ValidationProblemDetails/SerializableError` 并写失败标记 | M1 |
| `backend/hosts/MudAdmin.Api/Filters/ResultFilters.cs`、`GlobalExceptionHandler.cs` | `IsClientAbort` 分支写客户端中断标记；正常异常分支改用 `OperLogOutcome.MarkFailure` | M1 |
| `backend/hosts/MudAdmin.Api/Authentication/AuthenticationExtensions.cs` | `OnChallenge` 写失败/中断标记；新增 `OnForbidden` 写「没有访问权限」 | M1 |
| `backend/hosts/MudAdmin.Api/Middleware/{ClientIdCheckMiddleware.cs,RateLimitMiddleware.cs,RepeatSubmitMiddleware.cs}` | 各拒绝分支写出响应前 `OperLogOutcome.MarkFailure` | M1 |
| `backend/hosts/MudAdmin.Api/Filters/{PermissionAuthorizationFilter.cs,RequireAiToolActionPermissionAttribute.cs}`、`Middleware/SensitiveTerm{Request,Response}Rewriter.cs` | 统一改用 `OperLogOutcome.MarkFailure`（行为不变） | M1 |
| `backend/framework/MudAdmin.Api.Contracts/Dtos/System/SysNoticeDtos.cs` | `SysOperLogBo` 增 `ClientKey/DeviceType`；`SysOperLogVo` 增来源终端/设备类型/浏览器/操作系统导出列（Order 19–22） | M1 |
| `backend/framework/MudAdmin.Application/System/Monitor/SysLogQueries.cs`、`SysExcelExportQueries.cs` | `GetSysOperLogPageQuery`、`GetSysOperLogExportQuery` 尾部追加可选 `ClientKey/DeviceType` | M1 |
| `backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/System/Monitor/SysLogQueryHandlers.cs`、`Exports/SysExcelExportLogQueryHandlers.cs` | 增加 `clientKey/deviceType` 等值过滤并透传导出 | M1 |
| `backend/hosts/MudAdmin.Api/Controllers/Monitor/SysOperlogController.cs` | `List`/`Export` 透传端筛选参数 | M1 |
| `backend/framework/MudAdmin.Persistence.FreeSql/Persistence/EntityMappings/SystemAuditEntityMappings.cs` | 可选新增索引 `idx_sys_oper_log_client_time(client_key, oper_time)` | M1 |
| `frontend/admin/src/api/monitor/operlog/model.d.ts` | 补 `clientKey/deviceType/browser/os/operatorType`，修正 `status/businessType` 为 number，新增查询参数类型 | M2 |
| `frontend/admin/src/api/monitor/operlog/index.ts` | `operLogList`/`operLogExport` 使用查询参数类型（替换 `Partial<OperationLog>`） | M2 |
| `frontend/admin/src/utils/client-platform.ts`（新） | 共享三端平台名称映射/筛选选项/解析（`CLIENT_IDS` 唯一来源） | M2 |
| `frontend/packages/ui/src/ui/grid/use-table-selection.ts`（新）、`index.ts`、`use-table-query.ts`、`package.json` | 共享表格选中组合式函数（去重、统一清理、事件同步）；`useTableQuery` 增加 `refreshAfterRemove`；新增 `./grid/use-table-selection` 子路径导出避免登录日志加载整包 barrel | M2 |
| `frontend/admin/src/utils/__tests__/client-platform.test.ts`（新）、`frontend/admin/src/views/monitor/operlog/__tests__/*` | 三端映射单元测试与操作日志页面/搜索/抽屉/API 测试 | M2 |
| `frontend/admin/src/views/monitor/logininfo/{data.tsx,use-logininfo-selection.ts,logininfo-search.vue}` | 改为复用共享平台映射/共享选中组合式函数，保持对外导出与行为不变 | M2 |
| `frontend/admin/src/views/monitor/operlog/index.vue` | 接入共享选中组合式函数；清空/删除清理选中与 loading；空页回退；搜索/重置清空选中；工具栏层级 | M2 |
| `frontend/admin/src/views/monitor/operlog/data.tsx` | 修复重复列标题；新增来源终端列；IP/归属地合并；失败原因 Tooltip；时间/耗时/追踪 ID 列优化；对齐/宽度/溢出；纯函数导出 | M2 |
| `frontend/admin/src/views/monitor/operlog/operlog-search.vue` | 收敛为 7 个高级筛选字段（新增来源终端、设备类型，时间字段统一为 `operTime` 并转换半开 `dayRange`）；关键词占位提示 | M2 |
| `frontend/admin/src/views/monitor/operlog/operation-preview-drawer.vue` | 复用渲染纯函数；补三端/设备/浏览器/系统/人员分项；失败原因兜底；长文本换行滚动 | M2 |
| `frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/monitor/operlog.json` | 新增/规范/清理词条（双向同步） | M2 |
| `frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/common.json`、`monitor/logininfo.json` | 平台名称键迁至 `pages/common`；更新登录日志引用（双向同步） | M2 |
| `backend/tests/MudAdmin.ArchTests/Api/OperLogPipelineOrderArchitectureTests.cs`（新） | 管道顺序架构门禁 | M1 |
| `backend/tests/MudAdmin.IntegrationTests/Web/{OperLogMiddlewareTests,OperLogPipelineTests,OperLogEarlyRejectionTests}.cs`、`Auth/AuthenticationExtensionsTests.cs` | 失败判定/客户端中断/早期拒绝/三端字段测试 | M1 |
| `backend/tests/MudAdmin.UnitTests/SystemManagement/Logging/SysOperLogQueryHandlerTests.cs`（新） | 操作日志读模型过滤/排序/导出透传测试 | M1 |
| `frontend/packages/ui/src/ui/grid/__tests__/use-table-selection.test.ts`（新） | 共享选中组合式函数单测 | M2 |
| `frontend/admin/src/views/monitor/operlog/__tests__/{data,index,operlog-search,operation-preview-drawer}.test.ts` | 扩展 `data`，新增页面/搜索/抽屉测试 | M2 |
| `frontend/admin/src/api/monitor/operlog/__tests__/index.test.ts`（新） | 列表/删除/清空/导出 API 测试 | M2 |
| `frontend/admin/src/views/monitor/logininfo/__tests__/data.test.ts`、`index.test.ts` | 改引用共享平台映射并更新平台 i18n 键期望；页面交互测试适配共享 `refreshAfterRemove` | M2 |
| `backend/tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json` | 查询参数加法变更后重生成并人工审查 diff | M1 |
| `docs/需求说明-01-系统基础设施.md`、`docs/字典消费方索引.md` | 失败口径/三端维度/采集边界与字典消费方同步 | M1/M2 收口 |

---

## 6. 风险与回滚

| 风险 | 影响 | 应对 |
|---|---|---|
| 中间件前移到认证之前后，未认证请求的 `ICurrentUser` 在 `Dispatch` 阶段可能已被清理 | 失败记录丢失用户/三端字段 | 统一从 `HttpContext.Items[TokenConstants.LoginUserKey]` 读取（认证事件已交接），仅兜底 `ICurrentUser`；测试覆盖「认证成功后客户端校验拒绝仍带用户信息」 |
| 401 过期令牌每次写操作都落一条失败日志，日志量上升 | `sys_oper_log` 增长与噪声 | 仅写操作且命中 `[OperLog]` 才记录（查询默认关闭）；客户端应调用刷新接口而非反复携带过期令牌重试；监控写入量指标，保留期 180 天既有清理 |
| `OperLogMiddleware` 读取/缓冲请求体与早期中间件冲突 | 加解密/XSS 行为异常 | 明确放在 `UseApiCrypto`/`UseMudAdminXss` 之后、认证之前，并在架构测试锁定；`UseStaticFiles` 先短路资源请求；回归 `ApiCrypto/XSS` 测试 |
| 响应信封解析误判成功响应（如业务数据含 `code` 字段） | 成功记录被标失败 | 仅在无显式标记时解析顶层 `R` 契约字段（顶层 `code` + `msg`，且仅限已标注端点/文本 JSON）；先由结果过滤器覆盖 MVC 正常路径；以成功响应单测锁定 |
| 模型校验响应结构差异（`ValidationProblemDetails` / `SerializableError`）导致消息缺失 | 400 失败原因仍为空 | 中间件按 HTTP 状态码兜底「请求参数校验失败」；结果过滤器尽量提取校验摘要；单测覆盖两种结构 |
| 共享 `useTableSelection` / 平台映射抽取影响登录日志 | 登录日志回归 | 保持 `use-logininfo-selection.ts` 对外 API 与 `canUnlock` 语义；更新并全量回归 `logininfo` 现有四个测试文件与 i18n 门禁 |
| 三端字段查询参数变更触发契约/漂移门禁 | 门禁红 | 先改后端后执行 `./tools/contract-gate.ps1 -UpdateBaseline`，人工审查仅新增 `clientKey`/`deviceType`；权限基线不变；前端复用既有端点，`check:api-drift` 不受影响 |
| 新增索引在既有库自动同步的耗时 | 大表建索引影响启动 | 项目未发布且表为空/小；CodeFirst 自动同步；如部署已存在大量日志，改为运维窗口建索引并移除映射声明（不影响功能） |
| i18n 键迁移（平台名称到 `pages/common`）遗漏引用 | `check:i18n` / 页面显示键名 | 全仓检索旧键并同步更新登录日志测试；中英文双向同步后跑 `pnpm lint`（含 i18n 检查） |
| 抽屉/表格改动触发组件预算或重复代码检查 | 前端门禁红 | 逻辑下沉到共享工具与纯函数；保持单文件脚本与模板规模受控；运行 `pnpm lint` 校验 `check:dup` / `check:component-budgets` |
| 历史 `OperatorType` 语义变化影响下游统计 | 既有报表口径变化 | 项目未发布，无存量下游；需求说明同步新口径；`OperatorType` 不参与当前页面展示，仅接口/导出/后续分析使用 |

**回滚策略**：后端改动按「中间件顺序与判定协议 / 三端字段与查询契约」成组提交；回滚 M1 需同时还原 `Program.cs` 顺序、`OperLogOutcome`、过滤器标记与 OpenAPI 基线（无表结构迁移，可选索引删除映射即停用）；M2 前端与共享包/ i18n 按组回滚，`useTableSelection` 抽取回滚时恢复 `use-logininfo-selection.ts` 与操作日志本地实现即可；共享平台映射迁移与登录日志引用必须成组提交/回滚。

---

## 7. 附录：审查问题 → 方案映射

| 审查问题 | 一句话结论 | 方案落点 |
|---|---|---|
| 认证/客户端校验/授权/限流/防重拒绝无操作日志 | 中间件位于拒绝链路之后，采集面缺失 | WP-B1 + AD-1（M1） |
| 客户端中断被记成成功 | `IsClientAbort` 分流不写标记，默认 200 判成功 | WP-B3 + AD-2（M1） |
| 控制器直返 `R.Fail` 被记成功 | 判定依赖零散标记，未识别响应信封 | WP-B2 + AD-2/AD-3（M1） |
| `OnChallenge` 包装 200、`OnForbidden` 无标记 | 认证挑战未进入失败协议 | WP-B1/WP-B2（M1） |
| 失败原因不可读、400 无 `errorMsg` | 结果过滤器缺位、抽屉隐藏空异常行 | WP-B2/WP-B3 + AD-3、WP-F2/WP-F5（M1/M2） |
| 三端字段/筛选/导出缺失、`OperatorType` 未区分手机端 | 后端已采集但前端未消费、查询/导出未开放 | WP-B4 + AD-4、WP-F1（M1/M2） |
| 表格两列同标题「操作」 | 列定义误用 `pages.common.action` | WP-F2 + AD-6（M2） |
| 选中未去重、清空残留、删除不回退/无 loading | 交互状态无单一真源 | WP-F3 + AD-5（M2） |
| 点击 traceId 复制误切换行勾选 | 行级事件冒泡未阻止 | WP-F2（M2） |
| 搜索缺少端/设备/人/IP 筛选、关键词 <2 静默失效 | 筛选信息架构不完整 | WP-F4 + AD-6（M2） |
| 文案不统一/抽屉渲染重复 | i18n 与纯函数未收敛 | WP-F2/WP-F5 + AD-6（M2） |
| 抽屉缺三端/设备/UA 信息 | 详情信息层级不完整 | WP-F5（M2） |
| 列宽/对齐/溢出/工具栏层级混乱 | 与登录日志页规范不一致 | WP-F2 + AD-6（M2） |
| 前端仅纯函数单测、后端无真实管道/失败判定测试 | 回归依赖人工，缺陷易复发 | WP-T + AD-7（M1/M2） |
| Workflow 写操作未纳入 ArchTests 扫描 | 模块扩展审计声明可能漏检 | M3 可选加固 + WP-D |

> 后端既有测试（脱敏、截断、队列、消费者归属地降级、清理作业、操作日志声明门禁）覆盖良好，本方案在其上增量扩展；操作日志列表/导出端点路径与响应字段保持向后兼容，仅新增可选查询参数与导出列，查询记录默认关闭等既有配置语义不变。

---

## 8. 实施记录

| 阶段 | 状态 | 备注 |
|---|---|---|
| 方案评审 | 已完成 | v1.1 四视角评审结论回写（§0.6），收敛范围、统一判定协议并补齐测试矩阵 |
| M1 失败采集与判定止血 | 已完成 | WP-B1~B4 落地：中间件前移至静态文件之后、认证之前并加顺序门禁；`OperLogOutcome` 统一标记/信封/状态码判定与客户端中断归一；`OperLogOutcomeResultFilter` 识别 `IResultEnvelope` 与模型校验失败；认证挑战/禁止、客户端校验、限流、防重统一写标记；`OperatorType` 按设备类型区分；`SysOperLogVo/Bo`、查询/导出 Handler 补三端过滤与导出列并修正排序（白名单优先、`oper_id` 降序兜底）；声明 `idx_sys_oper_log_client_time`。OpenAPI 基线仅新增 `clientKey`/`deviceType` 查询参数。后端 `./tools/gate.ps1`（Fast）全绿：Arch 316 / Contract 183 / Unit 3500 / Integration(Component) 692 |
| M2 三端展示与页面完善 | 已完成 | WP-F1~F5 落地：模型对齐与 `OperationLogQuery`；共享 `client-platform` 与平台词条迁移 `pages/common`；`operlog.json` 双向补齐/清理；共享 `useTableSelection`（去重、统一清理）与 `useTableQuery.refreshAfterRemove` 并抽 `./grid/use-table-selection` 子路径；登录日志改用共享实现；操作日志列表列重排、来源终端列、IP/归属地合并、失败原因 Tooltip、追踪 ID 短标识与阻止冒泡；搜索 7 字段与单字符关键词提示/剔除，导出与列表同口径；抽屉复用纯函数并补三端/设备/浏览器/系统/失败兜底/长文本滚动；清空/删除/搜索/重置选中与 loading 防重。前端 `pnpm lint`、`pnpm typecheck`、`pnpm test:unit`（admin 198 文件 / 1281 用例）全绿；`docs/需求说明-01-系统基础设施.md` 与 `docs/字典消费方索引.md` 已同步 |
| M3 可选加固 | 待评估 | Workflow 写操作声明门禁扫描、指标告警、查询记录容量评估 |
