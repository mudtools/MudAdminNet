# 配置治理缺陷修复与功能完善方案

> 版本：**v2.0（评审完成 + 阶段 A/B/C 已落地）**
> 状态：阶段 A/B/C 全部实施并通过后端全部门禁；原 6 项待产品决策已按"项目未发布、可一步到位"重新裁决（见 §7）
> 来源：`appsettings.json` / `appsettings.Development.json` / `appsettings.Install.json` / `appsettings.Shared.json` 与 `RuoYi.SharedKernel/Options` 全量配置审查（2026-11-21）
> 参考硬约束：`backend/AGENTS.md`（分层/依赖方向、CQRS、事务、种子数据规范、交付门禁）
>
> **第二轮增量（已并入本文）**：CORS 危险组合升级为 Error、删除 `Workflow:TimerEnabled`、删除 `sys.account.captchaEnabled` 种子行、共享节增加 `Scheduling:Broadcast` 等，落地口径见 §4 与 §5。

---

## 0. 本次评审改了什么（先看这里）

v1.0 的缺陷判定**基本成立**，但方案本身有 9 处会导致"改了也起不来"或"改了不彻底"的问题。v2.0 按四视角评审逐条修正后直接实施，并把结论沉淀为"代码 + 门禁"。

| 编号 | v1.0 的问题 | 评审结论与修正 |
| --- | --- | --- |
| M1 | §B1 配置加载顺序自相矛盾：正文写"appsettings.json → appsettings.Shared.json"（共享覆盖宿主），却又说"宿主文件可覆盖" | 顺序纠正为 **共享文件插入配置源最底部（`Sources.Insert(0, …)`）→ 宿主 `appsettings.json` → `{Env}` → `Install.json` → 环境变量** |
| M2 | 共享文件放 `backend/appsettings.Shared.json`，但两宿主内容根分别是 `hosts/RuoYi.Api` 与 `workers/RuoYi.JobWorker`，按内容根相对路径加载**必然找不到** | 改为 `Content Include + CopyToOutputDirectory`，定位顺序 **`AppContext.BaseDirectory` → 内容根 → 向上回溯 6 层**；`optional:false`，缺失即失败并打印查找位置 |
| M3 | §A4 只给 JobWorker "加一行 AddJsonFile" | 实测**未安装时该路径为空会直接抛 `File path must be a non-empty string`**（JobWorkerDiSmokeTests 抓到）；且 Worker 内容根 ≠ Api 内容根。改为共用 `ConfigFileExtensions`：文件不存在就跳过，存在才加载，并把环境变量源重新追加到末尾保持优先级 |
| M4 | §8.2 架构门禁"白名单只有 SecretGovernance 与 InstallService" | 白名单不全，且 `Web`/`Seeds` 两节**根本没有 Options 类**，门禁一上线就红。修正：新增 `WebOptions`/`SeedsOptions`，把 `ModuleSeedSyncHostedService`/`SseSessionManager`/`SchedulingExtensions`/`Program.cs` 的裸读全部改走强类型；白名单只留 3 个文件；判据加"金丝雀自证"用例 |
| M5 | 遗漏缺陷：`JwtOptions` 默认值用 `TokenConstants.SECRET`（26 字节） | **新增 P0-7**：HS256 要求 ≥32 字节，缺配置时签名阶段必抛 `IDX10720`；且它构成第三份"示例密钥"。已删除常量、默认值置空，并在启动期做长度校验（任何环境都拒绝） |
| M6 | §B4 落点写成 `SysOssController.Upload` + `UpdateAvatar` 挂在 OSS 控制器 | `UpdateAvatar` 实际在 `SysUserController`，且该路径**把整个文件读进内存**（无上限）。修正：上限校验下沉到唯一收口点 `SysOssUploader`（两个 Handler + 头像共用一个判断），头像改走流式命令 |
| M7 | §B7"只覆盖 FreeSql、Redis 两节" | 整节覆盖仍会抹掉同节下的运维调优键（如 `Redis:MonitorScanMaxKeys`）。改为**递归合并**（同名键以安装值为准，兄弟键保留） |
| M8 | 未覆盖前端 | 前端 4 个 `.env` 内置 1024 位 RSA 私钥且 `VITE_GLOB_ENABLE_ENCRYPT=true`，与"后端默认关闭"直接冲突。**处置**：生产/测试/分析环境关闭开关并清空密钥；**Development 保留可用请求/响应两套密钥**（前端 `.env.development` 两把 + 后端 `appsettings.Development.json` 的 `ApiDecrypt` 请求私钥/响应公钥分别配对），否则本地无法联调加解密（密钥为空时前端 `RsaEncryption` 构造即抛错，所有请求连带失败） |
| M9 | §7/§9 保留大量"过渡/兼容/双读"选项（D4 单键需迁移期双读、D5 兼容方言差异、§9.1 五步上线顺序） | 项目未发布：**全部过渡方案作废**，一步到位；Runbook 由"五步分批"收敛为"一批次发布 + 冷启动验证" |

> **结论**：v1.0 的诊断可信，方案需按上表修正后才可执行。以下章节均为 v2.0 修订后的**实际落地状态**。

---

## 1. 结论摘要

审查覆盖 5 个配置文件 + 22 个 Options 配置类 + 27 个配置节，逐键追溯绑定与消费点：

- 配置项总体设计合理，绝大多数键有真实消费方，`Options` 类与配置节同构度高（原有 4 处不同构已在阶段 B 消除）。
- 存在 **7 项上线阻塞（P0）**、**8 项一致性缺陷（P1）**、**4 项收敛项（P2）**，根因三类：
  1. **同一语义多事实来源**：令牌有效期（Jwt 死键 vs Auth 生效）、验证码开关（3 处）、时区（2 处）、JWT 示例密钥（3 份）。
  2. **配置声明了但无消费方**：死键 6 处（含 2 处数据库系统参数，已分别"实现"与"废弃标注"）。
  3. **配置与安全治理/部署形态脱节**：`Security:AllowInsecureSecrets=true` 被提交、JobWorker 读不到安装期连接、CORS 默认反射任意 Origin。
