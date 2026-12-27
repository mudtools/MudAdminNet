# 登录日志 Bug 修复与功能完善方案（PRD-LOGININFO-01）

| 项 | 内容 |
|---|---|
| 文档版本 | v1.1（复核验证后修订；v1.0 基于本次登录日志页面与链路审查结论制定） |
| 状态 | 已完成产品/架构/开发/测试四视角复核与 M1/M2 实施；M3 仅保留可选项 |
| 适用代码 | `frontend/admin/src/views/monitor/logininfo/`、`frontend/admin/src/api/monitor/logininfo/`、`frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/monitor/logininfo.json`；后端 `backend/framework/MudAdmin.Identity/Authentication/`（`EntryExchangeHandler.cs`、`LoginEventPublisher.cs`、`Strategies/*`）、`backend/framework/MudAdmin.Application/Auth/RegisterCommands.cs`、`backend/framework/MudAdmin.Application/System/Monitor/SysLogCommands.cs`、`backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/System/Monitor/SysLogQueryHandlers.cs`、`backend/hosts/MudAdmin.Api/Controllers/Monitor/SysLoginInfoController.cs`、`backend/framework/MudAdmin.Api.Contracts/Dtos/System/SysNoticeDtos.cs` 与相关测试 |
| 前置依据 | 本次「登录日志」产品/架构审查结论（本方案 §0）；`docs/需求说明-01-系统基础设施.md` FR-5.9、FR-2.11；`docs/需求说明-02-组织机构权限架构.md` FR-2.11 / FR-7 审计观测；根 `AGENTS.md` §4 / §5；`backend/AGENTS.md` 分层 / CQRS / 事件 / 时间约束 |
| 约束前提 | 项目未发布；允许修正日志口径与页面展示，不引入兼容层；保留既有 `sys_login_info` 表结构与既有权限码，不新增表、不新增权限码；解锁端点按一次性重构直接改为 POST，不保留 GET 兼容路由 |
| 交付边界 | M1 修复数据真实性与解锁功能（后端为主 + 接口改 POST + 基线更新）；M2 修复页面展示、筛选、交互状态、远程排序与排版（前端为主）；M3 为可选项（导出口径提示等），共享确认弹窗 i18n 单独立项 |

---

## 0. 审查结论与方案总览

### 0.1 现象与根因链

用户反馈「登录日志不能真实反映三端用户的登录情况」。审查确认问题不是单点 UI 缺陷，而是「记录链路缺失 + 字段口径失真 + 页面未消费已有字段 + 交互状态机有漏洞」四类问题叠加：

1. **链路层（核心）**：登录策略（password/sms/email/social/xcx）都会发布 `LoginInfoEvent`，但跨端入口票据兑换 `ExchangeEntryTicketCommandHandler`（`/auth/entry/exchange`）在签发目标端令牌与欢迎票据后**不发布任何登录日志事件**。用户从管理端点击进入业务端/移动端后目标端已登录，日志却无记录，直接导致“三端登录情况”不完整。
2. **字段口径层**：
   - 短信/邮箱登录成功日志仍以手机号/邮箱作为 `UserName`，违反 `docs/需求说明-01-系统基础设施.md` FR-5.9「成功日志记录真实用户名而非来源标识」；现有单测把该错误行为固定成了断言。
   - 注册成功日志写 `status="3"`，而 `sys_common_status` 字典只有 `0/1`（`docs/字典消费方索引.md` 明确取值 0/1），且注册日志来源取 `AuthOptions.DefaultClientId/DefaultDeviceType` 而非真实请求来源。
   - 登录日志的 `client_key` 实际存的是客户端标识（如 `mud-admin-2026`），三端各自有独立标识；页面把它原样展示，未消费后端已返回的 `deviceType`，管理员无法一眼区分管理端/业务工作台/移动端与设备形态。
3. **功能正确性层（严重）**：`UnlockLoginAccountCommandHandler` 只删除 `pwd_err_cnt:{userName}`，而登录前拦截检查的是 `pwd_err_lock:{userName}`（`PasswordLockPolicy.EnsureNotLockedAsync`）。已锁定账号点击“解锁”后接口返回成功、锁定依旧生效，属于「假成功」缺陷。
4. **页面状态与体验层**：
   - `canUnlock` 只在 `checkboxChange` 中按当前页记录计算，`checkboxAll`、行删除、批量删除、清空、查询后均不同步；跨页 `reserve` 选中与 `handleUnlock` 的合并记录判定口径不一致，出现“按钮可点无反应 / 满足条件按钮不可点”。
   - `handleMultiDelete` 清理勾选后未刷新 `checkedRows`；搜索/重置后保留隐藏的跨条件选中，存在误删风险。
   - 详情弹窗把平台做 `toLowerCase()`、注释声称详情可看完整 OS 但详情同样截断；列表 `ipaddr/msg/loginLocation` 缺少宽度与溢出策略；`unlock` 直接拼接用户名未 `encodeURIComponent`。
5. **质量门禁层**：后端已有登录事件条数、注册日志、字段截断、清理作业测试，但缺少入口兑换留痕、解锁双键清理、登录日志查询过滤、注册来源字段测试；前端 `views/monitor/logininfo/` 零单测。

若只改前端展示，页面仍会漏记跨端进入且“解锁无效”，无法真正解决“不真实”问题；因此 M1 必须先修后端链路与语义，M2 再修展示与交互。

### 0.2 缺陷 / 增强清单（与审查结论映射）

| 编号 | 问题 | 等级 | 本质 | 归属工作包 |
|---|---|---|---|---|
| L1 | 跨端入口票据兑换不写登录日志，三端进入记录缺失 | 严重 | 事件链缺口，监控事实源不完整 | WP-B1（M1） |
| L2 | 账号解锁只清计数键不清锁定键，实际无效 | 严重 | 与 `PasswordLockPolicy` 判定键错位 | WP-B2（M1） |
| L3 | 短信/邮箱成功日志记手机号/邮箱而非真实用户名 | 高 | 违反 FR-5.9，审计无法按账号检索 | WP-B3（M1） |
| L4 | 注册日志 `status="3"` 无字典映射、来源用默认客户端 | 高 | 状态口径与字典冲突、来源失真 | WP-B4（M1） |
| L5 | 页面不展示 `deviceType`、平台列显示原始 clientId、缺少平台/设备类型筛选 | 高 | 后端字段已具备但前端未消费 | WP-F1（M2） |
| L6 | 解锁/多选状态机漏洞、跨条件隐藏选中未清理、删除后空页/无 loading | 高 | 页面交互状态不一致 | WP-F2（M2） |
| L7 | 解锁 URL 未编码用户名；用 GET 执行写操作 | 中 | 接口鲁棒性与 HTTP 语义 | WP-F3（M1 直接改 POST） |
| L8 | 详情平台无意义小写、OS 截断与注释不符、账号信息拼接过长、缺少设备类型 | 中 | 详情信息层级不完整 | WP-F4（M2） |
| L9 | 浏览器/系统列内容居中而表头左对齐；长字段无溢出策略；工具栏按钮视觉层级混乱 | 低 | 排版与视觉一致性 | WP-F5（M2） |
| L10 | 前端该页面零单测；后端缺入口兑换/解锁/查询过滤测试 | 中 | 质量门禁缺口 | WP-T（M1/M2） |

### 0.3 目标形态（里程碑）

- **M1 数据真实性与解锁止血（必做，后端为主）**：
  1. 入口兑换成功补写登录日志（真实用户名、目标端 `clientKey`/`deviceType`、IP/UA、注入时钟）；
  2. 解锁同时清理 `pwd_err_cnt` 与 `pwd_err_lock`；
  3. 短信/邮箱成功日志改为真实用户名（与 Social/Xcx 一致取装配结果），同步修正既有单测；
  4. 注册成功日志统一为成功状态 `0` + `msg="注册成功"`（不扩展 `sys_common_status`），来源取真实 `clientInfo.ClientId` 与 `policy.DeviceType`；
  5. 前端 `userUnlock` 路径拼接补 `encodeURIComponent`；
  6. 补齐对应后端单测与前端 API 编码单测。
