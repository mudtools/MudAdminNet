# 登录欢迎消息推送方案（login-welcome-push-plan）

> **修订（2026-11-23）**：基础设施拆分已落地，文中"RuoYi.Infrastructure/xxx、类型位于 Infrastructure 目录"等路径为拆分前快照；现行程序集边界与类型归属以 [infrastructure-decomposition-plan.md](./infrastructure-decomposition-plan.md) 为准（Persistence.FreeSql / Caching.Redis / Documents / Identity / Ai / Platform / Infrastructure.Abstractions / 组合根）。

> **版本**：v2.0（2026-11-22 审查修订：三视角复核 + 坐标校正 + 测试补齐 + 分阶段实施）
> **v1.0 → v2.0 变更摘要**：见 §12「修订记录」。审查结论为**方案成立、按调整后实施**，主要调整 5 处：
> ① 明确"登录成功 toast 与本消息 toast 会在 1–2s 内叠加"的重复打扰裁定（保留 + 登记遗留项 F-05）；
> ② `Message:Enabled=false` 的票据语义改为确定性描述（端点先抛 → 票据不消费，TTL 自然过期）；
> ③ 前端两个映射函数收敛到 `stores/notify-mappers.ts`（既修 D5 又满足可测性，避免 Pinia/i18n 驱动）；
> ④ 刷新令牌护栏从"断言票据键缺失"改为反射护栏（该 Handler 不持有 `ICacheStore`，物理上不可能写票）；
> ⑤ 测试矩阵补齐"票据带 TTL""非法时区回退""关闭开关不消费票据"三类断言。
>
> **状态**：已实施（代码与本文一致；偏差一律先改本文再改代码）
> **目标**：补齐 Java 源端"登录成功 → 通知铃铛收到欢迎消息"的能力，对齐其跨节点、不落库、仅推一次的语义。
> **关系**：承接《消息推送功能审查》（缺陷 D1–D9 / S1–S5），复用 `docs/sse-push-remediation-plan.md` 交付的 SSE 通道；
> 推送通道约束见 `backend/AGENTS.md` §推送与站内消息；时间与时区约定见 `docs/datetime-utc-remediation-plan.md`。
> **影响面**：`RuoYi.SharedKernel`（1 常量 + 1 工具）＋ `RuoYi.Infrastructure`（签发漏斗写票 + 密码策略收敛）＋
> `RuoYi.Api`（1 新组件 + 1 处调用 + 1 行注册）＋ 前端 `frontend/admin`（1 新映射模块 + `notify.ts` 收敛 + `SSEMessage` 类型）。
> **零新增**：无第三方依赖、无配置键、无端点、无 DDL、无种子数据、**无 Contracts 签名变更**。

---

## 0. 三视角审查结论（v2.0 新增）

### 0.1 产品经理视角：问题真、必要性中、链条完整、方案次优但可接受

| 审查项 | 结论 | 依据 |
|---|---|---|
| 问题是否存在 | **存在**（能力缺口），但严重度低于 v1.0 的措辞 | Java 源端 `AuthController.login` 成功后推欢迎语；.NET 侧 5 种登录策略均无任何推送调用，`grep 欢迎` 全仓仅命中登录页 i18n，无实现 |
| 是否必要 | **中等**：不是缺陷修复，而是 parity 补齐 | 三条削弱理由：① 前端 `stores/auth.ts:68-72` 登录成功后**已弹** `登录成功 / 欢迎回来:{realName}`；② 欢迎消息不落库，刷新即消失（D6）；③ `layouts/basic.vue:127` 传 `:dot="false"`，**铃铛红点已关闭**，条目的可见性实际只靠 toast |
| 业务链条是否完整 | **完整**（含失败分支） | 登录（5 策略）→ 票据落共享缓存 → 建连消费 → 主题广播 → 前端分类/去重/角标，逐环有代码坐标与降级矩阵（§6.5）；缺口只有"票据作废时机"——已显式接受（不主动作废，靠 120s TTL） |
| 是否当前业务能力下的最优方案 | **次优但合理，予以采纳** | 更省的做法是纯前端：把问候语并入已有登录 toast（`stores/auth.ts` 3 行，零后端、零缓存、零时序），但会丢掉"铃铛条目"这一源端语义；本方案在 parity 与成本（≈0.7 人日、零新端口）之间取平衡，且所有原语（`ICacheStore.TakeAsync` / `IPushSessionManager.PublishMessageAsync`）均为既有能力 |

**必须登记的产品遗留（v2.0 新增）**：欢迎消息 toast（`收到新消息 / 上午好，欢迎登录 RuoYi.Net 后台管理系统`）会在登录成功 toast 之后 1–2s 再次弹出，同一屏出现两条欢迎语。**裁定：保留**——与上游 plus-ui 行为一致（源端同为"登录 toast + 5s 后铃铛消息 toast"），且铃铛红点已关闭时 toast 是唯一可见载体。若产品后续判定为噪音，走 §10 遗留项 **F-05**（把问候语并入登录 toast，后端链路可整体回退，因为本方案零 DDL/零配置）。

### 0.2 系统架构师视角：分层与链路正确，无架构冲突，4 处描述需修正

