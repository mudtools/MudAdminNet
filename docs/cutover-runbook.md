# 切流与回滚手册（绞杀者网关）

- 版本：v1.0（2026-11-19）
- 适用：`backend/gateways/RuoYi.Gateway`（YARP，默认 5014）+ `backend/src/RuoYi.Api`（5000）+ Java 源端（8080）
- 配套：`docs/dotnet10-migration-plan.md` §1.2/§9、`docs/dotnet10-milestone-plan.md` §3（M2/M3/M5/M6）

## 1. 原理与边界

| 机制     | 实现                                         | 说明                                                                             |
| -------- | -------------------------------------------- | -------------------------------------------------------------------------------- |
| 路由分流 | `Strangler:Modules` 前缀表 → `TargetStack`   | 最长前缀匹配；未配置模块默认 Java（白名单式切量）                                |
| 热更新   | `strangler.override.json` + `reloadOnChange` | 改文件即生效，**不需要重启网关**；主配置 `appsettings.json` 为基线，覆盖文件优先 |
| 一键回切 | `KillSwitch=true`                            | 忽略模块表，全部流量回 Java；优先级高于 `DotNetEnabled`                          |
| 可观测   | `GET /gateway/strangler`                     | 返回当前快照（killSwitch/dotNetEnabled/模块归属），切流后必须核对                |
| 健康探针 | `GET /health`                                | 网关自身；上游健康由模块探针间接验证                                             |

> 同一模块同一时刻只允许一端可写（共库双跑约束，见迁移方案 §1.2）。切流顺序必须按阶段推进。

## 2. 前置条件（生产）

1. 目标端（.NET）已部署且 `/health` 正常，数据库/Redis/RabbitMQ 连接可用；
2. `config gate` 全绿：`backend/tools/contract-gate.ps1`（OpenAPI 基线 diff + 黄金报文 + 架构守护）；
3. 基础设施表就绪：`Scheduling:UseAdoStore=true` 时安装向导会按 `AdoProvider` 自动执行 `db/quartz/QRTZ_*.sql`（连接串优先 `Scheduling:ConnectionString`，未配置则用安装库）；仅当跳过了安装向导时才需手工执行脚本；菜单/字典/参数与模块种子由安装向导按类实例自动写入（不再执行 `db/seeds` SQL）；
4. 双跑环境：前端 `dev-api` 指向 5014；plus-ui 冒烟账号可用；
5. 会话互认预案：若 .NET 与 Java 的 LoginUser 序列化格式不一致，切流后需重新登录（提前公告）；
6. 可信代理链：经网关访问 .NET 端时必须配置 `Web:KnownProxies` 为网关内网 IP/网段（auth-security-remediation-plan P0），
   否则登录日志/限流分区/IP 白名单按网关地址聚合（安全不退化，可用性退化）；
7. 会话治理边界：.NET 侧 user 维度 refresh 反向索引（`refresh_tokens:*`）为私有键，Java 端（Redisson）不识别、不互操作；
   切流完成前 `RevokeByUserAsync` 对 Java 端签发会话的 refresh 清理语义与现状一致（由 Java 端自行治理）。

## 3. 模块切流顺序

| 阶段 | 模块前缀                      | 依赖                     | 切流前验证                                            |
| ---- | ----------------------------- | ------------------------ | ----------------------------------------------------- |
| P2   | `/auth`                       | 认证原子切流（不可拆分） | 登录/刷新/登出/验证码；存量 BCrypt 账号可登录         |
| P2   | `/system`、`/system/user`     | 认证已切                 | getInfo、getRouters、用户/角色/菜单 CRUD、导入导出    |
| P2   | `/monitor`                    | /system                  | online 强退、operlog、loginInfo、cache                |
| P3   | `/resource`                   | OSS/短信/邮件/收件箱     | 上传/下载/预签名、验证码发送、SSE 收消息              |
| P4   | `/tool`                       | gen 模块                 | db/list → importTable → preview → download 产物可编译 |
| P4   | `/monitor/job`（随 /monitor） | Quartz 执行端            | 任务触发/暂停/恢复，双跑对比                          |
| P5   | `/workflow`、`/demo`          | 工作流全语义回归通过     | 定义导入/发布 → 发起 → 办理 → 状态回写                |
| P6   | 全量                          | 上述全部                 | 灰度 10%→50%→100%，每档 ≥3 天                         |