- **M2 三端展示与交互完善（必做，前端为主 + i18n）**：
  1. 前端模型补 `deviceType`；列表增「设备类型」字典标签列，平台列映射为可读名称（管理端/业务工作台/移动端，未知值回退原文并保留技术标识）；
  2. 搜索增加「平台（clientKey）」「设备类型（deviceType）」筛选（复用后端已有等值过滤）；
  3. 重写解锁/多选联动：由单一 `checkedRows` 派生 `canUnlock`，所有变更点统一刷新，搜索/重置/清空后清理选中，解锁前增加账号级二次确认；工具栏按钮样式与层级治理；
  4. 详情弹窗展示完整 OS、设备类型、友好平台名称并对齐字段；列表补齐溢出/宽度/对齐；删除后空页回退；
  5. 新增前端页面行为测试与数据组件测试，同步 i18n 词条。
- **M3 接口语义治理（可选，需评审）**：
  1. 登录日志导出范围提示（与筛选范围一致性文案）；
  2. 清理共享 `confirmDeleteModal` 硬编码中文（影响多页，单独立项）；
  3. 如需“输入账号直接解锁”独立入口，作为独立增强评估。

> 修订：原 M3 的“解锁端点改 POST”已在复核中前移到 M1 一步完成（项目未发布、无需兼容 GET）；原 M3 的“远程排序”因后端 `OrderByMapper` 白名单已支持且前端改造为声明式，前移到 M2。

### 0.4 可复用的既有架构能力（方案立足点）

| 能力 | 位置 | 本方案用法 |
|---|---|---|
| 统一登录事件发布与失败兜底 | `MudAdmin.Identity/Authentication/LoginEventPublisher.cs`（`TryPublishAsync`） | WP-B1 在 `EntryExchangeTicketCommandHandler` 内复用同一发布入口，不新增事件类型、不新建日志写入路径 |
| 登录日志消费者与落库 | `LoginInfoNotificationHandler` → `IMonitorLogStore.WriteLoginInfoAsync`（`MonitorLogStore.cs`） | 事件落库、归属地增强、列宽截断全部复用，入口兑换日志自动享受截断与归属地能力 |
| 密码锁定策略键定义 | `MudAdmin.Identity/Authentication/PasswordLockPolicy.cs`、`SharedKernel/Constants/CacheConstants.cs`（`PwdErrCntKey` / `PwdErrLockKey`） | WP-B2 直接清理两键，键名不新增、不改判定逻辑 |
| Social/Xcx 成功日志「真实用户名」范式 | `SocialAuthStrategy.cs` / `XcxAuthStrategy.cs`（`AuthenticateAsync` 返回 `(LoginVo, UserName)`） | WP-B3 以同模式改造 Sms/Email，保持五策略日志语义一致 |
| 字典已注册三端设备类型 | 后端 `InstallSeedData.cs` `sys_device_type`（pc/app/xcx）；前端 `DictEnum.SYS_DEVICE_TYPE`、`dict.json` | WP-F1 直接走 `renderDict(row.deviceType, DictEnum.SYS_DEVICE_TYPE)`，不新增字典、不写硬编码选项 |
| 三端客户端标识唯一来源 | `@mud/foundation` `CLIENT_IDS`（admin/biz/app），后端 `InstallSeedData` 常量 | WP-F1 平台筛选选项与名称映射基于 `CLIENT_IDS` + i18n 词条，不散落魔法字符串；未知 clientKey 回退原文 |
| 搜索表单与查询编排 | `SearchForm`（默认关键词框 + `fields` 支持 `select` + `dict`/`options`）、`useTableQuery` / `resolveQueryFormValues` | WP-F1 增加两个声明式筛选字段；WP-F2 复用 `query/reload` 与完成回调统一刷新选中状态 |
| 查询读模型过滤能力 | `GetSysLoginInfoPageQueryHandler`（`UserName/Ipaddr` 模糊、`ClientKey/DeviceType/Status` 等值、`Keyword` 覆盖账号/IP/地点、时间半开区间） | 后端过滤能力已完整，M1 不改查询语义；WP-T 仅补读模型过滤测试作为回归凭据 |
| 注释/权限/契约门禁 | `OperLogDeclarationArchitectureTests`、`CommentHygieneArchitectureTests`、`pnpm check:i18n`、`check:api-drift` | M1 不新增控制器动作与路径（沿用 `unlock`、`entry/exchange`）；M2 i18n 双向词条由脚本守护；M3 才触发基线更新 |

---

## 0.5 复核验证结论（产品 / 架构 / 开发 / 测试四视角）

> 复核基线为当前仓库代码（未发布）。以下结论均在核对真实源码后得出，结论为「方案总体成立、必要且可实施」，同时修正了 6 处口径与范围问题，已回写本方案后续章节。

### 0.5.1 产品经理视角：问题真实性、必要性与链条完整性

| 编号 | 复核结论 | 证据与判断 |
|---|---|---|
| L1 | **成立，必要且是“三端登录不真实”的主因** | `EntryExchangeHandler.Handle` 在 `IssueCoreAsync` + `IssueWelcomeTicketAsync` 后直接 `return loginVo`，未发布任何 `LoginInfoEvent`；管理端进入业务端/移动端后目标端会话已建立却无日志。 |
| L2 | **成立，严重假成功** | `UnlockLoginAccountCommandHandler` 只删 `PwdErrCntKey`；`PasswordLockPolicy.EnsureNotLockedAsync` 只检查 `PwdErrLockKey`，解锁后仍被拦截。 |
| L3 | **成立，违反 FR-5.9** | `SmsAuthStrategy`/`EmailAuthStrategy` 的 `LoginAsync` 成功日志传入的是 `phoneNumber`/`email`；Social/Xcx 已按 `(LoginVo, UserName)` 记真实用户名，口径不一致。 |
| L4 | **成立** | `RegisterCommands.cs` 成功写 `"3"`，但 `sys_common_status` 种子只有 `0/1`；日志来源取 `AuthOptions.DefaultClientId/DefaultDeviceType` 而非已校验的 `policy`。 |
| L5 | **成立** | 后端 `SysLoginInfoVo`/`SysLoginInfoBo`/查询 Handler 已含 `DeviceType` 及 `clientKey` 等值过滤，前端模型缺 `deviceType`，列表/详情/筛选均未消费。 |
| L6 | **成立** | `index.vue` 的 `canUnlock` 只在 `checkboxChange` 用当前页 `getCheckboxRecords` 计算；`checkboxAll`、删除、批量删除、搜索/重置均不同步；`getCheckedRows` 合并 current + reserve 未去重；无确认、无 loading、无空页回退。 |
| L7 | **成立，且应一步改 POST** | `api/monitor/logininfo/index.ts` 直接拼接未编码用户名且用 GET；项目未发布，保留 GET 无收益，复核结论为随 M1 一并改 POST，不保留兼容路由。 |
| L8 | **成立** | `login-info-modal.vue` 对平台做 `toLowerCase()`；OS 注释称详情可见完整值但实际同样 `split(' or ')` 截断；账号信息拼成单行；无设备类型。 |
| L9 | **成立（口径需精确）** | 列未显式声明 `headerAlign`，与全局 `align: center` 混用导致表头/单元格对齐不一致；`ipaddr/loginLocation/msg/browser/os` 无宽度/溢出策略；工具栏解锁按钮使用 `green + solid + primary` 与其它按钮层级割裂。 |
| L10 | **成立** | `views/monitor/logininfo/` 无 `__tests__`；后端缺入口兑换留痕、解锁双键、登录日志读模型过滤、注册来源字段测试。 |

**产品结论与取舍**：

1. 优先级判断正确：M1 必须先修“日志缺失 + 解锁无效 + 字段失真”，只改前端无法解决监控事实源缺失。
2. 入口兑换「只记成功」合理：票据/设备/入口校验失败属于兑换拒绝而非凭证登录尝试，且 `[OperLog]` 已记录兑换操作，不制造失败噪音。
3. 解锁交互保留“勾选一条失败日志 → 解锁该账号”的低成本心智，通过账号级二次确认与禁用 Tooltip 补齐说明；页面无独立账号锁状态数据源，新增“输入账号解锁”入口属于独立增强，不混入本次修复。
4. 注册日志不扩展公共字典 `sys_common_status`，统一为成功 `0` + `Msg="注册成功"`，避免污染操作/调度日志等共用消费方；消息与导出仍可辨识注册语义。
5. **修正**：注册日志来源应取 `policy.ClientId`/`policy.DeviceType`（`ClientPolicyValidator.RequireEnabled` 已返回并在 try 前校验成功的策略），而不是 `clientInfo.ClientId` 缺失回退默认值——回退值与实际生效策略可能不一致。
6. **修正**：解锁命令语义要求账号非空，POST 改版后在 Handler 内显式拒绝空白 `UserName`，避免误删空后缀缓存键。