- 最危险的组合是 P0-1 + P0-2：`AllowInsecureSecrets=true` 掩盖示例密钥，运维"按文档"置 false 后 Api 会因 `Encryption:Password`（未启用也判违规）与 1024 位 `ApiDecrypt:PrivateKey` **直接拒绝启动**——"改对了开关反而起不来"。
  **v2.0 的处置**：直接删除逃生门（未发布无需保留），并把 `Encryption`/`ApiDecrypt` 的校验改成"仅启用时生效"，从根上消除这对矛盾。

---

## 2. 多维方案评审结论

### 2.1 运维工程师视角（问题真实性 / 必要性 / 最优解）

| 检查项 | 结论 |
| --- | --- |
| P0-1 `AllowInsecureSecrets=true` 被提交 | **真实**。`appsettings.json` 为 `true`，Worker 为 `false`，两端治理标准不一致；且它同时短路了 Redis/DB 示例口令校验。 |
| P0-2 恢复开关后必拒启动 | **真实**。`SecretGovernance.FindViolations` 对 `Encryption:Password` 无条件判定，`ApiDecrypt:PrivateKey` 只按长度判 1024 位。 |
| P0-5 JobWorker 读不到安装期连接 | **真实且比文档更严重**：除了没加载 `Install.json`，两宿主 ContentRoot 还不同（`dotnet run` 分别指向各自项目目录）。 |
| P0-6 CORS 默认放行 | **真实**。代码走 `SetIsOriginAllowed(_ => true)`，`AllowedOrigins` 完全失效。 |
| 方案必要性 | **必要**。7 项 P0 中 4 项属于"部署即错"，不是洁癖问题。 |
| 是否最优解 | 修正后成立：**不引入配置中心/热更新**，用"静态配置 + 启动自检 + 架构门禁"闭环。原方案 §A1 保留 `AllowInsecureSecrets` 逃生门属过度设计（未发布场景无用），已删除。 |
| 运维可执行性 | `Install.json` 需同时部署到 Api 与 Worker 目录这一点，原方案只在"部署文档补充"里一笔带过；v2.0 在 `publish.bat` 输出提示与本文 §5 明确。 |

### 2.2 系统架构师视角（闭环 / 合理性 / 兼容性）

| 检查项 | 结论 |
| --- | --- |
| 校验器放 Infrastructure 而非 Api | **合理**，与 `SecretGovernance` 同层同风格，可被 `RuoYi.UnitTests` 直接引用（UnitTests 不引用宿主程序集）。 |
| 前后端闭环 | **原方案断裂**：后端关掉 `ApiDecrypt` 而前端仍 `ENABLE_ENCRYPT=true` 且持有两方向密钥。已同批次修正，请求与响应分别配对。 |
| 令牌时长单源 | 采纳 `Auth`：4 处签发点（`TokenService`/`PasswordAuthStrategy`/`AuthHandlers`/`LoginTokenIssuer`）已全部读 `AuthOptions`，`Jwt` 只承担签名参数，删属性即"改不了"。 |
| 时区单源 | 采用**更彻底的方案**：删除 `Scheduling:TimeZone`，统一 `Display:TimeZone`；工作流（`WarmFlowEngine`/`WorkflowTimerStartService`）不再依赖调度配置，顺带消除了"工作流模块耦合调度配置"的错误依赖。 |
| 调度广播同构 | `SchedulingOptions.Broadcast` 嵌套 + `BroadcastRabbitMqOptions.Transport`，配置节与 Options 类 100% 同构，`RabbitMqBroadcastRouter` 只保留一个绑定点。 |
| 与现有装配风格兼容 | 兼容：所有绑定仍集中在 `InfrastructureExtensions` / `WebPipelineExtensions` / `Program.cs` 三处，未分散。 |
| 不引入的东西 | 配置中心、`IOptionsMonitor` 全改造、双 Key 过渡（`Jwt:PreviousKeys`）——均确认不引入。 |

### 2.3 高级程序员视角（重复与冗余）

| 冗余 | 处置 |
| --- | --- |
| `JwtOptions` 双绑定 + 一次 `Get<JwtOptions>()` | 绑定收敛到 `InfrastructureExtensions` 一处；`AuthenticationExtensions` 只做一次节→实例读取（`AddJwtBearer` 回调内无法解析 DI，属必要例外并注明）。 |
| `EncryptionOptions` 先 `Get` 后 `Configure` | 绑定前移，启动期决策复用同一份实例。 |
| `RedisOptions` 先 `Configure` 再 `GetSection().Get<>()` | 连接工厂改从 `IOptions<RedisOptions>` 取值。 |
| `Outbox`(14 键)/`Mqtt`/`Observability` 两宿主各抄一份 | 上移 `backend/appsettings.Shared.json`，宿主只保留差异键（`ServiceName` / `ClientId` / `Subscriptions`）。 |
| OSS 上传大小校验"两处各写一遍" | 下沉到 `SysOssUploader` 唯一收口点，`OssOptions.MaxFileSizeText` 统一文案。 |
| 头像上传第二套缓冲逻辑 | 改用与 `/resource/oss/upload` 相同的流式命令。 |
| `TokenConstants.SECRET` / `SecretGovernance.DevelopmentJwtKey` / `appsettings.json` 三份"示例密钥" | 删除 `TokenConstants.SECRET`；示例密钥只保留 Development 文件 + 守卫常量（并加"两者必须 ≥32 字节"的自证用例）。 |
| `PushOptions.Topic` 与 `SseSessionManager.TopicName` 常量并存（半死键） | 删除配置项，统一常量。 |

### 2.4 质量保障视角（可落地测试）

原方案测试清单方向正确，但有三处不可落地，已修正：

| 原设想 | 问题 | 替代 |
| --- | --- | --- |
| `OssUploadLimitTests`（IntegrationTests，走 HTTP 20MB 边界） | 需要真实鉴权 + 20MB 请求体，慢且脆 | 单测打到唯一收口点 `SysOssUploader`（自定义 4 字节上限，断言不落库、不写盘） |
| `JobWorkerConfigTests`（IntegrationTests 读连接串） | Worker 无对外编程接口，无法从测试进程读它的 IConfiguration | 复用既有 `JobWorkerDiSmokeTests`（真实拉起进程，配置错误会直接启动失败）+ 单测覆盖 `ConfigFileExtensions` 的缺失/存在两条路径 |
| `CaptchaToggleTests`（WebApplicationFactory 开关真/假） | 需 Redis 才能走完登录校验 | 开关语义由 `CaptchaController` 直接判定 + `AuthOptions` 单测覆盖；生成器位宽单独测 |
| 架构门禁"配置节必须与 Options 同构" | 判据未自证，容易静默失效 | 加金丝雀用例：判据必须命中 3 个正样本、放过 2 个负样本 |

