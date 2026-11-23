# MudAdmin 改名方案（RuoYi → MudAdmin）

## 1. 目标与范围

项目**未发布、未上线部署**，本地仅有开发数据，因此按"全量去品牌化、一次性完成、不做兼容层"执行。

改：

- 自有品牌 `RuoYi` / `ruoyi` / `若依`：程序集、命名空间、类型与扩展方法、字符串、配置、脚本、前端、当前文档。

不改：

- `sys_*` 表名、权限标识（`system:user:list`）、前端上游包名（Vben / bell-plus 自身包名与 LICENSE）。
- **上游署名与 MIT 声明**：`RuoYi-Vue-Plus`（MIT，© 2019）、`RuoYi`（MIT，© 2018）、bell-plus / Vben（MIT）、warm-flow 等归属文本必须保留，不得被批量替换；`docs/` 历史方案按既有约定冻结不改（文内旧路径与旧品牌按当时状态理解）。
- `backend/framework` 目录名与分层结构不变。

## 2. 命名映射

| 对象 | 旧 | 新 |
| --- | --- | --- |
| 解决方案 | `RuoYi.Net.slnx` | `MudAdmin.slnx` |
| 框架程序集 | `RuoYi.{SharedKernel, Api.Contracts, Domain, Application, Infrastructure.Abstractions, Infrastructure, Persistence.FreeSql, Caching.Redis, Documents, Identity, Ai, Platform}` | `MudAdmin.*`（同名后缀） |
| 模块程序集 | `RuoYi.Modules.{Demo, Workflow}` | `MudAdmin.Modules.*` |
| 宿主/执行端 | `RuoYi.Api` / `RuoYi.AppHost` / `RuoYi.JobWorker` | `MudAdmin.Api` / `MudAdmin.AppHost` / `MudAdmin.JobWorker` |
| 测试程序集 | `RuoYi.{ArchTests, ContractTests, UnitTests, IntegrationTests, Modules.Demo.Tests, Modules.Workflow.Tests}` | `MudAdmin.*` |
| 根命名空间 | `RuoYi` | `MudAdmin` |
| 基类/扩展方法 | `RuoYiJob`、`AddRuoYi*` | `MudAdminJob`、`AddMudAdmin*` |
| 展示名 | `RuoYi.Net`、`RuoYi.net Admin`、`RuoYi 后台管理系统` | `MudAdmin`、`MudAdmin`（前端标题）、`MudAdmin 后台管理系统` |
| 中文品牌 | 若依 | MudAdmin |
| 代码生成产物 | `RuoYi.Modules.*` 命名空间、`ruoyi.zip` | `MudAdmin.Modules.*`、`mudadmin.zip` |

## 3. 运行期标识（单列，编译器兜不住）

| 项 | 位置 | 新值 |
| --- | --- | --- |
| JWT Issuer | `hosts/RuoYi.Api/appsettings.json` `Jwt.Issuer` | `mudadmin` |
| RabbitMQ 广播 | `appsettings.Shared.json` `Scheduling:Broadcast.ExchangeName/QueuePrefix` | `mudadmin.job.broadcast` |
| OTLP 服务名 | `Observability:ServiceName`、`Program.cs` 调用参数 | `mudadmin-api` |
| 埋点标识 | `ObservabilityExtensions.ActivitySourceName/MeterName` | `MudAdmin` |
| 指标名 | `SharedKernel/Diagnostics`、`Log/OperLogMetrics` 的 `ruoyi.*` | `mudadmin.*` |
| MQTT 客户端 | `MqttOptions.ClientId` 默认值 | `mudadmin-net` |
| MCP 客户端名 | `McpClientToolSource` `ClientInfo.Name`、`McpToolsetFactory.ServerName` | `mudadmin-net` |
| AI 代理名 | `MafAiChatClient`、`MultiAgentAssistantWorkflow` | `mudadmin-assistant`、`mudadmin-multi-agent` |
| AI 提示词/描述 | `AiOptions` 系统提示、"若依系统智能助手" | 以 MudAdmin 表述 |
| 短信签名示例 | `hosts/RuoYi.Api/appsettings.json` `SignName` | `MudAdmin`（实际以运营商备案为准） |
| Aspire 卷名 | `RuoYi.AppHost/Program.cs` | `mudadmin-mysql-data`、`mudadmin-redis-data` |
| 安装临时目录/报告 | `InstallExtensions`、`InstallController` | `mudadmin-net-install`、`mudadmin-install-*` |
| 开发加密口令 | `SecretGovernance.DevelopmentEncryptionPassword` | `mudadmin-encrypt-key-...`（未部署，本地重装即可） |
| 调度建表脚本注释 | `db/quartz/QRTZ_*.sql` 头注释 | MudAdmin |

