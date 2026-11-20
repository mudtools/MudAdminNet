# Spec：错误日志文件补全与发布配置对齐

## 背景

- 已分析 `backend/publish/api/logs/api-20261119.log`：无 ERR/FTL/异常，属“未安装状态下的正常启动 + `GET /install/status` 200”。
- 用户反馈：**系统中的错误日志没有生成对应的日志文件**。当前 [Program.cs](../../../backend/src/RuoYi.Api/Program.cs) 的 Serilog 只配置了一个全量文件 `logs/api-.log`（按天滚动），没有独立错误日志文件。
- 发布目录 `backend/publish/api/appsettings.json` 与源码不一致：
  - `Urls` 为 `http://localhost:5082`，但日志显示进程监听 `http://localhost:5000`（该文件 18:05 被修改，晚于最后一次日志 18:02:55），改动未生效。
  - 缺少 `Security` 节。该发布包构建于 11-19 17:57，早于 11-20 09:25 提交的 `SecretGovernance` 启动守卫，所以本次能启动；重新发布后以 Production 启动会被守卫拒绝。
  - 源码 `backend/src/RuoYi.Api/appsettings.json` 已包含 `"Security": { "AllowInsecureSecrets": true }`（本地演示开关）与 `Urls=http://localhost:5000`。

## 目标

1. API 在保留全量日志的同时，新增独立 ERROR 日志文件（对照 Java 源端 logback 的 `sys-error.log` 语义）。
2. 对齐发布目录的运行配置，使端口与源码/网关/前端代理一致，并能在重新发布后以 Production 正常启动。

## 非目标

- 不修改安装令牌日志输出：属 `docs/install-wizard-prd.md` 的 PRD 设计（启动日志输出，丢失可从日志找回）。
- 不切换 Quartz AdoJobStore（`Scheduling:UseAdoStore=false` 保持现状；管理端内存调度属已知开发默认）。
- 不为 `RuoYi.JobWorker` 增加 Serilog：该宿主当前无 Serilog 配置，属独立改造，本次不扩大范围。
- 不更换发布配置中的示例密钥值。

## 变更设计

### C1 独立错误日志文件

文件：`backend/src/RuoYi.Api/Program.cs`

- 顶部新增 `using Serilog.Events;`。
- 在 Serilog 配置链中，现有 `WriteTo.File("logs/api-.log", ...)` 之后追加第二个文件 Sink：

```csharp
.WriteTo.File("logs/api-error-.log",
    restrictedToMinimumLevel: LogEventLevel.Error,
    rollingInterval: RollingInterval.Day,
    retainedFileCountLimit: 30)
```

行为说明：

- 仅接收 Error/Fatal 事件（`GlobalExceptionHandler` 对 `code >= 500` 使用 `LogError`，会同时进入全量日志与错误日志）。
- Serilog 文件 Sink 惰性创建：没有错误事件时不会生成空文件。
- 文件名为 `logs/api-error-YYYYMMDD.log`，与现有 `logs/api-YYYYMMDD.log` 并存，按天滚动、保留 30 个。

### C2 发布配置对齐

文件：`backend/publish/api/appsettings.json`

- `"Urls"`：`http://localhost:5082` → `http://localhost:5000`（与源码 appsettings、launchSettings、网关 `DotNetCluster`、前端 dev 代理一致）。
- 在 `Jwt` 节之后、`Auth` 节之前新增（沿用源码同位置与注释语义）：

```jsonc
// 密钥治理（docs §7.3）：本地演示以 Production 运行时可跳过示例密钥校验；
// 正式部署必须移除本开关并通过环境变量/user-secrets 注入真实密钥。
"Security": {
  "AllowInsecureSecrets": true
},
```

- 其它配置节与示例密钥值保持不变。
- 说明：从源码重新发布时，发布目录的 `appsettings.json` 会被源码同名文件覆盖，两者取值已一致，不会产生行为漂移。

## 风险与权衡

- `AllowInsecureSecrets=true` 仅跳过启动守卫，不代表密钥安全；仅用于本机演示，注释已明确生产必须移除。
- 同一错误事件会同时写入全量与错误两个文件，属预期冗余。
- 端口改回 5000 要求该端口空闲；如被占用，部署侧可用 `ASPNETCORE_URLS` 覆盖，而不应再改回 5082（否则与网关/前端代理不一致）。

## 验证步骤

1. `dotnet build backend/RuoYi.Net.slnx` → 0 error。
2. `dotnet run --project backend/src/RuoYi.Api`，访问 `GET /install/status` → 确认 `logs/api-<date>.log` 正常写入。
3. 制造一次服务端异常（例如停用 Redis 后调用登录接口，或数据库不可用时调用任一业务接口）→ 确认 `logs/api-error-<date>.log` 被创建且含 ERROR 记录，同时 `logs/api-<date>.log` 中仍有对应全量记录。
4. 用发布目录 `backend/publish/api/RuoYi.Api.exe` 重启 → 确认监听 `http://localhost:5000`，与配置一致。

## 验收标准

- 构建 0 error；错误日志文件按预期生成且只含 Error/Fatal。
- 发布实例端口与源码/网关/前端代理一致。
- 发布目录配置在重新发布后不会因密钥守卫导致启动失败。