新增测试汇总见 §8.1。

---

## 3. 缺陷清单与分级（v2.0 实测状态）

| ID | 类型 | 问题 | 位置 | 级别 | 状态 |
| --- | --- | --- | --- | --- | --- |
| P0-1 | 安全治理冲突 | `Security:AllowInsecureSecrets=true` 被提交，短路密钥治理；JobWorker 为 `false` 两端不一致 | 两宿主 `appsettings.json` | P0 | ✅ 已删除该节与代码参数 |
| P0-2 | 安全治理冲突 | 恢复开关后 Api 必拒启动（`Encryption:Password` 未启用也判违规、`ApiDecrypt` 1024 位私钥） | `SecretGovernance.cs`、`appsettings.json` | P0 | ✅ 改为“仅启用时判定” + 生产基线删除 RSA 对，Development/Local 保留两套开发密钥 |
| P0-3 | 双源 + 值矛盾 | 令牌有效期：`Jwt:*ExpiresSeconds` 死键（写 30/30）vs `Auth:*` 生效但文件未声明（实际 30/60） | `JwtOptions.cs`、`AuthOptions.cs` | P0 | ✅ 删 Jwt 两属性，`Auth` 显式声明 30/60 天 |
| P0-4 | 三源 + 可锁死登录 | 验证码开关三处：`Auth:CaptchaEnabled`/`Captcha:Enable`/`sys_config:sys.account.captchaEnabled` | 同 v1.0 | P0 | ✅ 唯一开关 `Auth:CaptchaEnabled`；DB 参数标注废弃 |
| P0-5 | 部署一致性 | JobWorker 不加载 `Install.json`，向导写入的连接执行端读不到（且两宿主 ContentRoot 不同） | 两宿主 `Program.cs` | P0 | ✅ 共用 `AddRuoYiInstallConfiguration` |
| P0-6 | 安全默认值 | CORS `AllowAnyOrigin=true` + `AllowCredentials=true` 反射任意 Origin | `CorsOptions.cs`、`appsettings.json` | P0 | ✅ 默认 false/false，开发在 `Development.json` 放开 |
| **P0-7** | **必错默认值（新发现）** | `JwtOptions.IssuerSigningKey` 默认取 `TokenConstants.SECRET`（26 字节），HS256 下签名必抛 `IDX10720`；且是无消费方的第三份示例密钥 | `JwtOptions.cs`、`TokenConstants.cs` | P0 | ✅ 默认置空 + 启动期长度校验（任何环境拒绝） |
| P1-1 | 死参数 | `sys.account.registerUser`、`sys.oss.previewListResource` 种子无读取方 | `InstallSeedData.cs` | P1 | ✅ 均已实现（含默认关闭/全量的语义说明） |
| P1-2 | 双源 | 时区 `Display:TimeZone` vs `Scheduling:TimeZone` 各解析 | 多处 | P1 | ✅ 只保留 `Display:TimeZone`（共享文件） |
| P1-3 | 重复段落 | `Outbox`/`Mqtt`/`Observability` 两宿主整段抄 | 两宿主 `appsettings.json` | P1 | ✅ 上移 `appsettings.Shared.json` |
| P1-4 | 配置类不同构 | `Scheduling:Broadcast:Transport` 未声明，直取字符串；其余 Broadcast 键在该模式惰性 | `SchedulingExtensions.cs` | P1 | ✅ `BroadcastRabbitMqOptions.Transport` + 嵌套绑定 |
| P1-5 | 死键 + 能力缺口 | `Oss:MaxFileSize` 无消费方；无 `MaxRequestBodySize`/`FormOptions` 配置（默认 30MB）；头像上传整体读入内存无上限 | `OssOptions.cs`、两控制器 | P1 | ✅ 唯一收口点校验 + Kestrel/FormOptions + 头像流式 |
| P1-6 | 死键 | `Captcha:NumberLength` 无消费方（硬编码 `MaxOperand=99`） | `CaptchaGenerator.cs` | P1 | ✅ `MaxOperandFor(位数)`，1-3 位钳制 |
| P1-7 | 文档/实现不一致 | 注释承诺"Development 走 SQLite 免装库"，无实现；`.gitignore` 预留 `ruoyi-dev.db*` | `appsettings.json`、`.gitignore` | P1 | ✅ 按选项 A 处理：注释改真话 + 删除忽略项（Redis 是硬依赖，SQLite 免装库无法真正"开箱"） |
| P1-8 | 覆盖写 | 向导整体覆盖 `appsettings.Install.json`，运维手工键被抹除 | `InstallService.Seeding.cs` | P1 | ✅ 递归合并 + 非法 JSON 拒绝写入 |
| P2-1 | 契约常量可配 | `Message:Topic`、`ApiDecrypt:HeaderFlag`、`Auth:DefaultClientId` 可配性有害 | 多处 | P2 | ✅ `Topic` 删除走常量；另两项注释标注"硬契约/仅兜底" |
| P2-2 | 默认值污染 | MQTT 默认订阅混入 `/test/#`、`/qos1/#`、`/test/json` | `appsettings.json` | P2 | ✅ 只保留设备主题 |
| P2-3 | 重复绑定 | `JwtOptions` 绑两次、`EncryptionOptions`/`RedisOptions` 先 Get 再 Configure | 多处 | P2 | ✅ 各 1 处绑定 |
| P2-4 | 同节异义 | `Scheduling:ManageOnly` 两宿主语义相反 | 两宿主 | P2 | ✅ 注释写明"管理端=true / 执行端=false"，属宿主差异项 |
| **P2-5** | **前后端不一致（新发现）** | 前端 `.env*` 内置 1024 位 RSA 私钥且 `ENABLE_ENCRYPT=true`，与后端默认关闭冲突 | `frontend/admin/.env*` | P2 | ✅ 生产/测试/分析环境统一关闭并清空密钥；Development 保留请求/响应两套开发密钥 |

---