| 审查项 | 结论 |
|---|---|
| 分层 | **正确**。SSE 会话只存在于宿主（`HttpContext` 响应流），因此消费点必须在 `RuoYi.Api`；写票在 `RuoYi.Infrastructure`，两侧只经 Contracts 端口（`ICacheStore` / `IPushSessionManager` / `IOptions<DisplayOptions>` / `TimeProvider`）通信，不越层、不反向引用 |
| 生命周期 | **无 captive dependency**。`LoginTokenIssuer`（Scoped，`InfrastructureExtensions.cs:274`）注入 Singleton `ICacheStore`；`LoginWelcomeNotifier` 的四个依赖（`ICacheStore`、`IPushSessionManager`、`IOptions<>`、`TimeProvider`）全为 Singleton，注册 Singleton 成立 |
| 配置治理 | **零配置变更**。开关复用 `Message:Enabled`，时区复用 `Display:TimeZone`（`DisplayOptions.Resolve()`，非法标识回退 UTC）→ `config.manifest.json` 免改（否则 `ConfigManifestArchitectureTests` 双向校验会红） |
| 契约门禁 | **免重生成基线**。无端点/权限码/DTO 变更；`ContractTests.PushRegistrationTests` 只断言开关行为，不受影响；新增单例不影响 `DiSmokeTests`（该用例不装配宿主 `Program.cs`） |
| 修正 1 | `Message:Enabled=false` 时 `SseController` 在建连**之前**抛 `ServiceException`（`SseController.cs:42-45`），票据**不可能**被消费；v1.0 §8.1 的"TakeAsync 后键仍在（或端点直接拒绝建连）"属二义描述，v2.0 定为唯一断言：**端点拒绝建连、票据键仍在、TTL 到期自然消失** |
| 修正 2 | v1.0 称"票据写入失败仅 Warning"，但 `LoginTokenIssuer` 当前**无 logger**——v2.0 把它列为同一批次改动（`[LoggerMessage]` 源生成，符合仓库既有写法） |
| 修正 3 | 代码坐标错行：`notify.ts` 的映射函数在 22–67 行（v1.0 写 108–136 为 `refreshNotificationList` 区间）；`PasswordAuthStrategy` 内联签发在 130–154 行。v2.0 已按实际行号校正（§3） |
| 修正 4 | 刷新令牌护栏：`RefreshTokenCommandHandler` 只依赖 `ITokenService` / `IUserSessionManager` / `IOptions<AuthOptions>`，**没有** `ICacheStore`，物理上写不了票；因此护栏改为反射断言"构造函数不得出现 `ICacheStore`"（v1.0 的"断言票据键缺失"需要额外装配缓存，收益相同但成本更高） |
| 与现有架构冲突 | **无**。不新增消息通道、不改 `IMessageService` 语义（"落库+广播"仍唯一）、不改 `sys_message` 写入路径、不动 `readIds` 前端已读模型 |

### 0.3 高级程序员视角：1 处真实重复（必须收敛）、1 处近似重复（顺带收敛）、0 处功能重复

| 审查项 | 结论 |
|---|---|
| 功能重复 | **无**。全仓无任何"登录欢迎/问候"实现（`SharedKernel/Utils` 仅 `DateUtils` / `MessageUtils` / `StringUtils`），新增 `GreetingUtils` 不构成重复；且**只允许存在后端一份**（前端不得再写 `dayPeriod`，避免双份文案逻辑漂移） |
| 代码重复（必修） | `PasswordAuthStrategy.cs:130-154` 与 `LoginTokenIssuer.IssueAsync` 是同一段签发逻辑的复制（20+ 行），且已出现**细微不一致**：内联版用 `user.UserId`，漏斗版用 `loginUser.UserId ?? 0`。若不收敛，票据只能写在两处，未来第 6 种登录方式必漏（D8 的结构性成因）→ 收敛为单漏斗 |
| 代码重复（顺带） | 前端 `backNotificationToVbenNotification`（盒子里消息）与 `sseMessageToVbenNotification`（SSE 帧）形状/字段几乎相同，抽到 `stores/notify-mappers.ts` 后只保留一个 `toNotificationItem` 内核，同时把 i18n 标题作为参数传入 → 单测无需拉起 Pinia + i18n |
| 冗余风险 | 本方案的票据是"跨请求状态"，必须落共享缓存（宿主机内存字典会破坏"集群 A 登录 / B 建连"）；若日后产品要求"可查历史"，不要在本链路上加落库分支，直接走 F-01 |

---

## 1. 缺陷 → 裁定（继承 v1.0，含 v2.0 修正）

| 审查编号 | 缺陷 | 本方案裁定 | 落点 |
|---|---|---|---|
| D1 | 登录成功无任何推送调用（功能缺失本体） | **修复**：票据签发 + 建连消费 | §6.2 / §6.4 |
| D2 | `IMessageService.Send*` 只达本节点、`Publish*` 会落库，缺"跨节点且不落库"原语 | **无需扩端口**：直接复用 `IPushSessionManager.PublishMessageAsync(PushDto.Of([userId], payload))`（跨节点主题、不触库），语义与源端 `SseMessageUtils.publishMessage` 等价 | §4 ADR-2 |
| D3 | 源端"延迟 5 秒"是时序竞态补丁 | **不复制**：改为"登录写一次性票据 + SSE 建连 `GETDEL` 原子消费"，无计时器、无竞态 | §4 ADR-1 |
| D4 | 推送为旁路，失败无兜底 | **接受并显式化**：失败仅 Warning 日志，不阻断登录/建连；不落库（与源端一致） | §6.5 |
| D5 | 前端丢弃服务端 `title`，三个 Tab 条目标题同质 | **修复**：`title` 优先取服务端值，缺省回退 i18n（顺带把两个映射函数合并） | §7 |
| D6 | 欢迎消息刷新即消失；`readIds` 仅本地 | **维持源端语义**（不落库），列入非目标 | §1 / §10 |
| D7 | 多标签各建连接 → 可能重复提示 | **行为对齐源端**：票据只消费一次，但推送发到该用户全部在线连接 | §4 ADR-4 |
| D8 | 若写在密码策略会漏其余四种登录；写错位置（刷新）会重复 | **单漏斗**：票据只在 `LoginTokenIssuer` 签发；密码策略收敛到同一漏斗；刷新令牌不依赖缓存端口（反射护栏） | §4 ADR-3 / §6.2 |
| D9 | 时区：源端按服务器本地时区取时段，.NET 全链 UTC | **修复**：用既有 `DisplayOptions.TimeZone` 换算，零新增配置 | §6.3 |
| S1/S4 | 越权面 / 文案泄露账号 | **保持**：仅投递给登录者本人；文案只含时段问候 + 品牌名，不拼用户名/昵称/IP | §6.4 |
| S2 | `sys_message.send_user_ids` CSV 匹配 + 全表扫描 | **规避**：本方案不写 `sys_message` | §1 |
| S3 | 公告预览 `v-html` 依赖中间件剥离 | **不在本次范围**（独立安全跟进项） | §10 |
| **P1（v2.0 新增）** | 与既有登录成功 toast 重复打扰 | **保留并对齐上游**，登记 F-05；文档显式声明该行为是"预期"而非 bug | §0.1 / §10 |