### 0.5.2 系统架构师视角：前后端逻辑链条与架构冲突

| 检查项 | 结论 |
|---|---|
| 入口兑换留痕链路 | **完整且不冲突**。`ExchangeEntryTicketCommand` 本身为 `INonTransactionalCommand`；在 `MudAdmin.Identity` 内新增注入 `IMediator`、`TimeProvider`、`ILogger<ExchangeEntryTicketCommandHandler>`，复用同程序集 `LoginEventPublisher.TryPublishAsync`，经既有 `LoginInfoEvent` → `LoginInfoNotificationHandler` → `IMonitorLogStore` 落库/归属地/截断管线。无需新增事件类型、消费者、表或权限码；DI 服务均已在宿主注册，无新服务注册。 |
| 解锁链路 | **完整且不冲突**。`UnlockLoginAccountCommandHandler` 位于 Application，`CacheConstants.PwdErrCntKey/PwdErrLockKey` 来自 `SharedKernel.Constants`，Application 直接引用不反向依赖 Identity；控制器 `SysLoginInfoController.Unlock` 改 `POST /monitor/loginInfo/unlock` + 请求体 `UnlockLoginAccountBody { UserName }`，路径/方法变更仅需刷新 OpenAPI 基线（`-UpdateBaseline` 后人工审查 diff）；权限基线按 Controller.Action 归属，`SysLoginInfoController.Unlock` 仍映射 `monitor:logininfo:unlock`，无需改动。`OperLog` 保留在动作上；由于目标标识改由请求体携带，`TargetRouteKey="userName"` 无法再从路由取值，移除该属性（与 `system/user/resetPwd` 等请求体写操作一致），不扩展共享操作日志中间件。 |
| 策略日志口径链路 | **完整且不冲突**。Sms/Email 返回 `(LoginVo, UserName)` 与 Social/Xcx 完全同构；不新增跨层依赖，`LoginEventPublisher` 兜底异常语义不变。 |
| 注册日志链路 | **完整且不冲突**。`RegisterCommandHandler` 已持有校验后的 `policy`，直接传给私有发布方法；`AuthOptions` 仍用于验证码开关；不触碰 `sys_common_status` 种子、不新增字典类型、不新增配置键。 |
| 前端筛选/展示链路 | **完整且不冲突**。后端 `GetSysLoginInfoPageQuery` / `SysLoginInfoBo` 已支持 `clientKey` 与 `deviceType` 等值过滤，前端 `SearchForm` 的 `fields(name=clientKey/deviceType)` 可直接映射；平台名称基于 `@mud/foundation` 的 `CLIENT_IDS` 做映射，未知值回退原始 `clientKey`，不依赖 `sys_client` 列表额外权限；设备类型走既有 `DictEnum.SYS_DEVICE_TYPE` 与 `renderDict`，不新增字典/硬编码选项；不新增端点、不改 VO，除解锁改 POST 外不触碰契约基线。 |
| 交互与查询链路 | **完整**。`useTableQuery` 的 `onCompleted` 回调统一同步 `checkedRows`；远程排序复用 `addSortParams` + `sortConfig: { remote: true }` 与后端 `OrderByMapper` 白名单（`userName`/`loginTime` 均可被实体属性匹配）；`getCurrentPage`/`setCurrentPage` 为 vxe-grid 公开方法，可用于删除后空页回退。 |
| 时间/JSON/日志/命名门禁 | 新增时间均用 `TimeProvider`；无新增 `JsonSerializerOptions`、无 `logger.LogXxx` 直接调用、无 `DateTime.Now`；新增注释保持中文且满足注释门禁（无工单号/装饰线/超行数）。 |
| 前端边界与预算 | 共享包不新增依赖；`views/monitor/logininfo` 不在 `component-budgets.json.watchedRoots` 受控目录内，原方案“必须满足组件预算”的表述不准确——但为保持可维护性，仍把选中状态逻辑抽到 `use-logininfo-selection.ts`，使 `index.vue` 脚本行数保持可控（≤250 行）。 |

### 0.5.3 高级程序员视角：重复与冗余检查

1. 后端：入口兑换复用 `LoginEventPublisher`，不新建发布入口；`RegisterCommandHandler` 的私有发布方法因分层（Application 不能引用 Identity 的 internal `LoginEventPublisher`）保留，不新增第二套机制；解锁复用 `CacheConstants` 键常量，不重复定义字符串。
2. 前端：平台名称/平台筛选选项唯一来源为 `views/monitor/logininfo/data.tsx` 导出的 `resolveLoginPlatformLabel` 与 `LOGIN_PLATFORM_OPTIONS`，列表、筛选、详情共用，避免两份映射；设备类型渲染复用 `renderDict`；选中/去重/清理逻辑抽到 `use-logininfo-selection.ts`，由组合式函数与页面共享，页面不重复维护 `canUnlock` 状态。
3. `confirmDeleteModal` 增加可选 `warningText` 属性（缺省保持既有文案），供清空登录日志复用时传入“清空全部登录日志（不受筛选影响）”，不复制第二个确认弹窗组件。
4. 不修改共享 `confirmDeleteModal` 的默认中文文案（多页影响，仍按 M3 单独立项）。

### 0.5.4 测试复核：质量门禁补齐情况

1. 原方案测试矩阵方向正确，复核补充以下缺口并纳入最终矩阵：
   - `EntryTicketTests` 需同步更新构造函数装配辅助，补充“成功字段/时钟、失败零发布、发布异常不影响兑换”；
   - 解锁命令补充空白账号拒绝与“解锁后 `PasswordLockPolicy.EnsureNotLockedAsync` 放行”的串联断言；
   - 注册日志补充“非默认 `DeviceType` 与不同 `ClientId` 取自策略”的断言；
   - 登录日志查询读模型测试按 `JobLogQueryTests` 的 Sqlite + `ReadOnlyDatabase` 模式落地（keyword/等值/半开区间/默认降序/注册成功可筛）；
   - 前端新增 `use-logininfo-selection.test.ts` 覆盖去重/状态机，`index.test.ts` 覆盖页面交互与 loading/清理/空页回退，`data.test.ts` 覆盖平台映射与列配置，`login-info-modal.test.ts` 覆盖完整 OS/友好平台+原始标识/设备类型/状态着色，`api/monitor/logininfo/__tests__/index.test.ts` 覆盖 POST 解锁与多 ID 拼接；
   - 契约基线：解锁改 POST 后执行 `./tools/contract-gate.ps1 -UpdateBaseline` 并人工审查 `openapi.baseline.json` diff，确认仅移除旧 GET、新增 POST 与请求体 schema。
2. 既有测试（`AuthStrategyLoginInfoTests`、`RegisterLoginInfoTests`、`LogConsumerTruncationTests`、`LoginInfoCleanJobTests`）保留；其中原先把短信/邮箱成功日志断言为手机号/邮箱的错误期望同步改为真实用户名。

### 0.5.5 方案修订要点（回写至后文）

1. M1 直接完成解锁端点 `POST /monitor/loginInfo/unlock` + `UnlockLoginAccountBody`，不再保留 GET 兼容路由；同步 OpenAPI 基线并人工审查 diff。
2. 注册日志来源使用已校验的 `policy.ClientId` 与 `policy.DeviceType`，并明确空白账号拒绝规则。
3. 解锁 POST 请求体场景下移除 `TargetRouteKey`（与现有请求体写操作一致），保留 `[OperLog]` 审计。
4. 前端新增 `use-logininfo-selection.ts` 与可选 `confirmDeleteModal.warningText`，平台映射与选项集中在 `data.tsx`。
5. 远程排序（`userName`/`loginTime`）前移至 M2；M3 仅保留导出范围提示、共享确认弹窗 i18n 与账号直解锁入口评估。
6. 修正组件预算表述：该页面不在受控目录，但仍以组合式函数控制脚本体量；测试矩阵与文件清单补全上述新增/调整项。