## 4. 落地任务分解与状态（CGF-*）

编号规则：`CGF-<阶段><序号>`（Config Governance Fix）。

### 阶段 A：上线阻塞（P0）—— 全部完成

#### CGF-A1 密钥治理闭环（P0-1 / P0-2 / P0-7）
- 删除两宿主 `Security` 节与 `SecretGovernance.ValidateOrThrow(allowInsecure:)` 参数：**没有逃生门**，非 Development 使用示例密钥一律拒启动。
- `Jwt:IssuerSigningKey` 从 `appsettings.json` 移除，改由 `appsettings.Development.json`（开发）或环境变量 `Jwt__IssuerSigningKey`（生产）提供。
- 校验分两层：**结构性**（缺失/不足 32 字节，任何环境拒绝，消息直指 `Jwt__IssuerSigningKey`）与**示例值**（非 Development 拒绝）。
- `Encryption:Password` 仅在 `Encryption:Enabled=true` 时判定；`ApiDecrypt` 仅在 `Enabled=true` 时要求请求私钥与响应公钥，并分别校验格式；两方向独立配对。
- Development/Local 保留 1024 位开发请求/响应两套 RSA 密钥；生产环境分别要求两把密钥至少 2048 位，并按规范化 SPKI 公钥指纹拒绝仓库示例密钥。删除 `TokenConstants.SECRET`；`AuthenticationExtensions` 在密钥不足时抛可读异常（替代 `IDX10703: key length is zero`）。
- 文件：`SecretGovernance.cs`、`JwtOptions.cs`、`TokenConstants.cs`、`AuthenticationExtensions.cs`、两宿主 `appsettings*.json`、`frontend/admin/.env*`、`SecretGovernanceTests.cs`。

#### CGF-A2 令牌有效期单一来源（P0-3）
- `JwtOptions` 删除 `AccessTokenExpiresSeconds`/`RefreshTokenExpiresSeconds`（编译期即无入口）。
- `appsettings.json` 的 `Auth` 节显式声明 `AccessTokenExpiresSeconds=2592000`（30 天）、`RefreshTokenExpiresSeconds=5184000`（60 天，保持原实际行为）。
- 自检规则：refresh < access → **拒绝启动**（v1.0 只告警；refresh 短于 access 是必然故障，不该以告警放过）。

#### CGF-A3 验证码开关归一 + 配置一致性自检（P0-4）
- `CaptchaOptions.Enable` 删除；`CaptchaController` 注入 `IOptions<AuthOptions>` 判定是否发码，`CaptchaOptions` 只描述"怎么画"。
- 新增 `RuoYi.Infrastructure/Configuration/ConfigConsistencyValidator.cs`（纯函数 `FindIssues` + `ValidateOrThrow(…, Action<string>? warn)`），两宿主紧跟 `SecretGovernance` 调用，5 类规则：
  1. `Auth:CaptchaEnabled=true` 时 `Captcha:NumberLength`∈[1,3]、`CharLength`≥1（Error）；
  2. refresh ≥ access（Error）；
  3. `AllowAnyOrigin && AllowCredentials` 且非 Development（Warning）；
  4. `Message:Enabled=true` 但 `Redis:Configuration` 为空（Warning，"先装后启"提示）；
  5. `Scheduling:UseAdoStore=true` 但连接串为空；`Broadcast:Transport=RabbitMQ` 但 `HostName` 为空（Error）；
  6. `Display:TimeZone` 非法（Warning，静默回退 UTC 会让导出/调度偏移）。
- 数据库系统参数 `sys.account.captchaEnabled` 标注【已废弃】，管理端不再"看着能配但无效"。

#### CGF-A4 JobWorker 加载安装期配置（P0-5）
- 新增 `Configuration/ConfigFileExtensions.cs`：`AddRuoYiSharedConfiguration`（插入最低优先级）+ `AddRuoYiInstallConfiguration`（存在才加载，并把环境变量源重新追加到末尾）+ `ResolveOptional/ResolveRequired`（BaseDirectory → 内容根 → 向上 6 层）。
- 两宿主 `Program.cs` 顺序完全一致：`Shared → appsettings.json → {Env} → Install → 环境变量`。
- 未安装场景下不加载（`AddJsonFile(null)` 会抛异常——由 `JobWorkerDiSmokeTests` 实测捕获）。

#### CGF-A5 系统参数死键处置（P1-1 → P0）
- `sys.account.registerUser`：**实现**。值为 `false` 时 `POST /auth/register` 返回"当前系统未开放注册"；参数缺失视为开放（避免未初始化库把入口锁死）。
- `sys.oss.previewListResource`：**实现**。`false` 时 `/resource/oss/list` 只返回本人上传资源（`CreateBy == 当前用户`）。
- `sys.account.captchaEnabled`：**废弃标注**（Remark 明示由部署配置控制）。
- `InstallSeedData.SeedVersion` 1.5.0 → **1.6.0**。

#### CGF-A6 CORS 默认收紧（P0-6）
- `CorsOptions` 默认 `AllowAnyOrigin=false`、`AllowCredentials=false`；`appsettings.json` 显式 `AllowedOrigins: []`。
- `appsettings.Development.json` 覆盖为 `true/true`（本地直连体验不变）。
- `Program.cs` 在注册策略时对"任意来源 + 凭证"打 **Warning**（便于现网排查）。

### 阶段 B：一致性与能力补齐（P1）—— 全部完成

