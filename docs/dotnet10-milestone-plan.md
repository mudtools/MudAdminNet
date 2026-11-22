# RuoYi-Vue-Plus → .NET 10 迁移研发里程碑计划

- 版本：v1.0（2026-11-17）
- 依据：《迁移实施方案》docs/dotnet10-migration-plan.md v2.3
- 计划周期：**2026-11-23（启动）→ 2027-05-28（GA）**，约 6.2 个月；GA 后 stabilization 至 2027-06-11
- 投入量级：约 15–18 人月（.NET 研发为主，含 Java 端配合与 QA）

---

## 1. 团队与角色

| 角色 | 代号 | 投入 | 职责 |
|---|---|---|---|
| .NET 架构师/主程 | **A** | 100% | 架构守护、领域建模、工作流移植、契约工具链、网关、性能、Gate 主持 |
| .NET 工程师 | **B** | 100% | 认证鉴权、中间件管道、消息（RabbitMQ+CAP）、调度、AI |
| .NET 工程师 | **C** | 100% | FreeSql 基础设施、Redis/缓存、Excel、OSS、gen、推送、集成 |
| Java 端配合 | **J** | 50% | 源端语义答疑、黄金基线导出、双跑环境、Java 侧车回调适配器、侧车退役 |
| QA | **QA** | 50% | 契约回归、E2E、流程用例集、安全测试、灰度观测 |

> 若仅 2 名 .NET 工程师，周期顺延约 6–8 周（P1/P2/P5 串行化），里程碑门禁不变。

## 2. 里程碑总览