---

## 1. 关键架构决策（ADR）

### AD-1 入口兑换留痕：复用 `LoginInfoEvent` + `LoginEventPublisher`，只记成功

**决策**：在 `ExchangeEntryTicketCommandHandler` 校验票据、设备、客户端策略与入口权限成功并签发令牌后，调用 `LoginEventPublisher.TryPublishAsync` 发布一条成功 `LoginInfoEvent`：
- `UserName` = `loginUser.Username`（真实账号，满足 FR-5.9）；
- `ClientKey` = `policy.ClientId`（目标端标识，如 `mud-biz-2026`）；
- `DeviceType` = `policy.DeviceType`；
- `Ipaddr` / `Browser` / `Os` = `clientInfo.Ip` / `clientInfo.Browser` / `clientInfo.Os`；
- `Status` = `"0"`，`Msg` = 明确的入口进入文案（如 `入口兑换登录成功`，用于区分普通登录）；
- `LoginTime` = `timeProvider.GetUtcNow().UtcDateTime`（禁止 `DateTime.Now`，`DateTimeArchitectureTests` 守护）。

**失败不记日志**：票据无效/过期、设备不匹配、入口无权限等属于票据兑换校验失败，不是凭证登录尝试；为避免重试/枚举制造日志噪音，本改造只记录成功兑换。登录策略层「一次失败一条」口径不变。

**发布时机与兜底**：在 `IssueWelcomeTicketAsync` 之后发布；日志写入异常由 `LoginEventPublisher` 内部捕获降级告警，**绝不回滚已签发令牌或影响兑换结果**。`LoginInfoNotificationHandler` 仍走既有异步落库/归属地/截断管线。

**产生影响**：构造函数增加 `IMediator`、`TimeProvider`、`ILogger<ExchangeEntryTicketCommandHandler>`；需同步修改 `EntryTicketTests` 的装配辅助与新增断言。`auth/entry/exchange` 路径、权限码、OpenAPI 契约不变。

### AD-2 解锁语义修复：同源清理计数键与锁定键

**决策**：`UnlockLoginAccountCommandHandler` 在账号非空时同时删除 `CacheConstants.PwdErrLockKey + userName` 与 `CacheConstants.PwdErrCntKey + userName`（先锁后计数，幂等；两键均为短 TTL 缓存键，无事务必要）；空白账号直接抛 `ServiceException("账号不能为空")`。控制器 `SysLoginInfoController.Unlock` 改为 `POST /monitor/loginInfo/unlock`，请求体 `UnlockLoginAccountBody { UserName }`，删除旧 GET 路由（项目未发布，不保留兼容）。

**理由**：登录拦截唯一依据是 `pwd_err_lock`，只清计数键等于无效；两键均来自 `SharedKernel/Constants`，Application 层直接引用不违反分层（不反向依赖 Identity）。POST + 请求体彻底规避用户名含空格/`/`/`#` 的路径编码问题；`[OperLog]` 仍保留，请求体写操作不设 `TargetRouteKey`（与现有 `resetPwd` 等接口一致）。

**验收口径**：锁定账号解锁后可立即重新登录；未锁定账号解锁为幂等无副作用；空白账号返回业务错误且不删除任何键；操作仍由控制器 `[OperLog]` 审计。

### AD-3 成功日志用户名口径统一：短信/邮箱对齐 Social/Xcx

**决策**：`SmsAuthStrategy` / `EmailAuthStrategy` 的 `AuthenticateAsync` 返回 `(LoginVo, UserName)`，成功日志使用装配出的真实 `Username`；失败日志继续使用提交的手机号/邮箱作为定位标识（失败时账号可能不可知或待排查），与 Social/Xcx 现有实现完全一致。

**测试同步**：`AuthStrategyLoginInfoTests` 中短信/邮箱成功用例断言改为 `"tester"`，并补充「登录成功但提交标识与用户名不同仍记真实用户名」的显式断言，防止回归。

### AD-4 注册日志口径归一：状态 `0` + 真实来源，不改公共字典

**决策**：注册成功日志 `Status` 使用 `"0"`，通过 `Msg="注册成功"` 与普通登录区分；`ClientKey` 取 `Handle` 内已通过 `ClientPolicyValidator.RequireEnabled` 校验的 `policy.ClientId`，`DeviceType` 取 `policy.DeviceType`（失败日志同源使用该策略字段）。

**理由**：`sys_common_status` 被登录日志、操作日志、调度日志共用，语义是成功/失败两态；为注册单独加 `3=注册` 会污染其他消费方并触发种子/字典/i18n 多处同步。前端详情按 `status !== '0'` 判失败、筛选按成功/失败归类，状态归一后自然正确，且「注册」语义保留在消息列与导出中。无需改字典与 `docs/字典消费方索引.md`。

### AD-5 三端展示：消费既有字段 + 声明式筛选，不新增后端契约

**决策**：
1. `frontend/admin/src/api/monitor/logininfo/model.d.ts` 补 `deviceType: string`（后端 `SysLoginInfoVo` 已返回，OpenAPI schema 已包含，仅类型漂移修正）；
2. 列表「登录平台」列改为友好名称渲染：按 `CLIENT_IDS.admin/biz/app` 映射为 i18n 名称（管理端 / 业务工作台 / 移动端），未知值回退原始 `clientKey`，并保留技术标识（如 `Tooltip` 展示原始值），避免自定义客户端被吞；
3. 新增「设备类型」列，使用 `renderDict(row.deviceType, DictEnum.SYS_DEVICE_TYPE)`；
4. 搜索表单增加「平台」select（选项为内置三端 `CLIENT_IDS` 映射名称，不请求 `sys_client` 列表以免依赖额外权限）与「设备类型」select（`dict: DictEnum.SYS_DEVICE_TYPE`），字段名 `clientKey` / `deviceType`，与后端 `SysLoginInfoBo` 绑定一致；
5. 详情弹窗平台展示友好名称 + 原始标识，设备类型显示字典标签；不新增端点、不改 VO、不触发契约基线变更；
6. 平台映射与筛选选项集中导出在 `data.tsx`（`resolveLoginPlatformLabel` / `LOGIN_PLATFORM_OPTIONS`），列表、筛选、详情共用一份，筛选选项 label 使用 i18n 键由 `SearchForm` 统一翻译。

### AD-6 解锁交互：单一选中真源 + 账号级确认

**决策**：
1. 删除分散的 `canUnlock` ref，抽到 `use-logininfo-selection.ts`：`checkedRows` + `getCheckboxRecords()` 与 `getCheckboxReserveRecords()` 按 `infoId` 去重，`canUnlock` 由 `checkedRows` 派生 `computed`（`length === 1 && status === '1'`）；`syncCheckedRows()` 在 `checkboxChange`、`checkboxAll`、`query/reload` 完成回调、删除/清空/搜索/重置/解锁后统一调用；
2. `handleUnlock` 直接以 `checkedRows` 唯一记录为目标，先弹账号级确认（明确用户名与「清除该账号密码错误锁定」），成功后清空勾选（当前行 + reserve）并 `syncCheckedRows()`；
3. 解锁按钮禁用时通过 `Tooltip` 说明前置条件（“请勾选一条登录失败的记录”）；工具栏按钮采用统一轻量层级（导出默认 / 解锁默认 / 清空与批量删除危险色），不复用绿色实心主按钮；
4. 搜索提交/重置、清空日志、单行删除、批量删除完成后统一 `clearCheckboxRow + clearCheckboxReserve + syncCheckedRows`，避免跨筛选隐藏选中残留与批量按钮失真；
5. 行删除/批量删除/清空/解锁增加执行中 loading 与防重复点击（错误提示由 `runtime.http` 统一处理，不重复弹窗、不吞异常导致状态错乱）；
6. 删除后调用 `query()`，若当前页为空且页码 > 1，通过 vxe-grid 的 `getCurrentPage()`/`getTableData()`/`setCurrentPage(page - 1)` 回退上一页；
7. 远程排序：列表 `userName`/`loginTime` 列启用 `sortable`，页面开启 `sortConfig: { remote: true }` 并在代理查询中 `addSortParams`，`sortChange` 触发 `query()`（后端 `OrderByMapper` 白名单已支持）。

