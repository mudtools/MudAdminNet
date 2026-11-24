# 业务敏感词脱敏实施方案

> 范围：后端 `MudAdmin.Api` 管线 + `System` 模块 + 管理端页面。系统级字段脱敏（`[Sensitive]`/`SensitiveConverter`）保持不变，本方案处理**业务文本中的敏感词**（如把「通信工程」显示为 `#TXGC#`）。

## 1. 目标与边界

### 1.1 目标

- 业务敏感词在**任意 JSON 字符串值**中出现即被替换为别名，不要求管理员配置字段/接口范围。
- 数据库始终保存真实文本；脱敏只发生在 HTTP 边界，开启/关闭无需数据迁移。
- 规则可随时启停，并支持生效时间窗（如 2026-02 开启、2026-03 关闭）。
- 豁免用户（超级管理员、指定角色/权限）看到并提交真实文本。
- 非豁免用户编辑表单回传的别名在进入 Action 之前还原为真实文本（请求体、查询串、表单字段）。
- 非豁免用户不能通过接口写入真实敏感词。

### 1.2 非目标（接受的已知风险）

- **导出/打印不脱敏**：Excel 导出、PDF/打印产物由服务端文件流或前端渲染，不经过响应改写。规则启用期间向非豁免用户交付导出文件即等于交付明文，需业务侧控制导出权限。
- **SSE/长连接、二进制流、文件下载不脱敏**。
- 外层异常处理器在外层中间件产生的错误响应不经过改写（只影响错误文案，不影响业务数据）。
- MCP/OpenAPI/安装向导端点不参与改写。

## 2. 总体架构

```
客户端
  │
  ▼
异常处理 → HTTPS → 响应压缩 → CORS → Serilog → Routing → ApiCrypto → Xss
  → 本地化 → 静态文件 → 认证 → ClientId → 授权 → CurrentUserScope
  → 限流 → RepeatSubmit → OperLog
  → [SensitiveTermMiddleware]  ← 本方案插入点（OperLog 内侧、MapControllers 外侧）
  → 控制器/业务
```

- 位于 `OperLogMiddleware` 之后：操作日志记录的是**已脱敏**的响应，避免日志二次泄漏。
- 位于 ApiCrypto / 响应压缩内侧：改写发生在加密/压缩之前，二者对改写结果无感。
- 输入阶段先于模型绑定，输出阶段包裹 `Response.Body`。

关键组件：

| 组件 | 职责 |
| --- | --- |
| 规则表 `sys_sensitive_term_rule` | 规则持久化（术语、别名、启停、时间窗、豁免角色/权限） |
| `ISensitiveTermRuleSetProvider` | 进程内规则快照，TTL 5 秒，数据库不可用时保留旧快照 |
| `TermAliasMatcher` | 预编译替换器：按来源长度降序最长优先、单次扫描、原文/`\uXXXX` 字节级快速探测 |
| `SensitiveTermJsonRewriter` | JSON 令牌级输出改写（`Utf8JsonReader`/`Utf8JsonWriter`）与 `JsonNode` 输入还原（含写守卫） |
| `SensitiveTermMiddleware` | 管线编排：豁免判定、写守卫、请求还原、响应改写、跳过清单、大小上限 |

## 3. 规则模型

表 `sys_sensitive_term_rule`（FreeSql CodeFirst 自动同步）：

| 列 | 类型 | 说明 |
| --- | --- | --- |
| `rule_id` | bigint | 主键 |
| `term` | varchar(100) | 真实敏感词，非空 |
| `alias` | varchar(100) | 展示别名，非空，如 `#TXGC#` |
| `enabled` | bit | 总开关 |
| `effective_from` | datetime(3) NULL | 生效起点（含），空表示立即 |
| `effective_to` | datetime(3) NULL | 生效终点（不含），空表示长期 |
| `exempt_role_keys` | varchar(500) NULL | 豁免角色标识，逗号分隔；空表示不按角色豁免 |
| `exempt_perms` | varchar(500) NULL | 豁免权限标识，逗号分隔；空表示不按权限豁免 |
| `remark` | varchar(500) NULL | 备注 |
| 审计列 | | `create_by/create_time/update_by/update_time`，`del_flag` 固定 `0` |

不变量与校验：

- `term`、`alias` 去除首尾空白后非空；长度 ≤ 100；不允许空白字符出现在别名中。
- `term` 与其它规则的 `term` 唯一；`alias` 与其它规则的 `alias` 唯一；`term` 不得等于任何规则的 `alias`，`alias` 不得等于任何规则的 `term`（避免双向映射歧义）。
- `alias` 必须包含至少一个非字母数字字符（推荐 `#..#` 包裹），降低与普通文本误撞概率。
- `effective_from < effective_to`（两者都存在时）。
- 角色/权限列表按逗号拆分、去空、去重，单项 ≤ 100 字符。
- **不提供物理删除**，只提供停用：保证历史表单中的别名仍可还原。