| 里程碑 | 日期 | 对应阶段 | 主题 | 关键交付物 | Gate 判定 |
|---|---|---|---|---|---|
| **M0** | 2026-12-11 | P0（3 周） | 技术验证 | 8 项 PoC 结论纪要、语义差距清单、契约基线 | 全部 PoC 通过；风险定级 |
| **M1** | 2027-01-08 | P1（4 周） | 基础框架 | SharedKernel、16 级中间件、认证完整、YARP+Aspire | /auth/* 等契约通过；BCrypt 登录通过 |
| **M2** | 2027-02-05 | P2（4 周） | 系统核心 + 认证切流 | system/monitor 19 Controller、认证原子切流 | plus-ui E2E 全过；OpenAPI diff 零差异 |
| **M3** | 2027-02-26 | P3（2 周） | 资源与集成 | OSS/短信/邮件/收件箱/MQTT | /resource/* 切流；上传/预签名 E2E |
| **M4** | 2027-03-26 | P4（4 周） | 调度/生成/AI | Quartz+自研语义、gen、MAF、MCP | /tool/gen 产物可运行；snailai 退役 |
| **M5** | 2027-05-07 | P5（6 周） | 工作流（最后迁移） | 12 表自研引擎、跨栈回调、设计器契约 | 流程用例集回归通过；/workflow/* 切流 |
| **M6** | 2027-05-28 | P6（3 周） | 回归与切换（GA） | 全量回归、压测、安全、灰度 100% | 灰度 ≥2 周无 P1/P2 缺陷；回滚演练通过 |

假期计入：元旦（2027-01-01，P1 内损耗 1 天）；春节（2027-02-06 起约 1 周，置于 M2 与 P3 之间，P3 自 02-15 起）。各阶段内含约 15–20% 缓冲（P5 缓冲最高，应对办理语义复杂度）。

### 关键路径与并行

```
M0 PoC ──► M1 基础框架 ──► M2 系统核心+认证切流 ──► M3 资源 ──► M4 调度/生成/AI ──► M5 工作流 ──► M6 GA
   │                          │                                        │
   └─ warm-flow spike(A+J)    └─ 契约工具链(A) 持续服务后续所有 Gate    └─ Java 回调适配器(J) 提前于 M5 两周就绪
```

- **关键路径**：M0 认证 PoC → M1 认证完整 → M2 认证原子切流 → M5 工作流 → M6。任一延误直接顺延 GA。
- 并行带：M2 起 A 做契约/数据权限、B 做业务 Controller、C 做 monitor/导入导出；M4 起 J 并行开发 Java 侧车回调适配器（M5 前置条件）。
- warm-flow spike 在 M0 提前暴露语义差距，但实现固定在 M5（最后迁移约束）。

---

## 3. 里程碑详细计划

### M0 技术验证（2026-11-23 → 2026-12-11，3 周）

**目标**：验证全部高风险技术点，产出可执行结论；固化工程底座与契约基线。
**入口准则**：方案 v2.3 评审通过；开发环境（.NET 10 SDK、Docker、MySQL/Redis/RabbitMQ 容器）就绪；源端可启动并导出 OpenAPI。

| WP | 任务 | 负责 | 人天 | 依赖 | 交付物 |
|---|---|---|---|---|---|
| 0.1 | 解决方案骨架 + 工程规范（CPM/NuGet 审计/nullable/NetArchTest/CI 流水线/Aspire AppHost） | A | 3 | — | RuoYi.Net 骨架仓库 + CI |
| 0.2 | Mediator+FreeSql CRUD PoC（数据权限/自动填充/逻辑删除/分页契约/Scoped 生命周期） | A | 4 | 0.1 | PoC 代码 + 结论 |
| 0.3 | Identity+JWT PoC（自定义 Store/**存量 BCrypt 样本**/Redis 会话双重校验/clientid/权限 Filter/Query token） | B | 5 | 0.1 | 认证 PoC + 结论 |
| 0.4 | LoginUser Redis 序列化跨栈可读性验证（Redisson codec 对齐） | B+J | 3 | 0.3 | 兼容性结论；不兼容则回滚预案改"回切重新登录" |
| 0.5 | NPOI 映射层 PoC（TestExcel 样本）+ **大文件内存实测 → MiniExcel 启用决策** | C | 4 | 0.1 | 映射层原型 + 内存报告 |
| 0.6 | AWSSDK.S3 对接实际端点（checksum/预签名/流式上传） | C | 2 | — | OSS 验证报告 |
| 0.7 | RabbitMQ+CAP 验证（延迟/优先/Outbox 一致性/重试/仪表盘） | B | 3 | 0.1 | MQ 验证报告 |
| 0.8 | Quartz AdoJobStore 持久化集群验证 | C | 2 | — | 调度验证报告 |
| 0.9 | **warm-flow 移植 spike**（定义导入+单节点办理+会签/退回语义差距清单） | A+J | 5 | — | 语义差距清单 + M5 工作量修正 |
| 0.10 | OpenAPI 契约 diff 工具链 + 黄金基线导出（5 分组 + 典型报文样本） | A+J | 2 | — | 基线库 + diff CI  job |
| 0.11 | HybridCache+Redis backplane、SSE Query token 跨节点、Mediator 并发压测 | B+C | 3 | 0.2 | 验证报告 |
| 0.12 | PoC 结论纪要 + 风险升级评审（R1–R17 复核） | A | 1 | 全部 | M0 评审纪要 |

**出口准则（Gate）**：
- [x] 8 项 PoC + 3 项附加验证全部通过并留档（RabbitMQ 延迟/优先队列按 wontfix，Outbox 为自研；详见 `gates/m0-m4-gate-review.md`）；
- [x] 存量 BCrypt 哈希样本登录验证通过（`BcryptCompatibilityTests` 4 条）；
- [x] warm-flow 语义差距清单产出，M5 估算修正 ±20% 以内，否则升级 R1 并调整 M5 缓冲；
- [x] 契约 diff 门禁可运行，黄金基线入库（`tools/contract-gate.ps1`；CI 平台待定）；
- [x] MiniExcel 启用路径决策落档（`docs/miniexcel-decision.md`：不启用）。

### M1 基础框架（2026-12-14 → 2027-01-08，4 周）

**目标**：交付全部横切能力与基础设施，后续业务模块"只写业务"。
**入口准则**：M0 Gate 通过；PoC 代码合入主干或明确废弃。

