# 更新日志

**简体中文** | [English](CHANGELOG_EN.md)

本项目的所有重要变更都记录在此文件中。

格式遵循 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/)，版本号遵循 [语义化版本](https://semver.org/lang/zh-CN/)。
版本号以后端 `backend/Directory.Build.props` 的 `<Version>` 为准（管理端「关于」页经 `GET /system/about` 展示）。

## [未发布]

> 本轮为 `1.0.2` 之后的一次大幅能力升级，覆盖 2026-12-14 ~ 2026-12-29 的提交；项目仍未发布，以下条目不构成对外兼容性承诺，实现细节以实际代码与门禁为准。

### 新增

**AI 智能体编排（AiOrchestration 新模块）**

- 声明式 DAG 编排：节点 + 连线 + 分支门 + 子图宏 + 汇合屏障的轻量图执行器；单智能体 `config` 与图 `graph` 两种编排模式由发布快照的 `OrchestrationMode` 裁决，配置式是图的退化特例。
- 可视化编排画布：拓扑布局、悬浮工具栏、节点与连线就地复制删除、删除撤销提示、流式相位帧携带 `nodeId` 供画布高亮当前节点。
- 步级检查点与中断恢复：挂起待办与恢复通道、HITL 提案确认、任意非挂起点 fork、运行状态快照读取与受控覆写。
- 事件溯源与回放：append-only 执行事件日志，支持 replay 时间线与 diff，以及 `recorded` 确定性回放（模型 / 工具端口可重放）。
- 回归评测闭环：评测集、批跑策略（含引用聚焦）、LLM-as-judge 评判、报告与图谱收益闸门（多跳问题占比 / 答案质量增益 / 引用准确率三阈值），评测端点与契约基线纳入门禁。
- 节点组件与参数：基础 / 门控 / 人工节点族、分组动态参数表单与专用控件、参数元数据契约、发布前工具 / 模型 / 知识库资产体检。
- 运行时护栏：节点重试、单次运行的节点数 / 并发度 / 循环迭代 / 墙钟 / token 预算、租约单飞与超时归位、长任务纠偏与分级停止。
- 可组合中间件顺序配置化；四套内置编排模板以种子声明，可套用为草稿。

**AI 对话与智能体**

- Agentic 多步检索：检索账本、分层深度预算、首轮强制检索、意图判官（头部豁免、单次调用 `intent`、熔断按模型 / 租户隔离）、证据去重、句级引用归因与 Claim Filter（无证据断言过滤 / 改写）。
- 模型运行时：瞬态错误分类与重试、模型步数硬上限、终答合成兜底、结构化输出与推理能力契约扩展、OpenAI 官方预设与协议方言护栏（多协议适配改为数据驱动决策）。
- 回答反馈：后端契约 / 存储 / 查询接口，PC 端消息操作区与反馈浮层、移动端常驻操作区、管理端反馈分析页签。
- 上下文用量：模型上下文窗口 token 配置、分类用量落库与明细面板、会话头部今日额度标签。
- 引用体验：分段引用 `[ID:n]`、角标跳转原文、引用来源列表正文互跳、悬浮卡复制片段；思考过程 Markdown 渲染（可关闭 Mermaid）。
- 解析与多模态：PDF 抽取核心模块（乱码检测、版面分析）、邮件 / Epub / HTML / JSONL 解析、多模态裁剪图与视觉描述解耦、音视频拒收文案；历史会话可回放已落库的思考内容。
- 技能体系：技能与版本双层模型、元数据 / 资源工具 / 装配预算 / 依赖诊断（缺失工具、权限、MCP 服务）；调度中心 AI 只读与提案工具。
- 智能体资产：知识、MCP、记忆与运行记录存储，资产读模型、校验与版本生命周期命令；AI 对话三端功能对齐。

**AI 知识库**

- 事实断言（Claim）编译与逐字证据门：原子事实行、`soft` / `strict` EvidenceGate、编译缓存；图谱语义合并（相似候选 + LLM 批裁决 + 别名回写，合并不丢数字 / 日期 / 单位）。
- 知识编译治理：库级编译总开关（默认关闭）与全局默认 / 库级覆盖三层收窄、编译健康面板、产物聚合只读端点与下钻、编译中自动轮询；设置支持清除库级覆盖并回传全局默认。
- OCR 人工校对：草稿发布链路、分页 / 已阅标记 / 锁定块保护、智能合并段落。
- 切块管线：删除与详情抽屉、重叠长度校验、生效来源统一与占位块护栏、分块预设选项；QA 预设按内容形态门控成块。
- 检索算法：词法通道 IDF 提权、查询期简繁同义归一、可配检索上限与 LIKE 回退超时可观测；内置向量库规模阈值；索引降级三指标接入运维诊断。
- 召回质量门禁：`backend/tools/recall-eval.ps1` 固化离线评测、基线棘轮（只许上调）与扫描 P95 噪声容差；知识库工作台新增图谱收益评测入口。

**工作流**

- 字段对照侧栏与失效字段引用修复向导；业务描述符与共享清单对账门禁；发起前预览查询接口。
- 三端发起填报流转：发起幂等键与回执、办理期望版本透传、提交隐藏字段剥离、移动端本地草稿与旧版本草稿二选一确认；发起统一为独立整页表单 + 底部固定操作栏。
- 设计器易用性：顶栏与画布精简、节点调色板收敛、条件与审批配置简化、分支缺节点提示与错误上画布、窄屏选中节点自动打开属性面板、运行时表单继承宿主主题。
- 管理端流程体验修复：弹窗与列表加载加入请求序号守卫，快速开关/切换不再被过期响应覆盖；弹窗加载失败展示内联错误，表单校验失败不再误报提交失败；流程定义启停失败正确回滚开关；流程监控看板支持 30 秒自动刷新、页面隐藏暂停且失败保留快照；修复抄送人选择结果丢失。

**文档中心**

- 树形结构批量导入三端贯通（部门 / 流程分类 / 文档分类等）。
- PDF 逐页自适应分流、混合页可信文字保留、版式解析与跨页章节合并；新增 HTML / JSONL 抽取。
- 文档预览组件支持注入自定义原文读取函数；多模态裁剪图与视觉描述解耦。

**平台与基础设施**

- `MudAdmin.Http.Outbound`：统一出站端口与唯一适配器，工作流连接器 / 表单远程数据源 / AI 远程文件 / 外部解析器 / Web 搜索共用同一策略。
- 可观测：Serilog 日志经 OTLP 集中导出、访问日志中间件、文件滚动改进；遥测注册表收敛；调度任务链路追踪；索引 / 向量同步、对话首 token 与记忆召回指标。
- 消息与事务底座：Inbox 去重键改为稳定 Handler 键并新增启动自检与一次性迁移工具；Outbox 稳定逻辑键 + 中继角色三态；事务改为命令默认开启、`INonTransactionalCommand` 显式退出，独立补偿行为 `ICompensatingCommand` 与全量命令画像门禁；UoW rollback-only 状态机与同作用域并发守卫；Mediator 注册闭包显式收口；实体映射登记改为实例级注册表由 DI 汇聚。
- 工程底座：正则改用 `GeneratedRegex` 源生成；零类型别名门禁；部署脚本 PowerShell 化（`run.workers` / `publish` / 三端打包）；新增 `THIRD-PARTY-NOTICES` 第三方开源声明。

**前端与体验**

- 登录页语言切换与语言包联动；401 续期成功后自动重放请求并隐藏框架错误原文；生产构建启用接口加密并注入 RSA 公钥；用户选择器停用置灰与登出清缓存。
- 在线用户监控自动刷新、账号级强退、当前会话标识与本机强退前置拦截。
- 管理端新增编排图编辑与评测闭环页面、知识编译面板与健康面板、回答反馈分析页签、AI 技能依赖诊断、字典批量取数与变更广播。

**工程与质量门禁**

- 测试项目 8 → 9（新增 AiOrchestration 模块测试）。
- 架构门禁扩展：上帝类与方法级预算、复杂度与行数红线、Turns 依赖、零类型别名、事务命令全量画像（`CommandTransactionInventory.json`）、AI 切片纳入。
- `docs/adr/` 新增架构决策记录（0000 ~ 0009）；新增召回评测回归门禁脚本。

### 变更

- 事务模型反转：`ITransactionalCommand` 标记改为命令默认事务 + `INonTransactionalCommand` 显式退出，补偿从事务管道抽出为独立 `CompensationBehavior`；退出命令按纯内存 / 外部 I/O / 逐条事务分类登记并加精确集合门禁。
- `Outbox:RelayEnabled` 键移除，中继角色改为三态配置化并新增跨宿主覆盖门禁。
- 观测性新增 `LogsToOtlp` / `LogsMinimumLevel`；OTLP 端点仍只由 `OTEL_EXPORTER_OTLP_ENDPOINT` 注入。
- 出站策略白名单扩展到外部解析器（`AiParser`）与 Web 搜索（`AiWebSearch`），默认 `Disabled`，与既有能力开关取 AND。
- AI 领域实体迁至 `MudAdmin.Domain.AI`；`Ai` 命名空间段归一为 `AI`；AIKnowledge / AiOrchestration 按功能拆分子命名空间。
- 会话校验下沉至 `IRequestUserResolver`，授权装配拆分；登录认证链路重构（客户端断开取消、Query 令牌移除）。
- 流程发起交互收敛为独立整页表单（曾短暂改回抽屉后回退）。
- 知识编译摘要多次升版，旧产物不兼容、需整库重编。
- 权限体系复核：角色菜单授权依赖自动补齐；配置一致性启动自检校验器。
- 前端门禁基线（依赖边界、组件预算、字典治理、体积与产物）随实现同步刷新。

### 移除

- `ITransactionalCommand` 标记接口（由默认事务 + `INonTransactionalCommand` 取代）。
- `Outbox:RelayEnabled` 配置键（中继角色三态化）。
- URL Query 传令牌与旧版密码查询传参。
- 工作流草稿失效字段；流程发起右侧抽屉模式；调试用登录用户扩展；代码生成页使用说明按钮与弹窗。
- 全仓文件级 `using` 类型别名。

### 安全

- 认证不再接受 Query 令牌；请求解密私钥仅后端持有，生产构建默认启用接口加密并注入 RSA 公钥。
- 部门自我授权防护加固、可选口径修正；安装门禁仅 `Development` 豁免，未安装时短路业务请求。
- 出站 SSRF 防护延伸至外部解析器与 Web 搜索，两者默认 `Disabled` 并与能力开关取 AND。
- APP 会话活跃超时收紧并兜底校验会话过期；认证阶段处理客户端断开取消。

### 修复

- 操作日志采集面与失败判定口径、异步落库与脱敏截断加固；登录日志用户名与账号解锁；在线用户按账号与设备实例聚合。
- 优雅停机时发件箱中继轮询与连接池提前释放；调度后台日志携带 TraceId。
- 表格删除末页后空页回退重新查询；Quartz 表前缀大小写重写；SQLite 全文搜索表别名引用。
- 智能体模板预填触发自动保存、预览弹窗滚动布局、前端打包入口定位与图标校验。
- 字典取数死状态与已登记键值保护、APP 端字典读取放行、补种字典后缓存清理；移动端硬编码文案改为国际化键。

### 文档

- `docs/adr/` 新增 10 篇架构决策记录（总体架构 / 模块化单体与分层 / CQRS 与事务 / 契约归属 / 持久化隔离 / 架构门禁重写 / 平台适配器 / AI 子系统迁移 / 试点验证与补充计划）。
- `docs/需求说明-01~06` 同步评审结论、验收口径与勘误；`docs/PRD`、`docs/Question` 过程资料持续回填；README 能力表重构并新增第三方开源声明。

## [1.0.2] - 2026-12-13

首个正式版本：[RuoYi-Vue-Plus](https://gitee.com/dromara/RuoYi-Vue-Plus) 6.x 的 .NET 10/11 + Vue 3 全量重写，
后端 DDD + CQRS（Mediator）+ FreeSql，前端为三端 pnpm workspace（管理端 / 业务工作台 / 移动端）。

> 本文件首次编写，`1.0.0` ~ `1.0.2` 的改动合并记录于本节；「变更」「移除」为发布前完成的内部收敛，不构成对外兼容性承诺。

### 新增

**后端框架与平台能力**

- 分层骨架：`SharedKernel` / `Api.Contracts` / `Domain` / `Application` / `Infrastructure.Abstractions` + 适配器；模块只允许引用前三者，边界由 `ArchTests` 强制。
- CQRS 管线：Mediator 源生成 Handler、事务管道（`ITransactionalCommand`）、FluentValidation 用例级校验、操作日志与数据权限管道。
- 持久化：FreeSql CodeFirst 自动同步表结构 + 显式实体映射、读模型、分页排序白名单（`OrderByMapper`）、Update/Delete 强制叠加数据权限。
- 事务性消息：领域事件 Outbox（提交前入队）+ Inbox 幂等去重（`sys_event_inbox`）+ 跨进程集成事件扩展点。
- 认证鉴权：JWT + Redis 会话双重校验、refresh 单次轮换、BCrypt（兼容 hutool `$2a$` 存量哈希）、clientid 校验、权限过滤器、跨端授权票据。
- 统一资源授权：`sys_resource_grant` 单表承载文档、工作流发起范围、AI 知识库的行级授权（加法授权 + 数据范围 OR 组合）。
- 安装向导：`/install` 探测数据库/缓存/向量存储 → 建表 → 写入种子 → 落盘 `appsettings.Install.json` → 热加载；支持 MySQL / PostgreSQL / SQL Server / Oracle / SQLite。
- 种子引擎：声明与落库分离、模块 `IInstallSeedContributor`、演示数据 `Demo` 标记与幂等补种。
- 对象存储：本地磁盘兜底 + S3 兼容，多配置源与私有下载路径。
- 文档处理：NPOI 导入导出、PDFsharp-MigraDoc PDF、打印渲染、PdfPig 文本抽取、PaddleOCR 图片识别（纯 C# 内核，无 ONNX Runtime）。
- 接口与字段加解密：字段级 AES / SM4 / RSA / SM2 + 接口级 RSA + AES 请求解密。
- 集成能力：MQTT 客户端（MQTTnet）、IP2Region 离线归属地、短信与邮件验证码。
- 可观测：OpenTelemetry（AspNetCore / HTTP / Runtime）+ Serilog + TraceId 富化 + 存活/就绪探针。
- 任务调度：Quartz 多执行端（Api 管理端 + JobWorker / AiWorker 双执行端，两套物理隔离的具名调度器）、AdoJobStore、RabbitMQ 跨实例广播、分片与 MapReduce、合并执行端 `MudAdmin.Worker`。
- 消息推送：SSE 长连接 + Redis Pub/Sub 跨节点广播、多标签页并存、会话撤销联动、心跳复验。
- 代码生成：数据库表结构导入 → 按模块范式生成 Domain / Application / Persistence / Controllers 代码，产物可编译。
- 单据编号：模板 DSL + 数据库原子取号 + 服务端预览/显式重置。

**业务模块**

- 工作流：warm-flow 办理语义与设计器契约移植（分类 / 定义 / 设计器 / 表单 / SpEL / 办理 / 事件等待 / 抄送 / 触发器 / Webhook / 打印模板）。
- 文档中心：卡片与列表视图、分类与标签、回收站、分享与公开访问、访问日志、统计报表、文档级授权、Office 与 PDF 前端预览。
- AI 对话：Microsoft Agent Framework + MCP 服务端/客户端、多模型注册、智能体版本、提示词、工具授权、技能包、会话历史、多模态附件、用量配额、远程文件解析。
- AI 知识库：RAG 全链路（导入与文本抽取含 OCR → 多策略分块 → 向量与关键词混合召回 → RRF 融合 → 重排 → 引用回溯）、配额与资源授权；向量存储支持 BuiltIn / pgvector / Qdrant。

**宿主与部署**

- 四个后端宿主：Api（薄宿主：控制器 + 过滤器 + 中间件 + JSON 管线）、JobWorker、AiWorker、Worker（合并执行端）；AppHost（Aspire）一键拉起 MySQL / Redis / RabbitMQ。
- 部署形态 `Deployment:Profile`：`Single` / `ApiOnly` / `Cluster`（三键齐备才放行）。
- 配置治理：共享基线 → 共享环境覆盖 → 宿主基线 → 宿主环境覆盖 → 安装文件 → 环境变量的单一加载链；`config.manifest.json` 键级登记并区分 `decision` / `wiring`。

**前端三端与共享包**

- `@mud/admin-web` 管理端（bell-plus / Vben 5.7 演进）：系统管理、组织与权限、统一资源授权、业务应用、单据规则、文档中心、AI 治理（模型/智能体/提示词/工具/MCP/知识库/用量）、工作流、监控、代码生成。
- `@mud/biz-web` 业务工作台：首页、AI 对话与知识消费、文档中心、工作流发起与待办、消息、个人中心、业务应用入口。
- `@mud/mobile-app` 移动端（Vant + Capacitor）：H5 与原生包双产物，AppId `net.mudadmin.app`。
- 12 个共享包：`contracts` / `core` / `foundation` / `stores` / `styles` / `ui` / `shell` / `workflow` / `ai` / `documents` / `markdown` / `selectors`；统一 HTTP/SSE 运行时、会话续期、平台错误码、文档预览与 Markdown 渲染管线。

**工程与质量门禁**

- 8 个测试项目：ArchTests（分层 / 依赖 / 事务 / 时间 / JSON / 日志 / 命名 / 配置 / 种子）、ContractTests、UnitTests、IntegrationTests + 4 个模块测试。
- `backend/tools/gate.ps1`：构建 + 全部测试工程 + 离线集成；`-Profile Full` 追加 E2E、覆盖率阈值与代码生成冒烟。
- 前端门禁：`pnpm lint && pnpm typecheck && pnpm test:unit`，以及边界 / 重复 / 密钥 / API 漂移 / 产物体积检查。

### 变更

- 配置基线收敛：叶子键 220 → 152（去重 187 → 119），删除与 `Options` 默认值逐字相同的调优键。
- 保留期统一到 `Retention:*Days`（9 项，`≤0` = 不清理，`>3650` 拒绝启动），不再散落于 `Scheduling` / `DocumentLibrary` / `Workflow` / `Ai`。
- 出站策略统一到 `Outbound` 三态（`Disabled` / `PublicOnly` / `AllowList`），三处调用点共用 `OutboundPolicyGuard`；白名单匹配统一为「`*.example.com` 只匹配子域、裸域精确匹配」。
- 任务清单统一到 `appsettings.Shared.json` 的 `SchedulingSlices:{Job|Ai}:Jobs`，宿主只声明执行哪个切片；切片缺失或为空拒绝启动。
- 开发配置合一：三对 Development/Local 合并为 `appsettings.Shared.Development.json`，加载顺序为「共享 < 共享环境 < 宿主基线 < 宿主环境 < 安装文件 < 环境变量」。
- 验证码基线为 `Type=math` / `NumberLength=2` / `CharLength=4`；`math` 类型一位数在生产拒绝启动，`NumberLength` 越界或非 `math` 类型 `CharLength<4` 拒绝启动。
- `Ai:RemoteFile` 去掉 `Enabled` / `AllowedDomains` 双开关，由 `Outbound:AiRemoteFile:Mode` 唯一表达（`Disabled` 即能力关闭）。
- `Workflow:FormData:ExportMaxRows` 从裸读配置回归 `WorkflowFormDataOptions`。

### 移除

- 死键：`Pdf:FontFamily`（恒无效）、`Urls`（被 `launchSettings.json` / `ASPNETCORE_URLS` 取代）、`Jwt:Issuer` / `Jwt:Audience`（类默认）、`Observability:OtlpEndpoint`、`FreeSql:SlaveConnectionString`、`Ai:VectorStore` 连接键、`Sms` 示例配置块、`Scheduling:Broadcast:HostName`（改部署注入）。
- `appsettings.Local.json`（3 个）与 `launchSettings.json` 的 `local` profile；`Local` 环境名保留为 `Development` 等价别名（不再有独立 Local 文件或配置）。

### 安全

- 密钥只走部署注入（`Jwt__IssuerSigningKey` ≥32 字节、`Encryption__Password`、`ApiDecrypt__PrivateKey`），仓库内不含可用密钥；开发示例密钥只在 `appsettings.Shared.Development.json`，发布产物不携带。
- 出站 SSRF 防护：仅 HTTPS、禁重定向 / Cookie / 代理、连接层固定已校验 IP、公网地址校验，可选主机白名单。
- 数据权限与 IDOR：Update/Delete 强制叠加 `ApplyDataPermissionAsync`，不可见行等价于不存在。
- 超过 JS 安全整数的长整型 ID 对外一律字符串化（HTTP 与 SSE/Redis 旁路均适用）。
- 危险默认值启动期拒绝：RabbitMQ 主机为空或回环、MQTT 开启但主机为空、短信开启但无可用账号、`AllowList` 无白名单、保留期越界、出站模式非法、字段加密算法非法或口令/密钥缺失。
- 失败信息不泄露内网信息；请求解密私钥仅后端持有，前端只持配对公钥。

### 文档

- `docs/需求说明-01~06` 按能力域拆分；配置治理专项的验证结论与实施定稿见 `docs/需求说明-01-系统基础设施.md` 附录 F；`docs/contracts/*.json` 为前后端共享契约夹具。
- `AGENTS.md` / `backend/AGENTS.md` / `frontend/README.md` 提供硬约束、命令与阅读路由。

[未发布]: https://gitee.com/mudtools/MudAdminNet/compare/v1.0.2...HEAD
[1.0.2]: https://gitee.com/mudtools/MudAdminNet/releases/tag/v1.0.2