生效判定：`enabled && (from == null || now >= from) && (to == null || now < to)`，时间统一按 UTC 比较。

豁免判定（对单条规则）：

- 未登录 → 不豁免（必须脱敏）。
- `LoginUser.IsSuperAdmin` → 豁免。
- 声明了角色且当前用户角色无交集 → 不豁免；声明了权限且当前用户权限无交集 → 不豁免；两者都声明时须同时满足。两者都未声明 → 不豁免（默认全员脱敏）。
- 权限匹配复用 `PermissionChecker.HasAnyPermission` 语义（含 `*:*:*`）。

## 4. 输出改写（响应）

### 4.1 触发条件

- 响应 `Content-Type` 为 `application/json` 或 `+json`。
- 存在对当前用户生效且未豁免的规则。
- 响应体不超过 2 MB；超过则原样透传（JSON 响应记录一次警告日志）。

### 4.2 编码事实与令牌级改写

全局 JSON 编码器为默认 `JavaScriptEncoder.Default`，中文在线上是 `\uXXXX` 转义形式，直接对 UTF-8 字节做字符串替换**不会命中**。因此：

1. 快速路径：用 UTF-8 字节同时扫描原文与 `JavaScriptEncoder.Default.Encode(term)` 的 UTF-8 形式，两者都不存在则原样透传（保证绝大多数响应零拷贝）。
2. 命中后使用 `Utf8JsonReader` 逐令牌读取、`Utf8JsonWriter` 逐令牌写出：
   - 字符串值：`GetString()` 解码 → 应用替换 → 重新写出；
   - 属性名：原样写出，不做替换；
   - 数字/布尔/null：`WriteRawValue`/对应方法原样写出，避免精度与格式漂移；
   - 结构与分隔符由 writer 生成，输出为紧凑 JSON。
3. 替换算法：规则按 `term` 长度降序排列，在每个位置尝试最长匹配；一次扫描完成，不递归替换（别名中即使包含另一个 term 也不会二次替换）。
4. 凭证类属性名（`SensitiveFieldMasker.DefaultFields`：`password`、`token`、`secret`、`authorization`、`cookie`、`idCard`、`bankCard` 等，忽略大小写）跳过替换，避免极端情况下破坏登录/加密报文。

### 4.3 管线处理

- 进入 `next()` 前把 `Response.Body` 换成有上限的缓冲流（2 MB）。
- 未溢出且响应为 JSON 时执行改写，回写字节并修正 `Content-Length`；未命中时回写原始字节。
- 溢出时把已缓冲前缀写给内层流，后续字节直接透传（不阻塞大响应）。
- `next()` 抛异常时恢复 `Response.Body` 并继续抛出。

### 4.4 跳过清单

路径包含以下片段即完全不参与输入与输出改写（`SensitiveTermMiddleware.SkipPathFragments`）：

- `/auth`（登录、验证码、令牌）、`/install`、`/mcp`、`/openapi`、`/scalar`、`/health`
- `/export`（含 `exportPdf`）、`/download`、`/template`（含 `importTemplate`）、`/sse`
- 规则管理端点 `/system/sensitive-term`（管理端需要看到规则原文，访问由权限码控制）

另有以下运行时跳过条件：

- 端点元数据带 `SseEndpointAttribute`（覆盖 `/resource/message`、`/ai/chat/stream` 等非 `/sse` 路径）
- 响应 `Content-Type` 非 JSON、`204/206/304`、存在 `Content-Disposition`（文件下载）
- 请求 `multipart/*`

## 5. 输入改写（请求）

### 5.1 还原来源

输入还原使用**全部规则（含已停用）**的别名→术语映射：规则停用后，用户手中尚未提交的表单仍可能携带别名，必须能落库为真实文本。

### 5.2 处理顺序（写请求）

1. **写守卫**：非豁免用户 + 写方法（POST/PUT/PATCH）+ JSON/表单请求，若任一字符串值（跳过凭证属性名）包含**当前生效**的真实术语，直接返回业务错误 `请求包含受保护的敏感内容，已拒绝`（HTTP 200 + 业务码 400），不做还原、不进入 Action。
2. **还原**：别名→术语替换，同样跳过凭证属性名。
3. 还原后重设请求体与 `Content-Length`。

非写请求（GET/HEAD）只做第 2 步。

### 5.3 各载体

- **JSON 体**：`JsonNode.Parse` → 递归遍历对象/数组 → 字符串 `JsonValue` 替换 → `ToJsonString(UnsafeRelaxedJsonEscaping)`。输入侧不要求字节保真，编码器放宽可读性更好。
- **查询串**：逐个 key 的 value 替换后重建 `QueryCollection`；不改变 key。
- **表单**：`ReadFormAsync` 后逐字段替换（跳过文件与凭证键），重建 `FormCollection`；`multipart` 整体跳过。
- 体大小上限 256 KB；`Content-Length` 超限或读取超限直接跳过（不截断改写）。

### 5.4 豁免用户

豁免用户不还原、不守卫：他们看到与提交的都是真实文本。