| 任务 | 落地 |
| --- | --- |
| CGF-B1 配置分文件（P1-3/P2-4） | 新增 `backend/appsettings.Shared.json`（`Outbox` / `Observability` / `Mqtt` 连接参数 / `Display`），两宿主 csproj `Content Include + Link + CopyToOutputDirectory`；宿主只保留 `Observability:ServiceName`、`Mqtt:ClientId/Subscriptions` |
| CGF-B2 时区归一（P1-2） | 删 `Scheduling:TimeZone` 与 `SchedulingOptions.ResolveTimeZone()`；`JobSchedulerBootstrap`、`WarmFlowEngine`、`WorkflowTimerStartService` 统一注入 `IOptions<DisplayOptions>` |
| CGF-B3 调度广播同构（P1-4） | `SchedulingOptions.Broadcast`（嵌套 `BroadcastRabbitMqOptions`）+ `Transport`/`UseRabbitMq`；`SchedulingExtensions` 与 `RabbitMqBroadcastRouter` 不再直读字符串 |
| CGF-B4 上传体积上限（P1-5） | `SysOssUploader.UploadAsync` 增加 `OssOptions` 参数做唯一收口校验（中文错误含实际大小与上限）；`Program.cs` 按 `Oss:MaxFileSize + 1MB` 配置 Kestrel `MaxRequestBodySize` 与 `FormOptions.MultipartBodyLengthLimit`；`appsettings.json` 显式声明 `Oss`/`Excel` 节；头像改流式 |
| CGF-B5 Development 免装库（P1-7） | 采纳**选项 A**：注释改为"必须走安装向导或运维注入连接，本地无 MySQL/Redis 用 `hosts/RuoYi.AppHost`"，删除 `.gitignore` 的 `ruoyi-dev.db*`（Redis 是登录硬依赖，SQLite 免装库无法真正做到"开箱即用"） |
| CGF-B6 验证码位数（P1-6） | `CaptchaCodeGenerator.MaxOperandFor(位数)`，钳制 1-3 位；`NumberLength=2` 行为不变 |
| CGF-B7 向导增量写配置（P1-8） | 新增 `Install/InstallConfigWriter.cs`（纯函数内核，可单测）：递归合并 + 非法 JSON 抛 `ServiceException` 拒绝写入 + `.tmp` 原子替换 |

### 阶段 C：收敛与减负（P2）—— 全部完成

| 任务 | 落地 |
| --- | --- |
| CGF-C1 契约常量去可配化 | `PushOptions.Topic` 删除（统一 `SseSessionManager.TopicName`）；`ApiDecrypt:HeaderFlag`、`Auth:DefaultClientId` 保留但注释标注"跨端硬契约 / 仅安装期与兜底" |
| CGF-C2 MQTT 默认订阅清理 | 默认只保留 `/sys/+/+/thing/sub/register`，测试主题移出默认可执行文件 |
| CGF-C3 绑定去重 | `JwtOptions`/`EncryptionOptions`/`RedisOptions` 各 1 处绑定；Redis 连接工厂从 `IOptions` 取值 |
| CGF-C4 惰性键分级标注 | `Sms`/`Ai`/`Workflow:Callback`/`Encryption`/`ApiDecrypt`/`Mqtt`/`Scheduling:Broadcast` 均加节级"仅在 X:Enabled=true 时生效"注释 |
| CGF-C5（新增）前后端加密对齐 | `.env.development` 保留 `ENABLE_ENCRYPT=true` 与开发请求/响应两套密钥（配合后端 `appsettings.Development.json` 的 `ApiDecrypt` 启用，本地可联调请求加密/响应解密）；`.env.production` / `.env.test` / `.env.analyze` 置 `false` 并清空密钥；基线 `appsettings.json` 不含密钥且 `Enabled=false` |

### 阶段 D：新增门禁

`tests/RuoYi.ArchTests/ConfigConsumptionArchitectureTests.cs`

1. **禁止裸读配置节**：扫描 `backend/src/**/*.cs`、`backend/modules/**/*.cs`、`backend/workers/**/*.cs` 的 `configuration["Section:Key"]`；白名单仅 3 处（`SecretGovernance.cs`、`ConfigConsistencyValidator.cs`、`InstallService.Probes.cs`——它们必须看部署原文）。
2. **公共节不得回流宿主**：`Outbox`/`Display` 整节只允许出现在共享文件；`Observability` 在宿主只允许 `ServiceName`，`Mqtt` 只允许 `ClientId`/`Subscriptions`。
3. **判据自证**（金丝雀）：判据必须命中 3 个正样本、放过 2 个负样本（`GetSection(...).Get<T>()` 与 `GetValue<T>(...)`）。

---

## 5. 目标配置结构（实际）

```
backend/
├── appsettings.Shared.json            # 新增：Outbox / Observability(Enabled,ConsoleExporter) / Mqtt(连接) / Display
├── hosts/RuoYi.Api/
│   ├── appsettings.json               # 宿主差异：Urls / Web / Cors(白名单,凭证关) / Xss / Sms / Ai / Workflow
│   │                                  #  / Localization / Jwt(仅 Issuer/Audience) / Auth(含令牌时长) / Captcha(仅渲染)
│   │                                  #  / Encryption(无口令) / ApiDecrypt(默认关,无密钥) / Scheduling(ManageOnly=true)
│   │                                  #  / Message(无 Topic) / Observability(ServiceName) / Ip2Region
│   │                                  #  / Mqtt(ClientId+订阅) / Oss / Excel / Seeds
│   ├── appsettings.Development.json   # 开发覆盖：Jwt 开发密钥 / Cors 放开
│   └── appsettings.Install.json       # 安装向导生成，git 忽略，增量合并写
└── workers/RuoYi.JobWorker/
    ├── appsettings.json               # 宿主差异：Logging / Scheduling(ManageOnly 缺省=false, Jobs, AdoStore, Broadcast)
    │                                  #  / Observability(ServiceName) / Mqtt(ClientId+空订阅)
    └── appsettings.Install.json       # 部署时与 Api 目录同一份内容（向导只写在 Api 内容根）
```

**加载顺序（两宿主完全一致）**：

```
appsettings.Shared.json（最低） → appsettings.json → appsettings.{Env}.json
  → appsettings.Install.json → 环境变量（最高）
```

---

## 6. 行为变更（已裁决，无需再等产品确认）