---

## 2. 目标与非目标

**目标（本方案交付）**

1. 任一受支持的登录方式（password / sms / email / social / xcx）登录成功，且前端建立 SSE 连接后，通知铃铛出现**恰好一条**欢迎消息，落在「消息」Tab，并弹出一次 toast。
2. 与源端语义一致：**跨节点广播、不落库、仅登录时推一次**（刷新/重连/刷新令牌均不重复）。
3. 时区正确（容器 UTC 部署下呈现东八区时段问候）。
4. 推送不可用时（`Message:Enabled=false`、缓存抖动、连接瞬断）**绝不阻断登录或建连**。

**非目标（明确不做）**

- ❌ 不把欢迎消息写入 `sys_message`（不进入消息盒子，刷新后不可回溯）——源端即如此；若要可查历史走 F-01（需同时解决 S2 成本）。
- ❌ 不改造消息盒子读侧过滤（`send_user_ids` CSV 匹配性能独立跟进）。
- ❌ 不做服务端未读状态 / 多设备已读同步（`readIds` 维持前端持久化）。
- ❌ 不新增 `Message:Welcome*` 配置键（避免 `config.manifest.json` 双改与门禁联动）；开关统一复用 `Message:Enabled`。
- ❌ 不引入后台延迟任务 / 调度作业（`Task.Delay` 式 fire-and-forget 明确否决，见 ADR-1）。
- ❌ 不在前端另写一份时段问候逻辑（与后端 `GreetingUtils` 双份 → 文案漂移）；合并登录 toast 属 F-05。

---

## 3. 源端语义基准（上游 5.X 实测）

| 维度 | Java 源端 | 本方案 |
|---|---|---|
| 触发点 | `AuthController.login` 成功后，`scheduledExecutorService` 延迟 **5s** | 登录签发令牌时写票据；**SSE 建连时消费**（无延迟任务） |
| 投递 API | `SseMessageUtils.publishMessage(dto)` → Redis 主题 `global:sse` | `IPushSessionManager.PublishMessageAsync` → 主题 `global:message` |
| 落库 | 否（`SseEmitterManager.publishMessage` 内无 DB 写） | 否 |
| 目标范围 | `dto.userIds = [userId]`（该用户所有在线连接） | `PushDto.Of([userId], payload)`（同） |
| 文案 | `getTodayHour(now) + "好，欢迎登录 RuoYi-Vue-Plus 后台管理系统"` | `GreetingUtils.DayPeriod(local) + "好，欢迎登录 RuoYi.Net 后台管理系统"` |
| 类型/分组 | 无显式枚举，前端按 `source` 落「消息」Tab | `type=message`、`source=backend` → `getSseNotificationCategory` 判为 `system` → 「消息」Tab |
| 消息 ID | 无（不落库） | `MessageId=null` → SSE 帧不带 `id:` → 前端生成本地 id 去重 |

时段边界（源端 `DateUtils.getTodayHour`，24 小时制，本地时区；**6 点仍属凌晨、12 点单列中午、18 点仍属下午**）：

| 小时 | 0–6 | 7–11 | 12 | 13–18 | 19–23 |
|---|---|---|---|---|---|
| 文案 | 凌晨 | 上午 | 中午 | 下午 | 晚上 |

---

## 4. 现状链路与断点（坐标已按 v2.0 校正）

```
POST /auth/login
  └─ LoginCommandHandler → IAuthStrategy（5 种）
       └─ LoginTokenIssuer.IssueAsync → 签发 access/refresh → 写会话     ← ① 在此写"欢迎票据"
                                     ✗ 缺失：欢迎推送
前端登录成功 → stores/auth.ts 弹「登录成功/欢迎回来」toast → router.push → BasicLayout 挂载
  └─ useNotification().onMounted → notifyStore.startListeningMessage()
       └─ useNotifySse（watch accessToken, immediate）
            └─ GET /resource/message (SSE)                              ← ② 在此消费票据并投递
                 └─ SseSessionManager.ConnectAsync（登记会话 + `: connected` 注释帧）
前端收帧 → parsePushPayload → handleSseMessage
  └─ toast「收到新消息」+ mergeNotifications → 铃铛角标 / 「消息」Tab
```

断点唯一：**①→②之间没有任何代码**。其余环节（端点鉴权/限流/复验、帧格式、前端分类与去重）已验证可用。

关键代码坐标（改造前基线，2026-11-22）：

| 位置 | 现状 |
|---|---|
| `backend/hosts/RuoYi.Api/Controllers/AuthController.cs:19-23` | 登录仅 `mediator.Send`，无推送 |
| `backend/src/RuoYi.Infrastructure/Identity/LoginTokenIssuer.cs:9-40` | sms/email/social/xcx 共用签发漏斗（无票据、无 logger） |
| `backend/src/RuoYi.Infrastructure/Identity/PasswordAuthStrategy.cs:130-154` | 与上者重复的内联签发（无票据） |
| `backend/hosts/RuoYi.Api/Controllers/Push/SseController.cs:39-73` | 建连仅登记会话后等待关闭 |
| `backend/hosts/RuoYi.Api/Push/SseSessionManager.cs:170-192` | `PublishMessageAsync`：跨节点 + 不落库（直接复用） |
| `backend/hosts/RuoYi.Api/Program.cs:168-180` | 推送装配（`Message:Enabled` 单一开关） |
| `frontend/admin/src/stores/notify.ts:22-67` | 两个映射函数（丢弃 `title`）＋ `handleSseMessage` |
| `frontend/admin/src/stores/auth.ts:68-72` | 既有登录成功 toast（重复打扰来源，P1） |