**取舍说明**：解锁本质是账号级动作，但本页无独立“账号锁状态”数据源（锁定键在缓存中）。M2 保持“勾选一条失败日志 → 解锁该账号”的低成本心智，通过确认弹窗与禁用提示补齐说明；若后续需要“输入账号直接解锁”入口，作为独立增强评估，不与 bug 修复混做。

### AD-7 测试策略：后端补链路/命令/读模型，前端补页面与纯展示分支

**决策**：M1 新增/修改后端单测（入口兑换、解锁命令、五策略用户名、注册状态与来源）并补登录日志读模型过滤测试；M2 新增 `views/monitor/logininfo/__tests__/use-logininfo-selection.test.ts`、`index.test.ts`、`data.test.ts`、`login-info-modal.test.ts`（mock API 层、复用真实 `useTableQuery` 或页面桩，覆盖选中/解锁/删除状态与平台/设备类型渲染）；前端 API 测试 `api/monitor/logininfo/__tests__/index.test.ts` 覆盖 POST 解锁与多 ID 拼接。既有 `AuthStrategyLoginInfoTests`、`RegisterLoginInfoTests`、`LogConsumerTruncationTests`、`LoginInfoCleanJobTests` 全量保留并随改动更新。

---

## 2. 工作包

### WP-B1 跨端入口兑换登录留痕（P0，M1）

- **落点**：`backend/framework/MudAdmin.Identity/Authentication/EntryExchangeHandler.cs`；测试 `backend/tests/MudAdmin.UnitTests/Identity/Authentication/EntryTicketTests.cs`
- **内容**：
  1. 构造函数注入 `IMediator`、`TimeProvider`、`ILogger<ExchangeEntryTicketCommandHandler>`（日志经 `LoginEventPublisher` 内部源生成输出，处理器本身无需新增 `[LoggerMessage]`）；
  2. 在 `IssueCoreAsync` + `IssueWelcomeTicketAsync` 成功后调用 `LoginEventPublisher.TryPublishAsync(mediator, clientInfo, policy.DeviceType, timeProvider, logger, loginUser.Username, policy.ClientId, "0", "入口兑换登录成功")`；
  3. 保持失败路径不发布日志；不改变令牌签发、欢迎票据与会话语义。
- **验收点**：管理端→业务端/移动端入口兑换成功后，登录日志新增一条 `userName=真实账号、clientKey=目标端标识、deviceType=目标端设备类型、status=0、msg=入口兑换登录成功` 的记录；兑换失败（无效票据/设备不匹配/无入口权限）不产生登录日志；日志发布异常不影响兑换返回令牌。
- **测试**：成功兑换断言恰好发布一条 `LoginInfoEvent` 且字段与时钟符合 AD-1；失败兑换不发布；发布异常时仍返回 `LoginVo`。

### WP-B2 解锁清理锁定键（P0，M1）

- **落点**：`backend/framework/MudAdmin.Application/System/Monitor/SysLogCommands.cs`（`UnlockLoginAccountCommandHandler`）；新增 `backend/tests/MudAdmin.UnitTests/SystemManagement/Logging/UnlockLoginAccountCommandHandlerTests.cs`
- **内容**：账号非空时同时 `RemoveAsync(PwdErrLockKey + userName)` 与 `RemoveAsync(PwdErrCntKey + userName)`；空白账号抛 `ServiceException`。
- **验收点**：连续输错触发的锁定键与计数键同时清除，解锁后可立即重新登录；空用户名显式报错且不删除任何键（测试锁定）。
- **测试**：断言两键均被删除、无其他副作用、空白账号拒绝；串联 `PasswordLockPolicy` 验证解锁后 `EnsureNotLockedAsync` 放行。

### WP-B3 短信/邮箱成功日志用户名修正（P0，M1）

- **落点**：`SmsAuthStrategy.cs`、`EmailAuthStrategy.cs`；测试 `AuthStrategyLoginInfoTests.cs`
- **内容**：`AuthenticateAsync` 返回 `(LoginVo Vo, string? UserName)`，成功日志 `TryPublishLoginEventAsync(userName, clientId, body.DeviceType, "0", "登录成功")`；失败日志保持提交标识。
- **验收点**：短信/邮箱登录成功时日志用户名等于装配用户的真实 `Username`（而非手机号/邮箱）；失败场景行为与消息不变。
- **测试**：更新两成功用例期望为 `"tester"`；保留失败用例标识断言；补充「提交标识≠用户名」回归用例。

### WP-B4 注册日志状态与来源修正（P1，M1）

- **落点**：`backend/framework/MudAdmin.Application/Auth/RegisterCommands.cs`；测试 `RegisterLoginInfoTests.cs`
- **内容**：
  1. 成功日志 `Status` `"3"` → `"0"`，`Msg` 保持 `注册成功`；
  2. `TryPublishLoginEventAsync` 改为接收已校验的 `policy.ClientId` 与 `policy.DeviceType`（成功与失败日志同源，不再读取默认配置）；
  3. 失败日志保持 `"1"` 与异常消息。
- **验收点**：注册成功记录显示为「成功」标签、不被详情标红，可按成功状态筛选；`clientKey`/`deviceType` 反映真实请求来源；无需新增字典值。
- **测试**：更新成功用例断言 `Status="0"`、`Msg="注册成功"`、`ClientKey/DeviceType` 取自请求策略；补充策略 `DeviceType` 非默认值场景断言。

### WP-F1 三端平台与设备类型展示及筛选（P1，M2）

- **落点**：`frontend/admin/src/api/monitor/logininfo/model.d.ts`、`views/monitor/logininfo/data.tsx`、`logininfo-search.vue`、`login-info-modal.vue`、i18n `pages/monitor/logininfo.json`
- **内容**：
  1. `LoginLog` 补 `deviceType: string`；
  2. 平台列：`resolveLoginPlatformLabel(row.clientKey)`（基于 `CLIENT_IDS` 映射 i18n 名称，未知值回退原文；`Tooltip` 显示原始 `clientKey`）；列表/详情共用同一函数，避免两套映射；
  3. 新增「设备类型」列与详情项，走 `renderDict(..., DictEnum.SYS_DEVICE_TYPE)`；
  4. 搜索字段：`platform` 映射字段名 `clientKey` 的 select（选项来自三端内置标识）；`deviceType` select（`dict: DictEnum.SYS_DEVICE_TYPE`）；
  5. 详情平台不再 `toLowerCase()`，改为友好名称 + 原始标识。
- **验收点**：管理端/业务端/移动端登录记录在平台与设备类型两列可明确区分；平台与设备类型筛选与后端 `clientKey`/`deviceType` 等值过滤一致，与关键词、状态、日期可组合；自定义未知客户端显示原始标识不崩溃。
- **i18n**：`zh-CN` / `en-US` 同步新增平台名称、设备类型标题、筛选标签、提示文案，由 `pnpm check:i18n` 与命名空间门禁守护。

### WP-F2 解锁与多选交互状态修复（P1，M2）

- **落点**：`views/monitor/logininfo/index.vue`
- **内容**：
  1. 按 AD-6 抽离 `use-logininfo-selection.ts`，由 `checkedRows` 派生 `canUnlock`，统一去重与刷新点；`checkboxAll`、删除、批量删除、清空、搜索、重置、解锁后全部重算；
  2. 解锁前 `window.modal.confirm` 账号级确认；禁用态 `Tooltip` 说明原因；工具栏按钮移除 `green/solid/primary` 混用，按导出默认、解锁默认、清空与批量删除危险色统一层级；
  3. 搜索提交/重置与清空/单行删除/批量删除后清理当前行与 reserve 选中，防止隐藏选中累积；
  4. 操作 loading 状态与防重复点击；删除后空页回退上一页；清空通过 `confirmDeleteModal` 的可选 `warningText` 显示“清空全部登录日志（不受筛选影响）”。
- **验收点**：单选失败行解锁按钮可用；全选单条失败行时可用；切页/跨页多选时 Count 与按钮状态一致；删除失败行后按钮立即禁用；批量删除后批量按钮禁用；搜索后不再残留上一筛选的隐藏选中；点击解锁出现账号确认且成功后清空选中；重复点击不会重复提交。
- **测试**：见 WP-T 组合式函数与页面行为测试。