## 4. 工作分解

### W0 合规前置（必须最先做，且不被后续替换波及）

- 新增根目录 `LICENSE`（本项目自有许可）与 `THIRD-PARTY-NOTICES`，保留 RuoYi / RuoYi-Vue-Plus / bell-plus / Vben / warm-flow 等 MIT 声明。
- `frontend/admin/LICENSE` 原样保留。
- 该文件纳入改名守卫白名单。

### W1 工程与程序集

- `git mv` 27 个 csproj 及所在目录（12 framework + 2 modules + 2 hosts + 1 worker + 6 tests + 4 tools 项目引用）。
- 重写 `MudAdmin.slnx`（目录组 `/framework/` 不变，12 条路径与文件名）。
- 全部 `ProjectReference` 路径（hosts 6 / modules 6 / workers 3 / tests 20 / tools 4，共 39+ 条）。
- `publish.bat`（注释、api/jobworker 路径、输出 DLL 名、提示语）、`run.bat`（`MudAdmin.Api.exe`）。
- 同步 `hosts/*/Program.cs` 的 `moduleAssemblies` 清单与 `AddApplicationPart`。

### W2 命名空间与符号（codemod）

- 顺序：先 `RuoYi.Net` → `MudAdmin`（字符串），再 `RuoYiJob` → `MudAdminJob`、`AddRuoYi` → `AddMudAdmin`，最后 `RuoYi.` → `MudAdmin.`、`namespace RuoYi` / `using RuoYi`。
- 重点同步点（漏改即门禁红）：
  - `ArchTests/InfrastructureBoundaryTests` 的命名空间/程序集前缀白名单与目录列表；
  - `InstallSeedCatalog` 的 `RuoYi.Modules.{ModuleName}` 程序集名精确匹配；
  - `SchedulingConfigArchitectureTests`、`ConfigConsumptionArchitectureTests` 的项目路径与消费者断言；
  - `GenTemplates.ProjectModel` 生成的模块 csproj 引用与命名空间；
  - `ContractTests/ApiHostFactory` 等宿主装配字符串；
  - `DirectoryLayoutArchitectureTests` 中 `src/RuoYi` 守卫文案。
- 批量替换只作用于源码/配置/脚本目录，**不作用于 `docs/`、`THIRD-PARTY-NOTICES`、README 的上游归属段落**。

### W3 前端品牌

- `.env`：`VITE_APP_TITLE=MudAdmin`（`index.html` 经该变量注入标题）。
- `views/_core/install/index.vue` 安装页品牌、`stores/__tests__/notify-mappers.test.ts` 欢迎语断言、`views/tool/gen/md/how-to-use-modal.vue` 说明文案、`vite.config.ts` 品牌相关注释/名称。
- 契约注释中的后端路径（`src/api/workflow/**/model.d.ts`、`rule-schema.ts`）同步为 `MudAdmin.Modules.Workflow`。

### W4 运行期标识

- 按 §3 表逐项替换，纳入同一提交。
- 本地已有安装数据（`appsettings.Install.json`、`sys_module_seed`、加密字段、发件箱）不做迁移：改名后走一次安装向导重建，旧卷/旧库保留备查即可。

### W5 文档

- 根 `README.md`、`backend/README.md`、`backend/AGENTS.md`、`frontend/admin/README.md` 的项目自有内容更新；上游归属段落保持原样。
- 本方案登记进 `backend/AGENTS.md` 文档索引；`docs/framework-directory-rename-plan.md` 如有品牌引用一并更新。
- `docs/` 其余历史方案冻结。

### W6 守卫

- 新增 `ArchTests` 品牌守卫：扫描 `framework/ modules/ hosts/ workers/ tests/ tools/ frontend/admin/src` 与配置文件，禁止出现 `RuoYi|ruoyi|若依`；白名单仅限：`THIRD-PARTY-NOTICES`、`LICENSE`、README 上游归属段、`docs/**`（历史记录）。
- 保留并扩展 `DirectoryLayoutArchitectureTests` 的目录规则。

### W7 本地环境与验收

- 清理各项目 `bin/obj/logs`；Docker 卷由 `ruoyi-*` 改为 `mudadmin-*`（旧卷保留，确认数据可弃后再删）；Redis 本地库可整库清空。
- 重新走安装向导（`/install`），确认种子、菜单、AI 配置正常。
- 门禁：`dotnet build` 0 error；ArchTests / ContractTests / UnitTests / Modules.Demo.Tests / Modules.Workflow.Tests / 离线 IntegrationTests / GenCompileSmoke 全绿；前端 `pnpm lint` + `typecheck` + `test:unit`。
- 手工冒烟：安装页品牌、登录欢迎语、`/health` 服务名、代码生成下载包名与生成模块命名空间、`publish.bat` 产物为 `MudAdmin.Api.dll`。
- Gitee 仓库改名与 `git remote set-url` 由仓库管理员执行，改名前先推送完成提交。