---

## 5. 架构决策（ADR）

**ADR-1：票据消费优于延迟任务（否决 1:1 复刻 5s 延迟）**

延迟是"猜前端何时连上"：路由懒加载 + 首屏 chunk 在慢网下可超 5 秒，任务本身还是 fire-and-forget（本仓库已因未观察异常踩过坑）。改为：

- 登录成功（或入口兑换成功）→ `SET login:welcome:{clientId}:{userId} 1 EX 120`；
- SSE 建连成功 → `GETDEL login:welcome:{clientId}:{userId}`（`ICacheStore.TakeAsync`，原子）命中才推。

收益：无计时器、无竞态、天然幂等、跨节点安全（票据在共享缓存）。

**ADR-2：复用 `IPushSessionManager.PublishMessageAsync`，不扩 `IMessageService`**

`IPushSessionManager.PublishMessageAsync(PushDto)` 本身就是"跨节点主题广播、不触库"，消费点在宿主层（`SseController`），注入该端口即最贴合的分层位置。`IMessageService`（语义"落库 + 广播"）零改动，Contracts 零变更，不出现"第二套消息通道"。

**ADR-3：票据签发收敛到 `LoginTokenIssuer` 单一漏斗**

- 决策：票据写入放在 `LoginTokenIssuer.IssueAsync` 末尾；`PasswordAuthStrategy` 收敛到该漏斗（等价值重构）。
- 收益：新增第 6 种登录方式**不会漏推**（D8 结构性解法）；刷新令牌走独立实现且不持有缓存端口 → 不会重复推。
- 风险控制：`AuthStrategyLoginInfoTests`（5 策略 × 成功/失败矩阵）作回归网，并新增票据断言。

**ADR-4：一条票、一次消费、当时在线连接可见**

`TakeAsync` 原子消费 → 一次登录只触发一轮推送；推送按 `userIds` 发到该用户**投递时刻已登记的全部连接**（多标签并发建连时，晚于投递完成才登记的那条收不到，与源端同一语义——不要为此加"补发/重放"，那会退化成 D3 的延迟竞态）。若未来要求"只有触发建连的那个标签看到"，改为 `client.SendMessageAsync`（单点改动，不影响票据设计）。

**ADR-5：时区一律走 `Display:TimeZone`**

`DisplayOptions.Resolve()` 是全仓唯一时区事实源（Cron 解释、Excel 导出共用），默认 `Asia/Shanghai`，非法标识回退 UTC。问候语复用它，**不新增配置键**，不做 `DateTime.Now`（`DateTimeArchitectureTests` 门禁禁止）。

**ADR-6：文案与品牌名集中常量化**

品牌名与文案模板放 `LoginWelcomeNotifier` 的 `private const`，便于产品改字；不引入 i18n（服务端推送文案全为中文，与其他业务消息一致）。

**ADR-7（v2.0）：接受"双 toast"，不改前端登录反馈**

登录成功 toast（含 realName，即时、可靠、`Message:Enabled=false` 时仍在）与欢迎消息 toast（铃铛载体）职责不同，合并会牺牲其中之一：合并到登录 toast 则丢掉铃铛条目与跨节点语义；关掉登录 toast 则 `Message:Enabled=false` 时用户零反馈。因此保留两者，并在 §9 验收中把"两条 toast"写成**预期**。若产品否决，走 F-05。

**ADR-8（v2.0）：前端映射下沉为纯函数**

`backNotificationToVbenNotification` / `sseMessageToVbenNotification` 收敛为 `stores/notify-mappers.ts` 的 `toNotificationItem`（入参含 `fallbackTitle`）。收益：i18n 标题由调用方注入 → 单测无需 `createPinia` + SSE + i18n 初始化；两个映射共用同一内核，D5 只需修一处。

---

## 6. 方案总览（改造后时序）

```
① 登录（任一策略）或入口兑换（admin → biz/app）
   LoginTokenIssuer.IssueAsync / EntryExchangeHandler
     ├─ 签发 access/refresh → 写会话              （不变）
     └─ SET login:welcome:{clientId}:{userId}=1 EX 120s（失败仅 Warning）
        └─ 返回 LoginVo                            （不变，契约零变更）

② 前端进入布局 → 建 SSE
   GET /resource/message
     ├─ 鉴权 / 限流 / 登记会话 / `: connected`      （不变）
     └─ LoginWelcomeNotifier.TryDeliverAsync(userId, clientId)
          ├─ GETDEL login:welcome:{clientId}:{userId}
          │   └─ 未命中 → 返回（刷新/重连/二次建连均静默）
          └─ 命中 → PublishMessageAsync(
                     PushDto.Of([userId],
                       PushPayload.Of("message","backend", "上午好，欢迎登录 RuoYi.Net 后台管理系统")))
                     ├─ 主题就绪 → 跨节点广播到该用户全部连接
                     └─ 主题未就绪/失败 → 降级本节点投递（既有逻辑）

③ 前端
   handleSseMessage → toast「收到新消息」+ 列表项（type=system）
   → 「消息」Tab 显示 "消息(1)"
```

---

## 7. 后端实施明细

### 7.1 缓存键（`RuoYi.SharedKernel/Constants/CacheConstants.cs`）

在 `PwdErrLockKey` 之后追加（`login:` 命名空间与 `login:token:` 同域，便于排障与批量清理）：