### WP-F3 解锁接口改 POST（P1，M1）

- **落点**：`backend/hosts/MudAdmin.Api/Controllers/Monitor/SysLoginInfoController.cs`、`backend/framework/MudAdmin.Api.Contracts/Dtos/System/SysNoticeDtos.cs`（新增 `UnlockLoginAccountBody`）、`frontend/admin/src/api/monitor/logininfo/index.ts`、`backend/tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json`
- **内容**：
  1. 新增请求体契约 `UnlockLoginAccountBody { UserName }`，控制器改为 `[HttpPost("unlock")]` + `[FromBody]`，删除 GET 路由；`OperLog` 移除 `TargetRouteKey`（请求体写操作与现有 `resetPwd` 一致）；
  2. 前端 `userUnlock(username)` 改为 `runtime.http.postWithMsg<void>('/monitor/loginInfo/unlock', { userName: username })`，不再拼接路径；
  3. 后端改动后执行 `./tools/contract-gate.ps1 -UpdateBaseline`，人工审查 `openapi.baseline.json` diff（仅允许移除旧 GET、新增 POST 与请求体 schema），权限基线 `SysLoginInfoController.Unlock → monitor:logininfo:unlock` 保持不变。
- **验收点**：含中文、空格、`/`、`#` 的账号解锁请求成功；旧 GET 路由不再暴露；OpenAPI/契约/权限门禁全绿。

### WP-F4 详情弹窗信息层级修正（P2，M2）

- **落点**：`views/monitor/logininfo/login-info-modal.vue`
- **内容**：
  1. 详情 OS 展示完整原始值（移除 `split(' or ')` 截断），与列表注释口径一致；列表截断逻辑仅在列表保留并说明原因；
  2. 账号信息拆分为独立项或保持单行但限制换行稳定（账号 / IP / 地点分列展示更符合详情阅读，建议拆为「用户账号」「IP 地址」「登录地点」三项，保留现有 i18n 键或新增）；
  3. 补设备类型项、友好平台名称项、状态正确着色（注册状态归一后 `status !== '0'` 语义已正确，M2 保持不变并加注释说明）。
- **验收点**：详情能看到完整 OS、完整地点、平台友好名与设备类型；长文本不撑破弹窗（宽度 550 下换行正常）。

### WP-F5 列表排版与工具栏视觉治理（P2，M2）

- **落点**：`views/monitor/logininfo/data.tsx`、`index.vue`
- **内容**：
  1. 全部列显式声明 `align: 'center'` + `headerAlign: 'center'`（与全局配置对齐），或统一左对齐；本项目采用居中一致；
  2. `ipaddr`/`loginLocation`/`msg`/`browser`/`os` 设 `minWidth/width` + `showOverflow: 'tooltip'`，避免长字段撑乱列宽；
  3. 工具栏按钮顺序与层级：清空（危险色）/ 导出（默认）/ 解锁（默认，带 Tooltip）/ 批量删除（危险色）；移除 `color="green" variant="solid" type="primary"` 混用；
  4. 表格标题、空态与加载态沿用现有 `Page` + `Spin` 模式，不新造样式体系；远程排序配置随列定义一起落地。
- **验收点**：列宽稳定不出现横向挤压；长错误信息截断可读；工具栏主次清晰；深色/浅色主题沿用全局 token。

### WP-T 测试补强（贯穿，M1/M2 必做）

- **后端**：
  - 修改 `EntryTicketTests`（成功发布字段、失败不发布、发布异常不影响结果）；
  - 新增 `UnlockLoginAccountCommandHandlerTests`（双键清理、幂等、空白账号拒绝、解锁后可登录）；
  - 修改 `AuthStrategyLoginInfoTests`（Sms/Email 成功真实用户名）；
  - 修改 `RegisterLoginInfoTests`（状态 0、真实 client/device、非默认设备类型）；
  - 新增 `SysLoginInfoQueryHandlerTests`（Sqlite/FreeSql + `ReadOnlyDatabase`）：keyword 命中账号/IP/地点、clientKey/deviceType/status 等值过滤、时间半开区间、默认 `info_id` 降序、排序白名单、注册日志状态 0 可按成功筛出。
- **前端**：
  - `views/monitor/logininfo/__tests__/use-logininfo-selection.test.ts`：选中去重、`canUnlock` 派生、全选/跨页、清理选中；
  - `views/monitor/logininfo/__tests__/index.test.ts`：mock API 与 `SearchForm`/`VxeGrid` 桩，覆盖勾选联动（单失败行/多行/全选）、解锁确认与调用、删除后状态复位与空页回退、批量删除清空选中、搜索提交/重置清空选中、loading 防重复；
  - `views/monitor/logininfo/__tests__/data.test.ts`：平台标签映射（已知三端/i18n、未知回退）、OS 展示、列定义宽度/对齐/溢出与设备类型列；
  - `views/monitor/logininfo/__tests__/login-info-modal.test.ts`：完整 OS、平台友好名 + 原始标识、设备类型、状态着色；
  - `api/monitor/logininfo/__tests__/index.test.ts`：`userUnlock` POST 请求体与特殊用户名、`loginInfoRemove` 多 ID 拼接、清空与列表参数。
- **回归**：既有 `AuthStrategyLoginInfoTests`、`RegisterLoginInfoTests`、`LogConsumerTruncationTests`、`LoginInfoCleanJobTests` 全绿。

### WP-D 文档与门禁同步（M1/M2 收口）

- `docs/需求说明-01-系统基础设施.md` FR-5.9：补充「入口兑换成功记一条目标端成功日志」「注册成功状态为 0、来源取真实请求客户端」「解锁同时清除失败计数与锁定」「解锁为 POST」口径。
- `docs/需求说明-02-组织机构权限架构.md` FR-2.11 如涉及登录审计条目同步措辞（仅口径澄清，不改权限码）。
- 前端 `frontend/AGENTS.md` 无需新增硬约束；本方案不新增配置键，`backend/config.manifest.json` 不变。
- 解锁改 POST 后同步 `backend/tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json`，人工审查 diff；权限基线不变。
- 前端构建产物与依赖边界未变，不触发 `pnpm gate` 前置构建检查；交付仍按门禁命令执行。

---

## 3. 实施计划与门禁

### 3.1 里程碑

| 阶段 | 优先级 | 范围 | 完成定义（DoD） |
|---|---|---|---|
| M1 数据真实性与止血 | P0 | WP-B1、WP-B2、WP-B3、WP-B4、WP-F3（解锁改 POST）、WP-T（后端 + API 测试）、WP-D | 入口兑换留痕生效；解锁实际生效且端点已改 POST；短信/邮箱成功记真实用户名；注册状态 0 且来源真实；OpenAPI 基线已更新并人工审查；`cd backend && ./tools/gate.ps1` 与 `contract-gate.ps1` 全绿；前端 API 单测与 `pnpm lint && pnpm typecheck && pnpm test:unit` 全绿 |
| M2 三端展示与交互完善 | P1 | WP-F1、WP-F2、WP-F4、WP-F5（含远程排序）、WP-T（组合式函数/页面/数据/弹窗测试）、WP-D | 平台/设备类型展示与筛选上线；解锁与多选状态无漏洞；排版与详情达标；远程排序可用；前端全部门禁绿；后端 Fast 门禁回归绿 |
| M3 可选体验增强 | P2 | 导出范围提示、共享确认弹窗 i18n、账号直解锁入口评估 | 如产品确认后单独立项；`./tools/gate.ps1 -Coverage` 与 `pnpm gate` 全绿 |

### 3.2 关键命令门禁

- 后端 M1：`cd backend && ./tools/gate.ps1`；涉及事件/查询改动先跑窄测试（如 `dotnet test tests/MudAdmin.UnitTests --filter "FullyQualifiedName~EntryTicketTests|FullyQualifiedName~AuthStrategyLoginInfoTests|FullyQualifiedName~RegisterLoginInfoTests|FullyQualifiedName~UnlockLoginAccount|FullyQualifiedName~SysLoginInfoQueryHandlerTests"`），再跑 Fast 门禁；解锁改 POST 后执行 `./tools/contract-gate.ps1 -UpdateBaseline`（人工审 diff）再跑 `./tools/contract-gate.ps1`。
- 前端 M2：`cd frontend && pnpm lint && pnpm typecheck && pnpm test:unit`（`pnpm lint` 已含边界/API 漂移/权限/密钥/i18n/字典登记检查）；修改构建面时追加 `pnpm gate`。
- 脚本体量：`views/monitor/logininfo` 不在 `component-budgets.json` 受控目录内，但选中状态逻辑抽到 `use-logininfo-selection.ts`，保持 `index.vue` `<script setup>` 简洁可控。