## 5. 验收标准

1. 生产路径 `grep -r "RuoYi\|ruoyi\|若依"` 结果只命中白名单文件（NOTICE / LICENSE / README 归属段 / docs 历史）。
2. 上节全部门禁与冒烟通过。
3. 运行期标识为 §3 新值；本地重装后系统可登录、可生成代码、可跑定时任务。

## 6. 风险与回滚

| 风险 | 对策 |
| --- | --- |
| 批量替换误伤上游署名（许可瑕疵） | W0 先行建立 NOTICE；替换按目录白名单执行；评审 README/NOTICE 聚合 diff |
| 漏改门禁/生成器字符串，编译通过但测试或生成物红 | GenCompileSmoke + 品牌守卫 + 全量门禁 |
| 本地数据失效（加密口令、JWT、卷名、种子模块名） | 未部署，按 W7 重新安装；操作前保留旧数据卷与旧库快照 |
| 分支冲突 | 在 `refactor/rename-mudadmin` 单分支完成，改名前打 tag；与其他分支合入后再执行 |
| 上游仓库更新带来新 RuoYi 标识 | 合并上游后品牌守卫会报红，按守卫清单补齐 |

## 7. 工作量与提交切分

- 预计 1–2 个工作日：W1–W2 为主体，W3–W4 细碎，W6 守卫约 1 小时，W7 验收半天。
- 建议提交切分：① W0 合规文件；② W1–W4 改名主体（含程序集、符号、运行期标识、前端）；③ W5–W6 文档与守卫。未发布，无需灰度。

## 8. 执行记录（2026-11-23）

- W0：根 `LICENSE`（MIT，`Copyright (c) 2026 MudAdmin contributors`）与 `THIRD-PARTY-NOTICES`（RuoYi-Vue-Plus © 2019、RuoYi © 2018、bell-plus / Vben © 2024-present、warm-flow Apache-2.0）。
- W1：23 个工程目录与 csproj（slnx 全部成员项目）改为 `MudAdmin.*`；解决方案改为 `MudAdmin.slnx`；`publish.bat` / `run.bat` / `gate.ps1` / `contract-gate.ps1` 同步。
- W2：`RuoYi` → `MudAdmin`、`ruoyi` → `mudadmin` 全量符号替换；源码中引用上游模块名的注释改为中性表述，上游专名仅保留在 md 署名段、NOTICE 与 URL 中。
- W3：`.env`（`VITE_APP_TITLE=MudAdmin`、`VITE_APP_NAMESPACE=mudadmin-dotnet-vben`）、安装页品牌与占位路径、欢迎语测试、工作流契约注释、nginx upstream `mudadmin-api`。
- W4：JWT `mudadmin`、RabbitMQ `mudadmin.job.broadcast`、OTLP `mudadmin-api` / `MudAdmin`、指标 `mudadmin.*`、MQTT/MCP `mudadmin-net*`、AI 智能体 `mudadmin-assistant` / `mudadmin-multi-agent`、Docker 卷 `mudadmin-*`、安装临时目录 `mudadmin-net-install`、下载包 `mudadmin.zip`、开发加密口令 `mudadmin-encrypt-key-*`、作业默认分组 `mudadmin`；`若依` 生产文案改为 `MudAdmin`。
- W5：根 README（结构树按 `framework/` 实际布局重写，补 MIT/NOTICE 链接）、根 AGENTS、backend README/AGENTS、frontend README 更新；`docs/` 历史方案冻结。
- W6：`ArchTests.BrandNamingArchitectureTests` 三条守卫（后端生产代码、前端源码、解决方案/工程文件名）；白名单仅上游专名与 `gitee.com` / `github.com` 链接。
- W7：门禁结果——`dotnet build MudAdmin.slnx` 0 error；ArchTests 71、ContractTests 80、UnitTests 852、Modules.Demo.Tests 23、Modules.Workflow.Tests 418、离线 IntegrationTests 210（全绿）；GenCompileSmoke 通过；前端 `typecheck` 通过、`test:unit` 59 文件 437 例通过。`pnpm lint` 仍有存量红（32 个 prettier、install 页 9 个 stylelint、若干 eslint 非空断言/排序，均可在未改动的 HEAD 文件复现），不属本次改名范围；本次仅修掉改名引入的 `how-to-use-modal.vue` 格式问题。本地已有安装数据（JWT issuer、RabbitMQ 队列、作业分组、OTLP 服务名）与旧卷不兼容，需重新走安装向导。