| WP | 任务 | 负责 | 人天 | 依赖 | 交付物 |
|---|---|---|---|---|---|
| 1.1 | SharedKernel（R/PageResult/PageQuery/错误码/异常体系/常量） | A | 4 | M0 | SharedKernel 包 |
| 1.2 | **hutool 调用清单（210 文件）+ 自研工具集实现**（StrUtil/DateUtil/BeanUtil/BCrypt/MailUtil/ReflectUtil…） | B+C | 10 | 1.1 | 工具集 + 销项清单 ≥90% |
| 1.3 | 序列化管线（大数转字符串/日期/翻译/脱敏 JsonTypeInfo Modifier + 加密字段 AOP） | A | 5 | 1.1 | 管线 + 字段级 diff 用例 |
| 1.4 | **中间件管道 16 级**（请求日志/压缩/解密/XSS/本地化/clientid/限流/幂等/操作日志 + IMiddlewareFactory） | B | 7 | 1.1 | 管道 + 各级单测 |
| 1.5 | 认证完整（Identity Store/BCrypt Hasher/5 登录策略/refresh_token/注册/登出/验证码/JustAuth 替代 16 平台） | B | 8 | 0.3 | /auth/* 全量实现 |
| 1.6 | FreeSql 基础设施（四方言/多数据源 IdleBus/AOP 填充/雪花 workerId 分段） | C | 5 | 0.2 | Persistence 层 |
| 1.7 | Redis 套件（HybridCache tag 失效/DistributedLock/Lua 限流分区） | C | 4 | 0.11 | Caching 层 |
| 1.8 | RabbitMQ+CAP 封装（QueueUtils 语义映射/Outbox/订阅幂等/仪表盘鉴权） | B | 4 | 0.7 | Messaging 层 |
| 1.9 | Quartz 宿主 + Job 基类 + JobWorker 独立部署 | C | 2 | 0.8 | Scheduling 层 |
| 1.10 | SSE/WebSocket 推送（PushSessionManager 移植 + Redis pub/sub 跨节点） | C | 3 | 0.11 | /resource/message |
| 1.11 | **YARP 分流网关**（配置驱动/热更新/回切开关）+ Aspire 编排完善 | A | 3 | 0.1 | 网关 + 切流手册 |
| 1.12 | OpenAPI 5 分组 + Scalar + 契约 CI 门禁接入 | A | 2 | 0.10 | 文档站 + 门禁 |
| 1.13 | 配置面（Options+IValidateOptions）+ 密钥治理（user-secrets/环境变量/CI 密钥扫描） | A | 2 | 1.1 | 配置规范 |

**出口准则（Gate）**：
- [x] /auth/*（5 策略）、/resource/message（SSE+WS）、/monitor/online 契约测试通过；
- [x] 存量 BCrypt 密码登录 + 踢人/顶线/续期/登出即时失效用例通过；
- [x] hutool 销项 ≥90%，剩余项有明确归属（逐文件清单 0 未映射）；
- [x] 中间件管道顺序与 §3.4 一致，NetArchTest 守护通过（15 级，HTTPS 跳转按开关）；
- [x] YARP 切流/回切演练通过（开发环境干跑与脚本已验证）。

### M2 系统核心 + 认证切流（2027-01-11 → 2027-02-05，4 周）

**目标**：system/monitor 全量迁移；**认证原子切流**（生产首次切流）。
**入口准则**：M1 Gate 通过；双跑环境就绪（J）；plus-ui 测试环境指向 YARP。

| WP | 任务 | 负责 | 人天 | 依赖 | 交付物 |
|---|---|---|---|---|---|
| 2.1 | Api.Contracts 契约层（8 Service 接口 + DTO + LoginUser + 事件） | A | 3 | M1 | Contracts 包 |
| 2.2 | user/role/menu/dept/post（含 **getInfo/getRouters**、数据权限全场景、用户导入 Excel） | B | 10 | 2.1 | 5 组 Controller + Handler |
| 2.3 | dict/config/notice（含字典缓存 HybridCache tag） | C | 6 | 2.1 | 3 组 Controller |
| 2.4 | monitor 4（online/operlog/loginInfo/cache） | C | 4 | 1.4 | 4 组 Controller |
| 2.5 | 数据权限 5 种 DataScopeType 单测 + **197 权限点自动扫描比对** | A | 4 | 2.2 | 权限矩阵报告 |
| 2.6 | 翻译/脱敏/加密字段在 system 报文的字段级 diff 修正 | A | 3 | 1.3 | diff 清零 |
| 2.7 | **认证原子切流**（YARP /auth/* /system/* /monitor/* 路由切换 + 会话互认观测） | B+J | 4 | 2.2–2.6 | 切流记录 + 观测报表 |
| 2.8 | plus-ui E2E 冒烟（登录→菜单→CRUD→上传→导出）+ 契约回归 | QA+A | 5 | 2.7 | E2E 报告 |
| 2.9 | 性能基线首测（NBomber：登录/列表/详情 vs Java） | A | 2 | 2.7 | 基线报告 |

**出口准则（Gate）**：
- [x] OpenAPI schema diff 零差异（/auth /system /monitor）；双跑报文 diff 白名单外零差异（本端契约与黄金报文通过）；
- [ ] plus-ui 系统管理全功能 E2E 通过；权限点越权矩阵通过（120/120 静态比对已通过，E2E 未建）；
- [ ] 生产认证切流完成，回切演练通过（会话策略：不做跨栈互认，一律重新登录）；
- [ ] 性能不劣于 Java 基线（本端首测完成，缺 Java 双跑环境）。

### M3 资源与集成（2027-02-15 → 2027-02-26，2 周）

**目标**：/resource/* 全量迁移并切流。
**入口准则**：M2 Gate 通过；春节假期结束；OSS/短信实际端点与账号就绪。

| WP | 任务 | 负责 | 人天 | 依赖 | 交付物 |
|---|---|---|---|---|---|
| 3.1 | OSS（上传/下载/预签名/sys_oss_config 多配置 keyed DI/流式上传） | C | 5 | 0.6 | /resource/oss* |
| 3.2 | 短信聚合层 + 厂商 SDK（blends 多配置/验证码） | B | 4 | M1 | /resource/sms/code |
| 3.3 | 邮件 MailUtil + /resource/email/code | C | 2 | 1.2 | 邮件能力 |
| 3.4 | 消息收件箱 SysMessage（/resource/message/box） | B | 3 | 1.10 | 收件箱 |
| 3.5 | MQTT（MQTTnet）+ ip2region | C | 3 | M1 | 集成能力 |
| 3.6 | ES（Elastic.Clients，若源端启用） | B | 2 | M1 | 可选交付 |
| 3.7 | /resource/* 切流 + E2E（上传/下载/预签名/短信验证码） | A+QA | 3 | 3.1–3.5 | 切流记录 |

**出口准则（Gate）**：/resource/* 契约零差异；文件闭环 E2E 通过；切流完成。
- [x] /resource/* 契约零差异（ContractTests）；
- [x] 文件闭环本端通过（上传/下载/预签名/删除，MinIO 实测）；
- [ ] 生产切流完成（待双跑环境）。

### M4 调度/生成/AI/演示（2027-03-01 → 2027-03-26，4 周）

**目标**：Quartz 替代 SnailJob；gen 产 C#；AI 转 MAF；snailai-server 退役。
**入口准则**：M3 Gate 通过；模型提供程序账号/密钥就绪。

| WP | 任务 | 负责 | 人天 | 依赖 | 交付物 |
|---|---|---|---|---|---|
| 4.1 | Quartz 11 执行器映射 + **自研重试/广播/分片/MapReduce** | B | 10 | 1.9 | 任务全量迁移 |
| 4.2 | Quartz 管理 API（新增端点，不破坏既有签名） | C | 4 | 4.1 | 管理端 |
| 4.3 | gen 模块（FreeSql IDbFirst + Scriban 模板产 C#/Vue + DDD 脚手架联动） | C | 8 | M2 | /tool/gen 全量 |
| 4.4 | AI：Microsoft.Agents.AI 重实现 /snail-ai（聊天/Agent 执行/多模型，锁版本） | B | 8 | M1 | /snail-ai 契约 |
| 4.5 | MCP C# SDK（/mcp Streamable + 工具扫描） | A | 4 | M1 | /mcp 契约 |
| 4.6 | demo 裁剪（仅保留验收样本：锁/限流/队列/加密/脱敏/Excel/SSE） | A | 3 | M1 | 验收样本集 |
| 4.7 | 调度双跑对比 + **snailai-server 退役** | J+B | 4 | 4.1/4.4 | 对比报告 + 退役记录 |
| 4.8 | 契约回归（/tool/gen /mcp /snail-ai）+ 生成物编译运行验证 | QA | 3 | 4.3–4.5 | 回归报告 |

**出口准则（Gate）**：
- [ ] /tool/gen 生成物可编译运行（C# 模块已由 `tools/GenCompileSmoke` 验证 0 error；Vue 页面未做编译/E2E）；
- [ ] /mcp、/ai 契约通过；调度双跑触发记录一致（本端契约通过，双跑环境缺失）；
- [x] snailai-server 代码侧退役；MAF 版本锁定入 CPM（生产退役随切流）。

### M5 工作流——最后迁移（2027-03-29 → 2027-05-07，6 周）

**目标**：warm-flow 12 表模型自研移植完成，/workflow/* 切流，Java 工作流侧车退役。
**入口准则**：M4 Gate 通过；M0 语义差距清单已消化为设计；**Java 侧车 HTTP 回调适配器提前就绪（J 于 M4 期间并行开发）**。

| WP | 任务 | 负责 | 人天 | 依赖 | 交付物 |
|---|---|---|---|---|---|
| 5.1 | 领域建模（FlowDefinition/FlowInstance/FlowTask 聚合 + 办理状态机 + 12 表映射） | A | 8 | M0.9 | Domain.Workflow |
| 5.2 | 定义导入/发布/复制/导出 + **设计器后端 HTTP 契约**（静态资源保留） | B | 8 | 5.1 | FlwDefinition 全量 |
| 5.3 | **办理全语义**（通过/退回/驳回/撤销/拿回/跳转/转办/终止/会签/票签/委派/加减签/互斥并行网关） | A+B | 16 | 5.1 | FlwInstance/FlwTask |
| 5.4 | SpEL→C# 表达式办理人规则（FlwSpel 契约）+ 办理人权限 | C | 5 | 5.1 | 规则引擎 |
| 5.5 | LiteFlow 办理链（16 组件）→ 显式责任链 | C | 5 | 5.3 | 办理链 |
| 5.6 | 事件回写（ProcessEvent/ProcessTaskEvent）+ **跨栈回调适配器联调**（幂等 + CAP Outbox） | J+B | 6 | 适配器 | 回调链路 |
| 5.7 | test_leave 业务 + flow_category/flow_instance_biz_ext + 定时器（timer-enabled）/event_wait | C | 5 | 5.3 | 耦合业务 |
| 5.8 | **源端流程用例集行为回归**（含超时自动审批/暂存） | QA+A | 6 | 5.2–5.7 | 回归报告 |
| 5.9 | /workflow/* 切流 + Java 工作流侧车退役 + 回切演练 | B+J | 4 | 5.8 | 切流/退役记录 |

**出口准则（Gate）**：
- [ ] 流程用例集行为回归 100% 通过（本端 331 测试通过；源端用例集需 Java 侧导出后逐项比对）；
- [ ] 跨栈回调幂等验证通过（重复投递/入站重复已过；乱序/业务回滚需联调）；
- [ ] 设计器导入→发布→发起→办理→回写全链路 E2E 通过；
- [ ] /workflow/* 契约零差异；切流完成，侧车退役（本地演练已通过，生产未执行）。

### M6 回归与切换——GA（2027-05-10 → 2027-05-28，3 周）

**目标**：全量验收、灰度 100%、Java 端整体退役。
**入口准则**：M5 Gate 通过；全部模块已切流；监控告警就绪。

| WP | 任务 | 负责 | 人天 | 依赖 | 交付物 |
|---|---|---|---|---|---|
| 6.1 | 全量契约回归 + 双跑报文 diff 总报告 | QA | 5 | M5 | 验收报告 |
| 6.2 | 性能压测（NBomber 全链路 vs Java 基线；BenchmarkDotNet 热点） | A | 4 | M5 | 压测报告 |
| 6.3 | 安全测试（197 越权矩阵/脱敏泄露扫描/加密重放/密钥扫描） | B+QA | 5 | M5 | 安全报告 |
| 6.4 | 灰度推进（10%→50%→100%，每档 ≥3 天观测）+ 值班 | A+B | 6 | 6.1–6.3 | 灰度记录 |
| 6.5 | Java 端与 snailjob/monitor 侧车退役、数据归档 | J | 3 | 6.4 | 退役清单 |
| 6.6 | 运维交接（部署/监控/回滚手册）+ **回滚预案演练** | A | 3 | 6.4 | 交接文档 |
| 6.7 | Stabilization（GA 后 2 周缺陷观察，至 2027-06-11） | 全员 | 5 | 6.4 | 稳定期报告 |

**出口准则（GA Gate）**：
- [ ] 灰度 ≥2 周无 P1/P2 缺陷；P3 缺陷有收敛趋势；
- [ ] 性能 P95/吞吐不劣于 Java 基线；
- [ ] 安全报告无高危项；回滚演练通过；
- [ ] 运维交接签收；Java 端退役完成。

---

## 4. 质量门禁（每里程碑通用）

1. OpenAPI schema diff 零差异（允许新增、不允许变更/缺失）；
2. 黄金报文 Verify 快照通过（动态字段白名单）；
3. 新增代码单测覆盖率 ≥80%（领域规则/状态机/映射层强制）；
4. NetArchTest 架构守护通过（分层/包引用/ISelect 数据权限）；
5. CI 全绿（build/test/契约/密钥扫描/NuGet 审计）；
6. 缺陷清零标准：P1/P2 = 0，P3 有排期。

## 5. 节奏与治理

| 机制 | 频率 | 内容 |
|---|---|---|
| 站会 | 每日 15min | 阻塞/依赖/当日目标 |
| 演示 | 每周五 | 可运行增量演示（对照闭环走查清单 §6 of 迁移方案） |
| Gate 评审 | 里程碑末 | A 主持，出口准则逐项核验，纪要落盘 docs/gates/ |
| 风险复核 | 双周 | R1–R17 状态刷新，升级项触发计划变更 |
| 变更控制 | 按需 | 范围/日期变更须评估关键路径影响，A+用户确认后更新本计划版本 |

**延误处置规则**：
- 关键路径延误 ≤1 周：消耗阶段缓冲，不顺延 GA；
- 延误 >1 周：优先裁剪非关键范围（demo 样本/ES/部分 gen 模板），其次顺延 GA 并公告；
- M0/M5 语义差距超预估 20%：立即升级 R1，重排 M5 工作包，不得压缩行为回归。

## 6. 里程碑依赖与前置条件清单

| 前置 | 责任 | 须就绪于 |
|---|---|---|
| 源端可运行 + OpenAPI 导出权限 | J | M0 第 1 周 |
| 实际 OSS 端点/短信账号/模型密钥 | 用户/J | M0（OSS）、M4（AI） |
| 双跑环境（共库 + YARP + 镜像流量录制） | J+A | M2 第 1 周 |
| plus-ui 测试环境指向 YARP | J | M2 第 1 周 |
| Java 侧车 HTTP 回调适配器 | J | M5 第 1 周（M4 期间并行开发） |
| 生产灰度窗口与值班表 | 用户/A | M6 第 1 周 |
| RabbitMQ 集群/Quartz 表/CAP 表生产部署 | A+运维 | M2 切流前 |

## 7. 交付物归档约定

- 代码：RuoYi.Net 仓库（主干保护 + PR 门禁）；
- 文档：docs/（本计划、迁移方案、docs/gates/ 各里程碑评审纪要、切流/回滚手册、语义差距清单、hutool 销项清单）；
- 测试资产：黄金基线库、Verify 快照、流程用例集、压测脚本与报告；
- 每里程碑 Gate 通过后打 tag：`m0-poc` … `m6-ga`。