---

## 4. 测试与验收策略

### 4.1 自动化测试矩阵

| 测试 | 类型 / 位置 | 断言要点 |
|---|---|---|
| 入口兑换成功留痕 | `Identity/Authentication/EntryTicketTests.cs`（改） | 发布恰好一条 `LoginInfoEvent`：`UserName=loginUser.Username`、`ClientKey=policy.ClientId`、`DeviceType=policy.DeviceType`、`Status="0"`、`LoginTime=注入时钟` |
| 入口兑换失败不写日志 | 同上 | 无效票据/设备不匹配/无入口权限时 `Publish` 零调用 |
| 入口日志异常不影响兑换 | 同上 | `mediator.Publish` 抛异常仍返回 `LoginVo` 且令牌可用 |
| 解锁清双键 | `SystemManagement/Logging/UnlockLoginAccountCommandHandlerTests.cs`（新） | `RemoveAsync(PwdErrLockKey+u)` 与 `RemoveAsync(PwdErrCntKey+u)` 各一次；重复调用幂等；空白账号抛错且不删除 |
| 解锁后可登录 | 同上 / `PasswordLockPolicyTests` | 解锁后 `EnsureNotLockedAsync` 不抛 |
| 短信/邮箱成功用户名 | `AuthStrategyLoginInfoTests.cs`（改） | 成功事件 `UserName=="tester"` 而非手机号/邮箱；失败标识保持提交值 |
| 注册日志口径 | `RegisterLoginInfoTests.cs`（改） | 成功 `Status="0"`、`Msg="注册成功"`、`ClientKey/DeviceType` 取已校验 `policy`（含非默认值）；失败仍 `"1"` |
| 登录日志查询过滤 | `SystemManagement/Logging/SysLoginInfoQueryHandlerTests.cs`（新） | keyword 命中账号/IP/登录地；clientKey/deviceType/status 等值；时间半开 `[begin,end)`；默认 `info_id` 降序；排序白名单；注册成功记录可被 `status=0` 筛出 |
| 前端选择态 | `views/monitor/logininfo/__tests__/use-logininfo-selection.test.ts`（新） | 记录按 `infoId` 去重；仅单条失败行 `canUnlock=true`；全选/跨页/清理选中后同步 |
| 前端页面交互 | `views/monitor/logininfo/__tests__/index.test.ts`（新） | 选中单条失败行→解锁可用；多选/跨页状态一致；解锁确认后调用 `userUnlock(userName)`（POST 载荷）；删除/批量删除/清空/搜索后选中与按钮复位；loading 防重复；删除空页回退上一页 |
| 前端展示与映射 | `views/monitor/logininfo/__tests__/data.test.ts`（新） | 三端平台名称映射 + 未知 clientKey 回退；平台选项值来自 `CLIENT_IDS`；设备类型列走字典；列宽/对齐/溢出配置 |
| 详情弹窗 | `views/monitor/logininfo/__tests__/login-info-modal.test.ts`（新） | 完整 OS 展示；平台友好名与原始标识；设备类型；状态成功/失败着色 |
| 解锁接口载荷 | `api/monitor/logininfo/__tests__/index.test.ts`（新） | `userUnlock` 走 POST 请求体 `{ userName }`（含中文/空格/`/`/`#`）；`loginInfoRemove` 多 ID 拼接正确 |
| 后端回归 | 既有 `AuthStrategyLoginInfoTests` / `LogConsumerTruncationTests` / `LoginInfoCleanJobTests` | 全绿；分页/导出/清理不受影响 |
| 契约回归 | `ContractTests` / `ArchTests` | 解锁改 POST 后更新 `openapi.baseline.json` 并人工审查 diff（仅移除旧 GET、新增 POST 与请求体 schema）；权限基线不变；`contract-gate.ps1` 全绿 |

### 4.2 人工验收（M1 + M2）

1. 三端真实登录（管理端密码、业务端密码、APP 密码/短信/邮箱）后，列表均出现对应 `平台名称 + 设备类型` 记录；成功/失败状态、时间、IP、归属地、浏览器/系统正确。
2. 管理端点“进入业务端/移动端”完成入口兑换后，登录日志出现目标端成功记录，用户名为真实账号而非票据/来源标识。
3. 短信/邮箱成功登录记录在「用户账号」列显示系统用户名；按账号搜索能找到这些记录。
4. 新注册账号后登录日志出现一条「成功 + 注册成功」记录，可被“成功”筛选命中，详情不标红。
5. 触发账号密码锁定后，在登录日志勾选该账号失败记录点击解锁，确认弹窗明示账号，解锁后能立即重新登录；未锁定账号解锁无副作用。
6. 搜索平台（管理端/业务工作台/移动端）与设备类型可与关键词、状态、日期组合，筛选结果与导出范围一致。
7. 勾选单条失败行解锁按钮可用、取消勾选立即禁用；跨页选择计数与按钮一致；搜索/重置/清空/删除后不残留隐藏选中。
8. 含空格/特殊字符的账号解锁请求成功。
9. 详情弹窗完整展示 OS、地点、平台与设备类型；长错误信息在列表以省略展示且不撑乱列宽。

---

## 5. 文件级变更清单

| 文件 | 变更 | 阶段 |
|---|---|---|
| `backend/framework/MudAdmin.Identity/Authentication/EntryExchangeHandler.cs` | 注入 `IMediator`/`TimeProvider`/`ILogger`，成功后经 `LoginEventPublisher` 发布成功 `LoginInfoEvent` | M1 |
| `backend/framework/MudAdmin.Application/System/Monitor/SysLogCommands.cs` | `UnlockLoginAccountCommandHandler` 同时删除 `PwdErrLockKey` 与 `PwdErrCntKey`，空白账号拒绝 | M1 |
| `backend/framework/MudAdmin.Identity/Authentication/Strategies/SmsAuthStrategy.cs`、`EmailAuthStrategy.cs` | 成功日志改用装配结果真实用户名（返回 `(LoginVo, UserName)`） | M1 |
| `backend/framework/MudAdmin.Application/Auth/RegisterCommands.cs` | 注册成功日志 `Status="0"`；来源使用已校验的 `policy.ClientId` 与 `policy.DeviceType` | M1 |
| `backend/hosts/MudAdmin.Api/Controllers/Monitor/SysLoginInfoController.cs`、`backend/framework/MudAdmin.Api.Contracts/Dtos/System/SysNoticeDtos.cs` | 解锁端点改 `POST /monitor/loginInfo/unlock` + `UnlockLoginAccountBody`；移除 `TargetRouteKey` | M1 |
| `frontend/admin/src/api/monitor/logininfo/index.ts` | `userUnlock` 改 POST 请求体 `{ userName }` | M1 |
| `frontend/admin/src/api/monitor/logininfo/model.d.ts` | 补 `deviceType: string` | M2 |
| `frontend/admin/src/views/monitor/logininfo/data.tsx` | 平台映射/选项导出、设备类型列、远程排序列、列宽/溢出/对齐治理 | M2 |
| `frontend/admin/src/views/monitor/logininfo/logininfo-search.vue` | 增加平台（`clientKey`）与设备类型（`deviceType`）筛选字段 | M2 |
| `frontend/admin/src/views/monitor/logininfo/login-info-modal.vue` | 完整 OS、友好平台名称 + 原始标识、设备类型、账号信息分项、状态着色说明 | M2 |
| `frontend/admin/src/views/monitor/logininfo/use-logininfo-selection.ts` | 新增选中状态组合式函数（去重、派生 `canUnlock`、统一清理） | M2 |
| `frontend/admin/src/views/monitor/logininfo/index.vue` | 接入选中组合式函数；确认弹窗与 Tooltip；统一清理选中；loading；删除空页回退；远程排序；按钮层级 | M2 |
| `frontend/admin/src/utils/modal.tsx` | `confirmDeleteModal` 增加可选 `warningText`（缺省保持原行为） | M2 |
| `frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/pages/monitor/logininfo.json` | 新增平台名称、设备类型、解锁确认/提示、清空范围提示等词条（双向同步） | M2 |
| `backend/tests/MudAdmin.UnitTests/Identity/Authentication/EntryTicketTests.cs` | 入口兑换留痕成功/失败/异常兜底断言与构造装配更新 | M1 |
| `backend/tests/MudAdmin.UnitTests/Identity/Authentication/AuthStrategyLoginInfoTests.cs` | 短信/邮箱成功用户名断言更新 | M1 |
| `backend/tests/MudAdmin.UnitTests/Identity/Authentication/RegisterLoginInfoTests.cs` | 状态 0、来源字段断言更新 | M1 |
| `backend/tests/MudAdmin.UnitTests/SystemManagement/Logging/UnlockLoginAccountCommandHandlerTests.cs` | 新增解锁双键清理/空白拒绝/解锁后可登录测试 | M1 |
| `backend/tests/MudAdmin.UnitTests/SystemManagement/Logging/SysLoginInfoQueryHandlerTests.cs` | 新增登录日志读模型过滤/排序测试 | M1 |
| `frontend/admin/src/views/monitor/logininfo/__tests__/use-logininfo-selection.test.ts`、`index.test.ts`、`data.test.ts`、`login-info-modal.test.ts` | 新增选择态、页面交互、展示映射与详情测试 | M2 |
| `frontend/admin/src/api/monitor/logininfo/__tests__/index.test.ts` | 新增解锁 POST 载荷与删除 ID 拼接测试 | M1 |
| `backend/tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json` | 解锁改 POST 后重生成并人工审查 diff（仅移除旧 GET、新增 POST 与 schema） | M1 |
| `docs/需求说明-01-系统基础设施.md`、`docs/需求说明-02-组织机构权限架构.md` | FR-5.9 / FR-2.11 登录日志口径同步 | M1 收口 |

