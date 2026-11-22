# M5 工作流切流演练记录

- 日期：2026-11-19
- 对应：`docs/dotnet10-milestone-plan.md` M5（WP 5.6/5.9）、`docs/cutover-runbook.md`
- 结论：**本地可验证部分已通过；跨栈端到端演练因缺少 Java 源端/双跑环境暂缓**

## 1. 本次交付（代码侧）

| 能力           | 落点                                                                           | 状态                                                        |
| -------------- | ------------------------------------------------------------------------------ | ----------------------------------------------------------- |
| 拿回（revoke） | `POST /workflow/task/takeBack` + `WarmFlowEngine.TakeBackAsync`                | ✅ 5 条测试（成功/后续已办/非原办理人/退回记录/责任链装配） |
| 办理责任链     | `Application/Completion/*`（Load→Variables→Target，Order 100/200/300）         | ✅ 259 个工作流测试全绿（重构前后一致）                     |
| 跨栈回调出站   | `IProcessEventPublisher` + `WorkflowSidecarPublisher`（事件键幂等 + 弹性管道） | ✅ 5 条单测                                                 |
| 跨栈回调入站   | `POST /workflow/callback/processEvent`（共享密钥 + Redis 幂等窗口）            | ✅ 7 条测试                                                 |
| 切流演练脚本   | `backend/tools/cutover-drill.ps1`（DryRun/切流/回滚 + 快照核对 + 探针）        | ✅ 干跑通过                                                 |
| 切流手册       | `docs/cutover-runbook.md`                                                      | ✅                                                          |

本地门禁（2026-11-19 全绿）：ArchTests 36 / UnitTests 349 / Modules.Demo.Tests 22 /
Modules.Workflow.Tests 259 / ContractTests 20 / 离线 IntegrationTests 124。
契约基线已重生成（新增 `POST /workflow/task/takeBack`、`POST /workflow/callback/processEvent`、
`GET /resource/oss/presignedUrl/{ossId}` 纳入基线保护）。

## 2. 出口准则对照（M5 Gate）

| Gate 项                            | 状态                                            | 证据/阻塞                                           |
| ---------------------------------- | ----------------------------------------------- | --------------------------------------------------- |
| 流程用例集行为回归 100%            | ⚠️ 本端 259 测试通过                            | 源端用例集需 Java 侧导出后逐项比对                  |
| 跨栈回调幂等验证（重复/乱序/回滚） | ✅ 重复投递（事件键）、入站重复、出站失败不阻断 | 乱序/业务回滚场景需与 Java 联调                     |
| 设计器导入→发布→发起→办理→回写 E2E | ⚠️ 后端端点齐备                                 | 需 plus-ui 指向 .NET 后执行                         |
| `/workflow/*` 契约零差异           | ⚠️ 结构层基线已固化                             | 新增端点（takeBack/callback）为增量，不破坏既有签名 |
| 切流完成 + Java 侧车退役           | ❌ 未执行                                       | 依赖 Java 源端、双跑环境、生产窗口                  |

## 3. 演练步骤（待执行）

```powershell
# 1) 启动三端：Java 8080 / .NET 5000 / Gateway 5014
# 2) 干跑确认覆盖文件
./backend/tools/cutover-drill.ps1 -Modules /workflow -Target DotNet -DryRun
# 3) 切流并校验快照与探针
./backend/tools/cutover-drill.ps1 -Modules /workflow -Target DotNet
# 4) 契约门禁
./backend/tools/contract-gate.ps1
# 5) 流程冒烟：发起 → 办理 → 拿回 → 再次办理 → 完成（test_leave 闭环）
# 6) 回切演练
./backend/tools/cutover-drill.ps1 -Rollback
```

## 4. 遗留风险

0. **`flow_event_wait` 为 .NET 新增能力**：事件等待的消息投递 / 定时扫描（`workflow:event:message`、`workflow:event:scan`）在 Java 源端没有对应实现，切流前后都只由 .NET 侧处理；该表数据不参与跨栈回切比对，回切时需停止 .NET 扫描任务，避免双端重复触发。
1. **会话策略**：已决策不做跨栈会话互认，切流/回切一律重新登录；不再安排 LoginUser 序列化格式的端到端比对。
2. **跨栈事件顺序**：出站回调为"本地事务后旁路投递"，极端情况下 Java 侧可能先收到后发生的事件（乱序），需 Java 侧按 `flowStatus` 幂等收敛；
3. **拿回并发**：拿回与下一节点办理并发时，可能存在"刚办理即被拿回"的窗口，依赖后续节点的写冲突/审计补偿；
4. **CAP 表缺失**：当前 Outbox 为自研 `domain_event_outbox`，与方案 §5.10 的 CAP 方案不一致（已知偏差，未在本次范围）。