## 6. 缓存与刷新

- `SensitiveTermRuleCache` 单例，实现 `ISensitiveTermRuleSetProvider`，经 `IServiceScopeFactory` 创建 scope 读取 `ISensitiveTermRuleReader.ListAllAsync()`。
- TTL 5 秒（`TimeProvider` 计时）：请求命中未过期快照直接返回；过期后单飞刷新（`SemaphoreSlim`）。
- 读取失败：记录警告，继续使用旧快照；无旧快照时返回空集合（等同于功能关闭），不阻断业务。
- 管理端新增/修改后控制器调用 `Invalidate()`，本实例立即生效；集群其它实例最多 5 秒延迟。
- 规则集合在构建时只做快照映射；请求期按用户/时间过滤出生效规则后，`TermAliasMatcher.Create` 再按来源长度降序生成替换表。规则量按管理场景预期（< 1000）设计，单次请求的构造成本可忽略，换取实现简单与无状态并发安全。

## 7. 管理端

- 菜单：`系统管理 → 敏感词规则`，路由 `/system/sensitive-term`，组件 `system/sensitive-term/index`，权限 `system:sensitiveTerm:list`。
- 按钮权限：`system:sensitiveTerm:add`、`system:sensitiveTerm:edit`、`system:sensitiveTerm:query`。
- 接口：`GET /system/sensitive-term/list`、`GET /system/sensitive-term/{ruleId}`、`POST /system/sensitive-term`、`PUT /system/sensitive-term`、`POST /system/sensitive-term/preview`（按当前生效规则预览，忽略豁免，模拟普通用户）。
- 页面能力：列表（术语/别名/启停/时间窗/豁免项/更新时间）、新增、编辑、启停切换、实时预览（输入示例文本，按当前规则返回脱敏结果）。
- 种子数据：菜单 ID `1761400000000000136`，按钮 `1761400000000001072` 起，均在核心 ID 段内；不预置示例规则，避免污染生产。

## 8. 数据与索引

- 唯一索引通过 `UniqueIndexInstaller` 启动安装（与其它业务唯一索引同时机）：
  - `uk_sys_sensitive_term_rule_term_del_flag (term, del_flag)`
  - `uk_sys_sensitive_term_rule_alias_del_flag (alias, del_flag)`
- 不物理删除，`del_flag` 恒为 `0`，唯一约束即等价于全表唯一。
- 交叉冲突（term 与 alias 重叠）由应用层校验兜底，数据库唯一索引不覆盖。

## 9. 安全与性能

- 改写结果只依赖数据库规则与当前用户，不读取请求头中的任何用户可控开关。
- 日志：不记录原文/别名内容。写守卫拒绝按 Warning 记录路径与用户 ID（表单拒绝仅记录路径）；JSON 响应超过改写上限按 Warning 记录路径与上限；规则快照刷新失败按 Warning 记录异常并继续使用旧快照。
- 响应改写仅对 JSON 且 ≤ 2 MB 生效；非命中走字节扫描快速路径。
- 规则数量按管理场景预期（< 1000）设计，匹配为线性扫描 + 最长优先，避免引入额外依赖。

## 10. 测试与验收

### 10.1 自动化测试

- 纯函数：
  - 中文 UTF-8 原文与 `\uXXXX` 转义形式均能改写；
  - 最长优先（`通信工程` 与 `通信` 同时存在时取长者）；
  - 一次替换不递归（别名包含 term 时不再替换）；
  - `term`/`alias` 往返可逆；
  - 凭证属性名跳过；
  - 非 JSON 内容不改写。
- 中间件（`DefaultHttpContext` + 伪规则提供器）：
  - 非豁免用户响应脱敏、豁免用户原样；
  - 未登录脱敏；
  - 时间窗内外；
  - 写守卫拒绝真实术语、允许别名并还原落库；
  - 查询串还原；
  - 停用规则仍参与输入还原、但不参与输出；
  - 跳过路径/SSE/超限透传；
  - `Content-Length` 正确更新。
- 领域校验：唯一性冲突文案、时间窗顺序、别名格式、交叉冲突。
- 门禁：ArchTests / ContractTests / UnitTests / Modules.Demo.Tests / Modules.Workflow.Tests / 离线 IntegrationTests 全绿；前端 `lint` + `typecheck` + `test:unit`。

### 10.2 人工验收

1. 超级管理员新建规则「通信工程 → #TXGC#」并启用。
2. 普通用户打开含「通信工程」的项目详情：显示 `#TXGC#`；超级管理员看到原文。
3. 普通用户编辑该字段不做修改直接保存：数据库仍为「通信工程」。
4. 普通用户把字段改成明文「通信工程」提交：被拒绝。
5. 普通用户按「通信工程」筛选：查询串被还原，结果正确。
6. 关闭规则后：新请求显示原文；停用前已打开的表单提交别名仍能还原。
7. 设置时间窗：窗外显示原文，窗内显示别名。
8. 导出 Excel 不受影响（明文），确认导出权限已收紧。