```csharp
/// <summary>登录欢迎票据前缀（key = login:welcome:{clientId}:{userId}；登录/入口兑换写入、SSE 建连 GETDEL 消费，一次性）</summary>
public const string WelcomeTicketKey = "login:welcome:";

/// <summary>构造欢迎票据键：按客户端隔离，同用户多端在线时互不抢占彼此的欢迎消息</summary>
public static string WelcomeTicket(string clientId, long userId) => $"{WelcomeTicketKey}{clientId}:{userId}";
```

### 7.2 问候语工具（`RuoYi.SharedKernel/Utils/GreetingUtils.cs`，新增）

纯函数、无时钟依赖（时间由调用方传入，符合"领域方法不取当前时间"约定）：

```csharp
public static string DayPeriod(DateTimeOffset localTime) => localTime.Hour switch
{
    <= 6 => "凌晨",
    < 12 => "上午",
    12 => "中午",
    <= 18 => "下午",
    _ => "晚上"
};
```

### 7.3 票据签发（`RuoYi.Infrastructure/Identity`）

**(a) `LoginTokenIssuer`**：注入 `ICacheStore` + `ILogger<LoginTokenIssuer>`，在 `StoreRefreshTokenAsync` 之后写票：

- TTL `120s`（覆盖"登录 → 首屏 → 建连"的慢网尾部）；
- 写票包 `try/catch`，异常仅 Warning（登录结果不受影响）；
- 日志用 `[LoggerMessage]` 源生成（与 `PasswordAuthStrategy` / `SseSessionManager` 一致）。

**(b) `PasswordAuthStrategy`**：删除内联签发与 `ITokenService` 字段，改为：

```csharp
var loginUser = await _loginUserBuilder.BuildAsync(user, clientId, _options.DefaultDeviceType, ct)
                ?? throw new UserException("用户信息装配失败");
await LoginRecordWriter.RecordAsync(_fsql, user, _clientInfo.Ip, _logger, ct);
return await _tokenIssuer.IssueAsync(loginUser, clientId, ct);   // 票据在漏斗内签发
```

- 构造函数：`ITokenService` → `LoginTokenIssuer`；`_options` / `_timeProvider` 保留（验证码、锁定参数、LoginInfoEvent 时间在用）。
- **等价性核对**：原内联逻辑与漏斗逐行一致（`CreateAccessTokenAsync` → `CreateRefreshToken` → 回填 `Token/RefreshToken/ExpireTime` → `SaveSessionAsync` → `StoreRefreshTokenAsync` → 组装 `LoginVo`）。唯一差异是 refresh 记录的 UserId 取值（`user.UserId` → `loginUser.UserId ?? 0`）——登录路径上二者恒等（`LoginUserBuilder` 由同一 `SysUser` 装配），无行为变化。
- 受影响的构造点：`tests/RuoYi.UnitTests/AuthStrategyLoginInfoTests.cs`（`Password()` 工厂改为传 `_issuer`）；DI 装配无需改动（构造注入自动解析）。

**(c) 刷新令牌不加票据**：`RefreshTokenCommandHandler` 保持内联实现，**不得**改为调用 `LoginTokenIssuer`；由 §8.1 的反射护栏锁死。

### 7.4 建连消费与投递

**(a) 新增 `backend/hosts/RuoYi.Api/Push/LoginWelcomeNotifier.cs`**（宿主层组件，无状态，Singleton）：

```csharp
public async Task TryDeliverAsync(long userId, CancellationToken ct = default)
{
    try
    {
        // 一次性消费：命中即删除（GETDEL），并发/多标签只会有一轮推送
        if (await cache.TakeAsync<string>(CacheConstants.WelcomeTicketKey + userId, ct) is null) return;

        var local = TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), display.Value.Resolve());
        var payload = PushPayload.Of(PushType.Message, PushSource.Backend,
            $"{GreetingUtils.DayPeriod(local)}好，欢迎登录 {BrandName}");

        // 跨节点 + 不落库（与源端 publishMessage 等价；主题未就绪时端口内部降级本节点投递）
        await push.PublishMessageAsync(PushDto.Of([userId], payload), ct);
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        Log.LogWarning1(logger, ex, userId);   // 旁路能力：绝不影响 SSE 连接
    }
}
```

要点：必须在 `TakeAsync` 之后**立刻**投递；投递失败即丢弃（不落库是设计选择）；文案不拼用户名/昵称/IP（S4）；异常全捕获（缓存抖动不得打断长连接）。

**(b) `SseController`**：构造函数追加 `LoginWelcomeNotifier welcome`，在 `ConnectAsync` 之后、`WaitForCloseAsync` 之前调用（顺序不可颠倒：会话先可被投递命中）。

**(c) `Program.cs`**（推送装配区块内）：`builder.Services.AddSingleton<RuoYi.Api.Push.LoginWelcomeNotifier>();`

### 7.5 降级与失败矩阵

| 场景 | 预期行为 | 保障手段 |
|---|---|---|
| `Message:Enabled=false` | 端点**建连前**抛"推送功能未启用"；票据不被消费，120s 后自然过期；登录正常 | 既有端点拦截 + TTL |
| `sseEnable=false`（前端未建连） | 同上传票自然过期 | TTL |
| 缓存不可用/抖动 | 票据写入失败仅 Warning；建连消费异常被捕获 | 两处 `try/catch` |
| 主题未就绪/发布失败 | 端口内部降级为本节点投递；不影响连接 | 既有 `SseSessionManager.PublishMessageAsync` |
| 建连后立即断开 | 票已消费、消息丢弃（不落库语义） | 已接受（§2 非目标） |
| 同一用户 2 分钟内重复登录 | 后一次覆盖同键票据；先建连者消费，另一连接不再重复 | 单键 + GETDEL |
| 多标签同时建连 | `GETDEL` 原子，仅一个触发推送；随后发到该用户全部连接 | Redis 原子语义 |
| 集群（A 登录 / B 建连） | 票据在共享缓存，B 消费；主题广播跨节点投递 | `global:message` 主题 |
| 刷新页面 / 断线重连 | 无票据 → 不推送 | 一次性票据 |
| 刷新令牌（refresh） | 不写票据 → 不推送 | 刷新不走漏斗（反射护栏） |
| 无 Redis（首装前） | 登录本身已依赖会话缓存（既有行为）；本方案不额外抛错 | 写入/消费两侧兜底 |