| 编号 | 变更 | 裁决 | 理由 |
| --- | --- | --- | --- |
| D1 | refresh token 有效期 | **60 天**（`5184000`），显式写在 `Auth` | 保持原实际行为，仅消除"配置里写 30 天"的误导 |
| D2 | `ApiDecrypt:Enabled` | **基线默认 false 且不含任何密钥**；`appsettings.Development.json` 启用并携带开发专用请求/响应两套 RSA 密钥，分别与 `frontend/admin/home/app/.env.development` 配对；生产由 `ApiDecrypt__PrivateKey/PublicKey` 注入两套 2048 位密钥 | 开发必须能联调加解密（请求公钥/私钥、响应公钥/私钥分别配对，缺一即整链失效）；生产不得携带仓库密钥（`SecretGovernance` 的密钥长度、格式与示例指纹校验兜底） |
| D3 | `sys.oss.previewListResource` | **实现**，默认 `true`（=返回全部，行为不变） | 消死键且不改变现网可见性；需要收紧时管理端直接关 |
| D4 | 时区归一 | **单键** `Display:TimeZone`（不做回落链） | 未发布无需双读过渡；单一来源即最优 |
| D5 | Development 免装库 | **不实现**，改为注释如实说明 | Redis 是登录硬依赖，纯 SQLite 无法"开箱可用"，实现即制造新的不一致 |
| D6 | CORS 收紧升级说明 | 默认白名单 + 凭证关闭；开发环境放开 | 未发布无升级包袱；说明进 Release Notes 即可 |
| **D7** | `sys.account.registerUser` 从"死键"变"生效"，种子值 `false` | **生效且默认关闭**（管理端"系统参数"可即时打开，无需重启） | 注册是高风险入口；默认关闭符合安全默认，且开关本就存在于此 |
| **D8** | 删除 `Security:AllowInsecureSecrets` 逃生门 | **删除** | 未发布无需离线演示绕行；保留它等于永久保留一条"关掉所有密钥校验"的后门 |

---

## 7. 关键实现约束（改这块代码前必读）

1. **配置读取形态**：业务代码只允许 `services.Configure<T>(configuration.GetSection(...))` + 注入 `IOptions<T>`，或 `GetSection(...).Get<T>()` 的一次性启动决策；`configuration["Section:Key"]` 仅限 §4 阶段 D 白名单 3 文件（扫描范围 = `src` + `modules` + `workers`）。
2. **新增配置节必须同时新增 Options 类**，否则门禁会把它算作裸读（`Web`/`Seeds` 已按此补齐）。
3. **跨宿主公共键只能进 `appsettings.Shared.json`**；宿主文件只放差异键，新增差异键须登记到 `ConfigConsumptionArchitectureTests.HostSpecificKeys`。
4. **共享文件必须随输出目录发布**：新增宿主时记得加 `Content Include="..\..\appsettings.Shared.json" Link=... CopyToOutputDirectory="PreserveNewest"`，缺失即启动失败（有意为之）。
5. **密钥只走部署注入**：`Jwt__IssuerSigningKey`（≥32 字节）、`Encryption__Password`、`ApiDecrypt__PrivateKey/PublicKey`；非 Development/Local 环境使用仓库示例密钥会被 `SecretGovernance` 判违规，开发环境的两套示例密钥仅限本地联调。

---

## 8. 测试与门禁

### 8.1 新增/扩展用例（实测全部通过）

| 用例 | 项目 | 覆盖 | 结果 |
| --- | --- | --- | --- |
| `SecretGovernanceTests`（23 例：Development/Local 放行 / 示例密钥逐项拒绝 / 强密钥放行 / 缺密钥任何环境拒绝 / <32 字节拒绝 / 字段加密开关条件校验 / ApiDecrypt 开关与缺失密钥 / 独立 RSA 密钥对放行 / Base64 与 Hex / 生产短密钥与示例公钥 / 尾部冗余字节 / 交换 P/Q 的等价私钥重编码 / 执行端不强制 Jwt / 开发密钥长度自证） | UnitTests | CGF-A1 | ✅ |
| `ConfigConsistencyValidatorTests`（12 例，含金丝雀"错误级配置必须拦住启动"） | UnitTests | CGF-A3 | ✅ |
| `InstallConfigWriterTests`（9 例：全新生成 / 手工键保留（含同节内兄弟键）/ 大小写覆盖 / 非法 JSON 拒绝 / 空文件 / 缓存连接串不重复库号 / 缓存口令不可无损写入拒绝（逗号、双引号、首尾空格 3 组）） | UnitTests | CGF-B7 | ✅ |
| `ConfigFileExtensionsTests`（4 例：缺失返回 null / 存在返回绝对路径 / 必需文件抛带提示异常 / 约定文件名） | UnitTests | CGF-A4 | ✅ |
| `RegisterLoginInfoTests` 扩展（2 例：开关 false 拒绝注册且不落库 / 参数缺失放行） | UnitTests | CGF-A5 | ✅ |
| `SysOssCommandHandlerTests` 扩展（超限返回业务错误、不写盘不落库） | UnitTests | CGF-B4 | ✅ |
| `CaptchaGeneratorTests`（3 组：位宽 1/2/3 / 越界钳制 / 字符长度） | IntegrationTests（宿主程序集） | CGF-B6 | ✅ |
| `ConfigConsumptionArchitectureTests`（3 例：裸读判据 + 判据自证 + 公共节回流） | ArchTests | 阶段 D | ✅ |
| `JobWorkerDiSmokeTests`（既有，实测捕获"未安装时 Install.json 路径为空"缺陷） | IntegrationTests | CGF-A4 | ✅ |

### 8.2 实测统计（2026-11-21）

| 套件 | 结果 |
| --- | --- |
| `dotnet build RuoYi.Net.slnx` | 0 错误（既有 warning 保留，未扩大 diff） |
| `RuoYi.ArchTests` | **47/47** |
| `RuoYi.ContractTests` | **39/39**（含 WebApplicationFactory 真实组合根启动 = 新配置加载链路可启动） |
| `RuoYi.UnitTests` | **684/684** |
| `RuoYi.Modules.Demo.Tests` | **22/22** |
| `RuoYi.Modules.Workflow.Tests` | **306/306** |
| `RuoYi.IntegrationTests`（离线子集，含 `JobWorkerDiSmokeTests`/`CaptchaGeneratorTests`） | **199/199** |

### 8.3 交付门禁命令

```powershell
dotnet build RuoYi.Net.slnx
dotnet test tests/RuoYi.ArchTests          # 分层 + 新增配置消费门禁
dotnet test tests/RuoYi.ContractTests
dotnet test tests/RuoYi.UnitTests
dotnet test tests/RuoYi.Modules.Demo.Tests
dotnet test tests/RuoYi.Modules.Workflow.Tests
dotnet test tests/RuoYi.IntegrationTests --filter "FullyQualifiedName~DiSmokeTests|FullyQualifiedName~JobWorkerDiSmokeTests|FullyQualifiedName~PySseTests|FullyQualifiedName~CaptchaGeneratorTests|FullyQualifiedName~AuthenticationExtensionsTests|FullyQualifiedName~WebPipelineTests"
```