## 4. 演练脚本

```powershell
# 干跑：只打印将要写入的覆盖文件（不落盘、不探测）
./backend/tools/cutover-drill.ps1 -Modules /system,/monitor -Target DotNet -DryRun

# 正式切流：写文件 → 等热更新 → 校验 /gateway/strangler → 模块连通性探针
./backend/tools/cutover-drill.ps1 -Modules /system,/monitor -Target DotNet -GatewayUrl http://127.0.0.1:5014

# 紧急回切（秒级）：KillSwitch=true
./backend/tools/cutover-drill.ps1 -Rollback
```

脚本退出码：`0` 成功；`1` 探针失败（此时**立即执行 `-Rollback`**）；参数/文件错误直接抛异常。

探针口径：只把 `502/504` 视为失败——`401/403/404` 证明流量已到达目标端（未登录/无权限是预期响应）。

## 5. 手工等价操作（无脚本环境）

1. 编辑 `backend/gateways/RuoYi.Gateway/strangler.override.json`（UTF-8 无 BOM）；
2. 修改 `Strangler.Modules.<prefix>` 为 `DotNet`/`Java`，或置 `KillSwitch`；
3. 等待 5~10 秒，`curl http://gateway:5014/gateway/strangler` 核对；
4. 按 §6 验证。

## 6. 切流后验证清单

- [ ] `GET /gateway/strangler`：目标模块归属与预期一致，`killSwitch=false`；
- [ ] 模块探针非 502/504（登录态端点返回 200 或 401 业务体）；
- [ ] `contract-gate.ps1` 全绿（结构零回退、黄金报文一致）；
- [ ] plus-ui 冒烟：登录 → 菜单 → 目标模块 CRUD → 上传/导出；
- [ ] SSE：EventSource（Query token）能收到测试消息；
- [ ] 日志：两端 traceId/错误率无突增，Java 侧同模块无写流量（同模块单端可写）；
- [ ] 观测 30 分钟无 P1/P2 缺陷后再进入下一模块。

## 7. 回滚

| 场景            | 动作                                             | 恢复时间        |
| --------------- | ------------------------------------------------ | --------------- |
| 目标端 5xx/超时 | `cutover-drill.ps1 -Rollback`（KillSwitch=true） | 秒级（热更新）  |
| 数据/会话异常   | 回切 + 公告重新登录（若 LoginUser 序列化不兼容） | 秒级 + 用户重登 |
| 单模块异常      | 仅把该模块改回 `Java`，其余保持 .NET             | 秒级            |

回滚后必须：确认 Java 侧恢复写流量 → 保留 .NET 侧日志与现场 → 记录事件到 `docs/gates/`。

## 8. 演练记录（2026-11-19）

| 项                   | 结果     | 说明                                                                  |
| -------------------- | -------- | --------------------------------------------------------------------- |
| 脚本语法与参数解析   | ✅       | `-Modules /system,/monitor -DryRun` 正确展开为两个模块并生成预期 JSON |
| 覆盖文件读写编码     | ✅       | UTF-8 无 BOM 读写；Windows PowerShell 5.1 下显式指定编码              |
| 网关热更新与快照核对 | ⏸ 未执行 | 需启动网关（5014）+ .NET（5000）+ Java（8080）三端                    |
| 模块连通性探针       | ⏸ 未执行 | 同上（依赖双跑环境）                                                  |
| 真实灰度切流         | ⏸ 未执行 | 依赖生产窗口与 Java 源端联调（M6）                                    |

结论：**脚本与流程已就绪并通过静态/干跑验证；端到端演练待双跑环境就绪后按 §4 执行并回填本表。**