---

## 6. 风险与回滚

| 风险 | 影响 | 应对 |
|---|---|---|
| 入口兑换补日志增加一次通知发布开销 | 入口兑换接口 RT 轻微增加 | 复用既有 `[SkipInbox]` 纯日志消费者与失败兜底；日志失败不影响签发；监控入口兑换 P95 与日志写入告警 |
| 入口兑换只记成功不记失败，安全审计可能质疑 | 失败票据尝试无留痕 | 兑换失败已有 `OperLog` 与平台错误码响应可追踪；如安全要求失败留痕，再单独评估（与登录失败口径不同，不混入 M1） |
| 注册日志状态 `3` 改 `0` 影响既有报表/下游查询 | 依赖 `status=3` 识别注册的外部脚本失效 | 项目未发布，无存量下游；`Msg="注册成功"` 保留可辨识；`docs/需求说明-01` 同步口径 |
| 入口兑换新增构造参数导致现有单测/DI 装配断裂 | 编译或测试失败 | M1 同步更新 `EntryTicketTests` 装配辅助；DI 走既有 Mediator/TimeProvider/Logger 注册，无需新增服务 |
| 前端平台名称映射遗漏新增客户端 | 自定义客户端显示原始标识 | 未知值回退原始 `clientKey` 并 Tooltip 保留技术标识，不隐藏信息；后续可评估从 `sys_client` 拉取名称（需权限） |
| 跨页 reserve 选中与删除/搜索交互仍有边缘情况 | 误删或按钮状态不一致 | 统一 `syncCheckedRows` 入口 + 搜索/重置/清空/删除后清空 reserve；页面测试覆盖跨页与筛选切换场景 |
| 解锁 GET 改 POST 触发契约基线漂移 | `check:api-drift` / 契约门禁失败 | 先改后端，执行 `./tools/contract-gate.ps1 -UpdateBaseline` 人工审 diff（仅允许移除旧 GET、新增 POST 与请求体 schema），再改前端并跑 drift 与权限基线 |
| 解锁请求体化后操作日志目标账号不可见 | 审计目标列显示 `-` | 与现有请求体写操作（`resetPwd`/`changeStatus`）口径一致；`OperLog` 仍记录动作与请求参数，必要时后续统一为 OperLog 增加请求体目标键能力，不阻塞本次 |
| 详情/列表展示改动触发 i18n 门禁 | 前端门禁红 | 词条 zh-CN/en-US 双向同步并跑 `pnpm check:i18n` / `check:i18n-namespaces` |
| 特殊用户名解锁 | 旧 GET 路径含 `/`/`#` 等问题 | 已通过 POST 请求体彻底规避；前端 API 测试覆盖中文、空格、`/`、`#` 载荷 |

**回滚策略**：M1 后端改动均为单文件局部逻辑（入口兑换多一次事件发布、解锁多删一键、日志用户名/状态取值），回滚只需还原提交，无表结构与数据迁移；M2 前端回滚还原 `views/monitor/logininfo/`、模型与 i18n 词条即可；M3 契约变更按“后端 + 基线 + 前端”成组提交与回滚。

---

## 7. 附录：审查问题 → 方案映射

| 审查问题 | 一句话结论 | 方案落点 |
|---|---|---|
| 跨端入口兑换不写登录日志 | 三端进入事实源缺失的根本原因 | WP-B1 + AD-1（M1） |
| 解锁只删计数键不删锁定键 | 解锁“假成功”，锁定依旧 | WP-B2 + AD-2（M1） |
| 短信/邮箱成功记手机号/邮箱 | 违反 FR-5.9，单测固定错误行为 | WP-B3 + AD-3（M1） |
| 注册日志 `status="3"` 无字典且来源默认值 | 详情标红、筛选不可达、来源失真 | WP-B4 + AD-4（M1） |
| 平台列原始 clientId、无 deviceType 列与筛选 | 后端已返回但前端未消费 | WP-F1 + AD-5（M2） |
| `canUnlock` 状态机、跨页选中、批量删除残留、搜索隐藏选中、无确认/loading | 交互状态真假不一致，存在误操作风险 | WP-F2 + AD-6（M2） |
| 解锁 URL 未编码 / GET 写操作 | 特殊账号失败、HTTP 语义不当 | WP-F3（M1 直接改 POST + 基线审查） |
| 详情 OS 截断与注释矛盾、平台小写、信息过载 | 详情信息层级不完整 | WP-F4（M2） |
| 列对齐/溢出/工具栏按钮层级 | 排版与视觉一致性 | WP-F5（M2） |
| 前端零测试、后端缺关键链路测试 | 回归依赖人工，缺陷易复发 | WP-T + AD-7（M1/M2） |

> 后端既有测试（五策略事件条数与兜底、日志截断、清理作业、票据兑换基础行为）覆盖良好，M1 在其上增量补断言；登录日志列表/导出接口契约保持不变，解锁端点按本次复核结论改为 POST 并同步 OpenAPI 基线（人工审查 diff）。

---

## 8. 实施记录（复核后）

| 阶段 | 结论 | 备注 |
|---|---|---|
| 复核与文档修订 | 已完成 | §0.5 记录产品/架构/开发/测试四视角验证结论与 6 项修订 |
| M1 后端与接口 | 已完成 | WP-B1~B4、WP-F3 全部落地；OpenAPI 基线已更新并人工审查（仅解锁改 POST 及相关 Live 路由补齐，权限基线不变） |
| M1/M2 前端与测试 | 已完成 | WP-F1~F5、WP-T 全部落地；新增 `use-logininfo-selection.ts` 与 5 个测试文件 |
| 质量门禁 | 全绿 | 后端 `./tools/contract-gate.ps1`、`./tools/gate.ps1` 通过；前端 `pnpm lint`（0 error）、`pnpm typecheck`、`pnpm test:unit`（含登录日志 23 项）通过 |
| 需求基线同步 | 已完成 | `docs/需求说明-01-系统基础设施.md` FR-5.9、`docs/需求说明-02-组织机构权限架构.md` FR-2.11 已同步新口径 |
| M3 可选项 | 未纳入本次（远程排序已前移 M2） | 导出范围提示、共享确认弹窗硬编码中文 i18n、账号直解锁入口另立项 |