---

## 8. 前端实施明细（`frontend/admin`）

**8.1 映射下沉（`src/stores/notify-mappers.ts`，新增）**

- `getSseNotificationCategory(m)`：`workflow` → `notice/type=notice` → 其余 `system`（逻辑不变，仅搬家）。
- `toNotificationItem(m: NoticeList|SystemList|WorkflowList, readIds, fallbackTitle)`：`title: m.title || fallbackTitle`（**D5 修复点**）。
- `sseMessageToNotificationItem(m, fallbackTitle)`：`title: m.title || fallbackTitle`；`id` 无 `messageId` 时生成本地唯一 ID（既有 `createLocalNotificationId`）。
- `stores/notify.ts` 改为调用这两个函数并传 `$t('component.notice.title')` 作为 fallback。

**8.2 类型（`src/api/common.d.ts`）**

`SSEMessage` 增加可选 `title?: string`（后端当前 SSE 帧不带 `title`，纯前瞻，不改变行为）。
同时把 `source` / `type` 联合类型补齐 `'llm'`：后端 `PushType.Llm` / `PushSource.Llm` 常量已定义（`SysMessageService` 用它排除落库），当前无生产者，属类型与常量对齐的前瞻补齐。

**8.3 不改动项**

`startListeningMessage` / `refreshNotificationList` / `handleSseMessage`（含 toast）/ 合并去重 / `readIds` 持久化 / 面板组件 `layouts/widgets/notification/notification.vue` 均不动——欢迎消息帧天然走 `type=system` 分类路径；`dom` 红点维持现状（`basic.vue` 传 `:dot="false"`，与 P1 裁定配套）。

---

## 9. 测试计划

### 9.1 后端

| 文件 | 用例 | 断言要点 |
|---|---|---|
| `UnitTests/GreetingUtilsTests.cs`（新） | 时段边界 0/6/7/11/12/13/18/19/23 | 与源端映射逐值一致（`+08:00` 输入） |
| 同上 | 时区换算：UTC 15:00 → 东八区 23:00 | `ConvertTime` 后为「晚上」（直接按 UTC 取会错成「下午」） |
| 同上 | 非法时区回退 UTC | `DisplayOptions{TimeZone="Not/AZone"}.Resolve()` == UTC |
| `UnitTests/LoginWelcomeTicketTests.cs`（新） | 签发即写票据 | `SetAsync("login:welcome:mud-admin-2026:100","1",120s)` 恰好一次 |
| 同上 | `UserId` 为空不写票 | `DidNotReceive().SetAsync(...)` |
| 同上 | 缓存抛异常仍返回令牌 | `LoginVo` 正常 |
| `UnitTests/AuthStrategyLoginInfoTests.cs`（扩） | 五策略成功各写一张票 | `MemoryCacheStore` 中 `login:welcome:mud-admin-2026:100` == `"1"` |
| 同上 | 登录失败（密码错/验证码错/未绑定）不写票 | 键不存在 |
| `UnitTests/RefreshTokenCommandHandlerTests.cs`（扩） | 刷新令牌不得接入漏斗 | 反射断言构造参数不含 `ICacheStore` / `LoginTokenIssuer` |
| `IntegrationTests/LoginWelcomeNotifierTests.cs`（新，离线 · 组件级） | 有票 → 投递一次 | `UserIds==[1]`、`Type=message`、`Source=backend`、`MessageId=null`、文案 == `晚上好，欢迎登录 RuoYi.Net 后台管理系统` |
| 同上 | 无票 → 不投递；同票两次只投一次 | `TakeAsync` GETDEL 语义 |
| 同上 | 缓存异常 → 不抛 | `await` 正常返回、零投递 |
| 同上 | 文案只含时段 + 品牌 | 前缀/后缀断言，不拼用户名 |
| `IntegrationTests/LoginWelcomeEndToEndTests.cs`（新，离线 · 端点级） | 登录 → 建连 → 收到且仅收到一条欢迎帧 | 真实 `SseController`+`SseSessionManager`+假主题回环；断言 `event: message` 恰好 1 次、**无 `id:` 行**、`userIds==[1]`、payload 反序列化后 `message` 正确 |
| 同上 | 刷新页面二次建连 | 建连成功（`: connected`）但无业务帧、主题只发布 1 次 |
| 同上 | `Message:Enabled=false` | 抛 `ServiceException`、票据键仍在、响应体为空（未写 SSE 头/帧） |

> 实现提示（v2.0）：`SseSessionManager` 的帧 JSON 走 `JsonSerializerDefaults.Web` 默认转义，中文在原始帧里是 `\uXXXX`。**断言文案必须先反序列化再比对**，不要直接在响应体里搜中文字面量（首版用例正是踩了这个坑）。
> 门禁：`DateTimeArchitectureTests`（禁本地时钟）、`IdentifierNamingArchitectureTests`（常量 PascalCase）、`ConfigManifestArchitectureTests`（无新键即免改）、`ContractTests`（无端点/权限码变化，免重生成基线）。

### 9.2 前端

| 文件 | 用例 |
|---|---|
| `src/stores/__tests__/notify-mappers.test.ts`（新） | 盒子条目 `title` 优先、缺省回退 fallback；`category` → `type` 分类；`readIds` 命中即 `isRead=true` |
| 同上 | SSE 帧分类：`source=workflow` → `workflow`；`type=notice` → `notice`；`type=message/source=backend` → `system` |
| 同上 | 无 `messageId` 帧生成本地 id 且互不相同（连续两帧不互相吞掉）；`link` 对 notice 置空 |
| `src/utils/sse/__tests__/notification.test.ts`（既有） | 合并去重/本地 id（保持绿） |