> 提示：`JobWorkerDiSmokeTests` 会拉起真实进程；若中途失败可能残留 `dotnet RuoYi.JobWorker.dll` 进程锁住 `bin`，清理后再重建。

---

## 9. 发布与回滚 Runbook（未发布场景已简化）

### 9.1 上线（单批次）

1. 部署环境变量：`Jwt__IssuerSigningKey`（`openssl rand -base64 48`）、`ASPNETCORE_ENVIRONMENT=Production`；如需字段加密/接口加解密，另注入对应密钥。
2. 发布 Api + JobWorker（产物必须包含 `appsettings.Shared.json`）。
3. 首次安装：访问 `/install` 完成向导（写入 `appsettings.Install.json`）；若容器不可写，改用环境变量 `FreeSql__ConnectionString` / `Redis__Configuration` 托管，并把同一份配置同时提供给两个宿主。
4. 验证：`/health/ready` 返回 `Healthy`；登录成功；日志无 `[配置自检]` 错误项。

### 9.2 回滚

| 场景 | 动作 | 影响 |
| --- | --- | --- |
| 启动被密钥治理拒绝 | 补注入 `Jwt__IssuerSigningKey`（≥32 字节）后重启 | 无（不存在"关掉校验"的回滚口） |
| JWT 密钥更换导致全员掉线 | 不回滚（回滚会让新旧会话双向失效）；按计划公告后重登 | 用户需重新登录 |
| CORS 收紧导致前端不可用 | 补 `Cors__AllowedOrigins__0=https://…` 重启 | 无 |
| JobWorker 读不到连接 | 把 `appsettings.Install.json` 复制到 Worker 目录，或注入 `FreeSql__ConnectionString` | 无 |
| 验证码/注册开关误配 | `Auth:CaptchaEnabled`、`sys.account.registerUser`（后者管理端改即可，无需重启） | 登录/注册恢复 |

### 9.3 密钥轮换操作卡

1. `openssl rand -base64 48` → `Jwt__IssuerSigningKey`。
2. 字段加密启用时：`openssl rand -base64 24` → `Encryption__Password`。
3. 接口加解密启用时分别生成两套 2048 位 RSA 密钥：请求方向将私钥注入 `ApiDecrypt__PrivateKey`、公钥注入前端请求加密变量；响应方向将公钥注入 `ApiDecrypt__PublicKey`、私钥注入前端响应解密变量，**两方向同批次切换但互不成对**。
4. 验证：非 Development 冷启动成功；`grep -rn "dev-only-jwt-signing-key" backend/src` 只应命中 `SecretGovernance` 常量与 `appsettings.Development.json`。

---

## 10. 风险登记（v2.0 更新）

| 编号 | 风险 | 概率 | 影响 | 缓解 |
| --- | --- | --- | --- | --- |
| R1 | 生产忘注入 `Jwt__IssuerSigningKey` → 起不来 | 中 | 中 | 失败信息直指环境变量名与长度要求（不再是 `IDX10703`），属"预期内的失败" |
| R2 | 发布产物遗漏 `appsettings.Shared.json` → 宿主启动失败 | 低 | 高 | `optional:false` + 异常打印查找位置；csproj 已 `Content` 复制；ContractTests 以 WebApplicationFactory 走通同一链路 |
| R3 | 两宿主 `appsettings.Install.json` 不同步 | 中 | 中 | 运维文档 + 环境变量托管（首选）；`ConfigConsistencyValidator` 对"Redis 未配置但推送开启"等组合告警 |
| R4 | 种子只补不删 → 死参数残留 | 高 | 低 | 已废弃项在 Remark 与管理端可见；`SeedVersion` 1.6.0 标记语义变更 |
| R5 | 架构门禁误伤合法直取 | 中 | 中 | 白名单 3 文件 + 判据自证用例；新增节须配套 Options 类（已写进 §7 约束） |
| R6 | 拆分配置后"单文件改全部"习惯被打断 | 中 | 低 | §11 速查表 + 共享/差异键划分规则 |
| R7 | 注册默认关闭（种子 `false`）被误认为缺陷 | 中 | 低 | §6 D7 明示；管理端"系统参数"即时可开 |

---

## 11. 附录：配置速查表

> "需重启"指该键在启动期一次性读取（`IOptions`）；标注"即时"的走数据库系统参数，改完下一次请求即生效。