### 9.3 门禁命令（交付前全绿）

```powershell
Set-Location backend
dotnet build RuoYi.Net.slnx
./tools/gate.ps1                      # ArchTests / ContractTests / UnitTests / Demo / Workflow / 离线集成
Set-Location ../frontend/admin
pnpm typecheck
pnpm lint
pnpm test:unit
```

---

## 10. 验收标准与冒烟

**产品验收（AC）**

| 编号 | 场景 | 期望 |
|---|---|---|
| AC-1 | 账号密码登录成功并进入首页 | 先见「登录成功/欢迎回来」toast；1–2s 内铃铛「消息(1)」出现一条「上午好，欢迎登录 RuoYi.Net 后台管理系统」并弹「收到新消息」toast（**两条 toast 是预期**，见 ADR-7） |
| AC-2 | F5 刷新页面 | 不重复出现欢迎消息，不再弹 toast（一次性语义）；列表中的欢迎条目消失（不落库，§2 非目标） |
| AC-3 | 退出后重新登录 | 再次收到一条（新一轮登录） |
| AC-4 | 密码错误登录 | 无欢迎消息 |
| AC-5 | 短信/邮箱验证码登录 | 同样收到欢迎消息（单漏斗保障） |
| AC-6 | 同时开 3 个标签页登录 | 只触发一轮推送（`GETDEL` 原子），无「消息(3)」式重复计数；**投递时刻已建连**的标签各显示一条，晚于投递才建连的标签看不到（与源端 `publishMessage` 的"只发给当前在线连接"一致） |
| AC-7 | 后台关闭 `Message:Enabled` | 登录正常、无欢迎消息、端点返回业务错误、无异常堆栈 |
| AC-8 | 集群双节点（A 登录、B 承载 SSE） | 仍能收到（主题跨节点） |
| AC-9 | 发布公告（回归） | 「通知」Tab 正常收到，条目标题显示「通知公告消息」（D5 生效） |
| AC-10 | 消息盒子回归 | 「消息」Tab 的持久化系统消息标题由「消息」变为「系统消息」，与公告/工作流条目可区分 |

**手工冒烟脚本**

1. 启动 Api（`dotnet run --project hosts/RuoYi.Api`），前端 `pnpm dev`。
2. 登录 → 观察 toast/「消息(1)」/时段文案（AC-1），确认两条 toast 顺序（AC-1 预期）。
3. F5 → 无重复（AC-2）；退出再登录 → 再来一条（AC-3）。
4. 错误密码 → 无消息（AC-4）；短信登录（如已配置）→ 有消息（AC-5）。
5. 三标签登录 → 计数不叠加（AC-6）。
6. `POST /system/notice` 新增公告 → 「通知」Tab 收到且标题正确（AC-9）。

---

## 11. 风险、回滚与遗留

**风险**

| 风险 | 概率 | 影响 | 缓解 |
|---|---|---|---|
| 密码策略等价值重构引入签发差异 | 低 | 登录异常（P0） | 逐行等价核对 + `AuthStrategyLoginInfoTests` 5 策略矩阵 + 冒烟 AC-1/3/5 |
| 双 toast 被判为噪音 | 中 | 体验（非功能） | ADR-7 显式登记；F-05 可 3 行改回（问候语并入登录 toast） |
| 票据键残留（登出后 ≤120s） | 低 | 仅可能多弹一次欢迎语 | TTL 120s；值为 `"1"`，无敏感数据 |
| 建连多一次 Redis 往返 | 确定 | 建连延迟 +≈0.2ms | 仅建连触发，non-hot path |
| 欢迎消息"看得到但查不到" | 确定 | 用户困惑（刷新消失） | §2 非目标 + AC-2 写明；要可查走 F-01 |

**回滚**：五处后端改动（常量 / 工具 / 签发 / 通知器 + 端点调用 / 注册）+ 前端 2 文件，`git revert` 即恢复；无 DDL、无配置、无数据迁移 → 零残留。只想关不撤：注释 `Program.cs` 的注册与 `SseController` 的调用（票据自然过期）。

**遗留（不在本方案）**

| 编号 | 事项 | 触发条件 |
|---|---|---|
| F-01 | 欢迎消息"可查历史"（落库 `sys_message` + 读侧索引优化） | 产品要求可回溯；需同时解决 S2 |
| F-02 | 服务端未读状态 / 多设备已读同步（替换前端 `readIds`） | 多设备未读不一致 |
| F-03 | 公告预览 `v-html` 白名单清洗（DOMPurify） | 安全基线复评 |
| F-04 | `Message:Welcome*` 独立开关 | 运维要求按客户关闭欢迎语；需同步 `config.manifest.json` |
| F-05 | 把时段问候并入登录成功 toast（去掉铃铛欢迎条目与第二条 toast） | 产品否决双 toast（ADR-7） |
| F-06 | 铃铛红点（`basic.vue :dot`）恢复为"有未读即显示" | 产品要求更强的到达提示 |

---

## 12. 分阶段实施与修订记录

### 12.1 分阶段任务

| 阶段 | 内容 | 交付物 | 验收 |
|---|---|---|---|
| **P1** 基础件 | `CacheConstants.WelcomeTicketKey`、`GreetingUtils` + 单测 | 2 文件 + 1 测试文件 | `GreetingUtilsTests` 绿；ArchTests 命名/时钟门禁绿 |
| **P2** 签发漏斗 | `LoginTokenIssuer` 写票（含 logger）、`PasswordAuthStrategy` 收敛、策略矩阵扩展 | 2 改 + 1 测试扩展 | 5 策略成功写票、失败不写、`RefreshTokenCommandHandler` 护栏绿 |
| **P3** 建连投递 | `LoginWelcomeNotifier`、`SseController` 接线、`Program.cs` 注册 + 单测 | 3 文件 + 2 测试文件 | `LoginWelcomeNotifierTests`（组件级）与 `LoginWelcomeEndToEndTests`（端点级）绿；建连仅一次投递 |
| **P4** 前端 | `notify-mappers.ts` 下沉 + `title` 回退 + `SSEMessage.title` | 3 文件 + 1 测试文件 | `pnpm test:unit`/`lint`/`typecheck` 绿 |
| **P5** 收口 | 离线集成用例 + 全量门禁 + 手工冒烟 | 1 测试文件 + 记录 | §9.3 全绿、AC-1～AC-10 通过 |