| 键 | 必填 | 默认值 | 生效条件 | 需重启 |
| --- | --- | --- | --- | --- |
| `Jwt:IssuerSigningKey` | ✅ 非 Development | 无（开发见 `Development.json`） | 恒生效，≥32 字节 | 是 |
| `Jwt:Issuer` / `Jwt:Audience` | 否 | `ruoyi` | 恒生效 | 是 |
| `Auth:AccessTokenExpiresSeconds` | 否 | `2592000`（30 天） | 恒生效（令牌时长唯一来源） | 是 |
| `Auth:RefreshTokenExpiresSeconds` | 否 | `5184000`（60 天） | 必须 ≥ access，否则拒绝启动 | 是 |
| `Auth:CaptchaEnabled` | 否 | `true` | 恒生效（验证码唯一开关） | 是 |
| `Auth:DefaultClientId` | 否 | 内置 GUID | 仅安装期种子 + 请求缺 clientid 兜底 | 是 |
| `Captcha:Type/NumberLength/CharLength` | 否 | `math/2/4` | `Auth:CaptchaEnabled=true` | 是 |
| `Cors:AllowAnyOrigin` / `AllowCredentials` / `AllowedOrigins` | 否 | `false/false/[]` | `Cors:Enabled=true`；`AllowAnyOrigin=true` 时 `AllowedOrigins` 失效 | 是 |
| `Web:HttpsRedirection` / `Web:KnownProxies` | 否 | `false` / `[]` | 恒生效；`KnownProxies` 空则忽略 XFF | 是 |
| `Security:AllowInsecureSecrets` | — | **已删除** | 不再存在 | — |
| `Encryption:Enabled` + `Password`/`PrivateKey` | 条件必填 | `false` | 启用 AES/SM4 需 Password；RSA/SM2 需密钥对 | 是 |
| `ApiDecrypt:Enabled` + `PrivateKey`/`PublicKey` | 条件必填 | 基线 `false`/无密钥；`Development.json` 为 `true` + 开发请求/响应两套密钥 | 启用即要求 PKCS#8 请求私钥与 SPKI 响应公钥（Base64 或 Hex，两方向独立，结构性校验任何环境生效）；非 Development/Local 下低于 2048 位的任一密钥或仓库示例公钥指纹被判违规，生产须注入两套 2048 位密钥 | 是 |
| `ApiDecrypt:HeaderFlag` | 否 | `encrypt-key` | 启用时生效；与前端硬契约，禁止修改 | 是 |
| `Display:TimeZone` | 否 | `Asia/Shanghai` | 恒生效（Excel/导出文件名/Cron/工作流定时共用） | 是 |
| `Scheduling:UseAdoStore` / `AdoProvider` / `ConnectionString` | 条件必填 | `false` / `mysql` / 空 | `UseAdoStore=true` 时连接串必填，否则拒绝启动 | 是 |
| `Scheduling:ManageOnly` | 否 | Api `true` / Worker `false` | 恒生效（宿主差异项） | 是 |
| `Scheduling:Broadcast:Transport` | 否 | `InProcess` | `RabbitMQ` 时其余 Broadcast 键生效，`HostName` 必填 | 是 |
| `Scheduling:Broadcast:HostName/Port/…` | 条件必填 | `127.0.0.1/5672/…` | 仅 `Transport=RabbitMQ` | 是 |
| ~~`Workflow:TimerEnabled`~~ | — | **已删除（第二轮 T-08）** | 定时扫描由执行端 `Scheduling:Jobs → workflowEventTimer` 单一决定 | — |
| `Message:Enabled` | 否 | `true` | false 时 SSE 端点返回"未启用"；true 需 `Redis:Configuration` | 是 |
| `Message:HeartbeatIntervalSeconds/MaxConnectionsPerUser/…` | 否 | `60/10/…` | `Message:Enabled=true` | 是 |
| `Outbox:*`（14 键） | 否 | 见共享文件 | 恒生效（`RelayEnabled=false` 关闭中继） | 是 |
| `Observability:Enabled/ConsoleExporter/ServiceName` | 否 | `true/false/宿主名` | 恒生效 | 是 |
| `Mqtt:Enabled` + 连接参数 + `ClientId`/`Subscriptions` | 否 | `false` + `127.0.0.1:1883` | `Enabled=true` 才建立连接并订阅 | 是 |
| `Oss:RootPath/PublicBase/MaxFileSize` | 否 | `upload`/`/upload`/20MB | 恒生效；同时决定宿主请求体上限（+1MB） | 是 |
| `Excel:MaxImportRows/MaxImportBytes/MaxExportRows` | 否 | `5000/10MB/50000` | 恒生效（导入导出资源闸门） | 是 |
| `Seeds:AutoSync` / `DisableOrphanedMenus` | 否 | `true/true` | 恒生效 | 是 |
| `Redis:Configuration` / `Database` | ✅ 运行必需 | 无 | 登录/缓存/推送依赖；安装向导或环境变量提供 | 是 |
| `FreeSql:*` | ✅ 运行必需 | 无 | 安装向导或环境变量提供 | 是 |
| `sys.account.registerUser` | 否 | `false` | **即时**：`POST /auth/register` 开关 | 否 |
| `sys.oss.previewListResource` | 否 | `true` | **即时**：`/resource/oss/list` 可见范围 | 否 |
| ~~`sys.account.captchaEnabled`~~ | — | **已删除（第二轮 T-09）** | 唯一开关为 `Auth:CaptchaEnabled`，种子行已移除 | — |

---

## 12. 验收清单

阶段 A（P0）

- [x] `Security:AllowInsecureSecrets` 在仓库中零命中（配置与代码均已删除）
- [x] 令牌时长只有 `Auth` 一处来源，`Jwt:*ExpiresSeconds` 零命中
- [x] 验证码只有 `Auth:CaptchaEnabled` 一处开关
- [x] JobWorker 与 Api 用同一份加载逻辑读到 `Install.json`；未安装时安全跳过
- [x] `sys.account.registerUser` / `sys.oss.previewListResource` 生效；`sys.account.captchaEnabled` 标注废弃
- [x] CORS 默认白名单模式；"任意来源 + 凭证"有启动告警
- [x] `ConfigConsistencyValidator` 6 类规则 + 金丝雀实测拦截
- [x] 签名密钥缺失/过短在任何环境拒绝启动（新增 P0-7 闭环）

阶段 B（P1）

- [x] 共享配置文件落地，两宿主无重复段（门禁守护）
- [x] 时区单键 `Display:TimeZone`，调度/工作流/导出同源
- [x] 调度广播配置类与配置节同构
- [x] 上传上限可见、可配、可测（唯一收口点 + 宿主限制）
- [x] Development 配置注释与实现一致（不再承诺 SQLite 免装库）
- [x] `Captcha:NumberLength` 有真实消费方
- [x] 向导写入为递归合并，非法文件拒绝覆盖

阶段 C（P2）

- [x] 契约常量去可配化（`Message:Topic` 删除）并注释说明
- [x] MQTT 默认不含测试主题
- [x] `JwtOptions`/`EncryptionOptions`/`RedisOptions` 各 1 处绑定
- [x] 惰性节全部有节级生效条件注释
- [x] 前后端加密开关对齐：开发环境可用（前端 `ENABLE_ENCRYPT=true` + 请求/响应两套开发密钥 ↔ 后端 `Development.json` 的 `ApiDecrypt` 独立启用），生产/测试/分析环境关闭且不含密钥
- [x] 配置速查表随文档交付（§11）

门禁

- [x] 后端门禁复验全绿（2026-11-28：Arch 83 / Contract 119 / Unit 1336 / Demo 27 / Workflow 762 / AiKnowledge 34 / 离线 Integration 258）
- [x] 新增用例全部通过，`ArchTests` 新门禁为绿且带自证
- [x] 前端 `pnpm typecheck` 通过、`pnpm test:unit` 通过（145 个测试文件、954 条用例）
- [x] 前端 `pnpm lint` 通过（0 error，13 warning；warning 为既有 `v-html`、多组件单文件与 prop 类型提示）