### 12.2 修订记录（v1.0 → v2.1）

| # | 修订 | 原因 |
|---|---|---|
| 9 | 票据键由 `login:welcome:{userId}` 改为 `login:welcome:{clientId}:{userId}`；入口兑换（`EntryExchangeHandler`）补签目标端票据；前端 `pageshow` 仅在连接关闭时重建 | 业务端收不到欢迎消息：入口兑换路径不写票；同用户多端在线时管理端重连会抢先消费业务端票据（2026-11-28） |
| 1 | §0 新增三视角审查结论（PM/架构师/程序员） | 任务要求 + 为后续维护者保留判断依据 |
| 2 | P1 缺陷登记（双 toast）与 ADR-7、F-05、AC-1 措辞 | 审查发现与既有登录 toast 重复，v1.0 未提及 |
| 3 | §7.5 / §9.1 关闭开关的票据语义改为确定性描述 | v1.0 存在"TakeAsync 后键仍在（或端点直接拒绝）"二义 |
| 4 | 前端映射下沉 `notify-mappers.ts` + fallbackTitle 参数化（ADR-8） | 原 §8.2「把函数导出或下沉」未定稿；且单测不应驱动 Pinia/i18n |
| 5 | 刷新护栏改为反射断言 | `RefreshTokenCommandHandler` 无 `ICacheStore`，断言键缺失属过度设计 |
| 6 | 测试矩阵补：票据 TTL、非法时区回退、关闭开关不消费、连续两帧本地 id | v1.0 未覆盖的边界 |
| 7 | 代码坐标校正（`notify.ts:22-67`、`PasswordAuthStrategy.cs:130-154` 等） | v1.0 行号与实际不符 |
| 8 | §12 分阶段实施表与修订记录 | 任务要求"分阶段实施" |

**完成定义（DoD）**：§9.3 门禁全绿 + AC-1～AC-10 通过 + 本文件 §7/§8 与代码一致（偏离先改文档）。

### 12.3 实施记录（2026-11-22）

| 阶段 | 实际改动 | 结果 |
|---|---|---|
| P1 | `SharedKernel/Constants/CacheConstants.cs`（+`WelcomeTicketKey`）、`SharedKernel/Utils/GreetingUtils.cs`（新）、`tests/RuoYi.UnitTests/GreetingUtilsTests.cs`（新） | 9 组边界 + 时区换算 + 非法时区回退 全绿 |
| P2 | `Infrastructure/Identity/LoginTokenIssuer.cs`（+`ICacheStore`/`ILogger`+票据+`WelcomeTicketTtlSeconds=120`）、`PasswordAuthStrategy.cs`（-26 行内联签发，收敛到漏斗）、`tests/RuoYi.UnitTests/LoginWelcomeTicketTests.cs`（新）、`AuthStrategyLoginInfoTests.cs`（扩 10 例）、`RefreshTokenCommandHandlerTests.cs`（+反射护栏） | 五策略成功写票 / 五策略失败不写票 / TTL / 缓存异常 全绿 |
| P3 | `Api/Push/LoginWelcomeNotifier.cs`（新）、`Api/Controllers/Push/SseController.cs`（+1 依赖 +1 调用）、`Api/Program.cs`（+1 行注册）、`tests/RuoYi.IntegrationTests/LoginWelcomeNotifierTests.cs`（新）、`LoginWelcomeEndToEndTests.cs`（新） | 组件级 5 例 + 端点级 3 例 全绿（离线，无 Redis） |
| P4 | `stores/notify-mappers.ts`（新，含 `title` 回退）、`stores/notify.ts`（-54 行/+11 行，改为调用映射）、`api/common.d.ts`（+`title?`、类型补齐 `llm`）、`stores/__tests__/notify-mappers.test.ts`（新 12 例） | `pnpm test:unit` 393 例全绿；`typecheck` 通过；新增文件 `eslint` 零问题 |
| P5 | 全量门禁 | ArchTests 58 / ContractTests 80 / UnitTests 841 / Demo 22 / Workflow 331 / 离线集成 204 全绿 |

**偏差记录（实施中发现，已回写本文）**

1. `LoginWelcomeNotifier` 位于宿主程序集 `RuoYi.Api`，而 `RuoYi.UnitTests` **不引用** `RuoYi.Api`（只引用 Contracts/Application/Infrastructure）→ 组件级用例落在 `RuoYi.IntegrationTests`（该程序集已引用 Api，且 `PushSseTests` 同样是"无容器离线组件测试"）。未为此新增项目引用。
2. 首个端到端用例写成"在响应体里搜中文"，因服务端 JSON 默认转义（`\uXXXX`）而超时失败 → 改为反序列化断言；教训已写入 §9.1 提示。
3. `gate.ps1` 在当前 PowerShell（5.1，GBK 控制台）下解析 UTF-8 中文注释报"字符串缺少终止符"，无法一键跑门禁 → 改为逐套件执行，与 `gate.ps1` 覆盖范围一致。这是脚本编码/终端环境问题，与本方案无关。
4. `pnpm lint` 在仓库基线即红（`views/_core/oauth-common.tsx`、`views/system/user/data.tsx` 等 8 个**本次未改动**的文件存在 `perfectionist/sort-imports`、`no-non-null-assertion` 历史问题）；本次改动涉及的 4 个文件 prettier + eslint 均零问题。
