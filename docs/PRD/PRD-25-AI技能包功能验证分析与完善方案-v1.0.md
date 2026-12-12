# PRD-25 · AI 技能包功能验证分析与完善方案 v1.0

| 项目 | 内容 |
| --- | --- |
| 文档类型 | 功能验证分析报告（AI 智能体专家 + 产品经理双视角） |
| 分析对象 | 「AI 技能」（技能包）模块：`sys_ai_skill_package` + `ai_agent_skill_ref` + OSS(ai-skill) + 对话运行时消费链路 |
| 需求基线 | 需求说明-05-AI §FR-6.17~6.20、PRD-23 §3.5 |
| 代码基线 | MudAdmin.Net 当前 main 工作区（含「单一包裹目录兼容」改动，未提交） |
| 结论摘要 | 核心链路可用、安全校验扎实；但存在 **4 项高优先级缺陷**（版本机制空转、运行期静默失效、写命令无事务、OSS 残留），以及 **5 处前后端/契约逻辑断层**。建议按 P0 → P1 → P2 分批治理 |

> **实施状态（2026-12-12 复审）**：本报告缺陷已由 [PRD-26 AI 技能包 Bug 修复与功能完善实施方案 v1.1](./PRD-26-AI技能包Bug修复与功能完善实施方案-v1.1.md) 实施（M1–M4 主体 + R1–R4 收口）。v1.0 曾声称「全量完成」，复审发现回收不可推进、同名多版本静默丢技能、目录缓存放大全量正文等残留，已在 v1.1 §0 逐条修正；需求基线同步见 `docs/需求说明-05-AI.md` §FR-6.17。

---

## 1. 验证范围与方法

- 后端全链路走查：Controller → Command/Query → 领域模型 → 仓储 → 读模型 → 运行时目录 → 工具目录 → 对话装配。
- 前端全量走查：`views/ai/skill-package/*` + `api/ai/skill-package/*` + i18n + 单测。
- 对照需求基线逐条核验验收口径；用真实页面截图（essential-skills-package v1）交叉验证。
- 每条结论附 `file:line` 证据；未在代码中找到的结论明确标注「代码缺失」而非推测。

## 2. 功能现状全景

### 2.1 能力矩阵（管理端）

| 能力 | 实现 | 评价 |
| --- | --- | --- |
| ZIP 上传 | `POST /ai/skill-package/upload`（`AiSkillPackageController.cs:54`） | ✅ 安全校验完整（≤2MB / ≤50 条目 / ≤500KB 单文件 / 扩展名白名单 / 路径穿越拦截 / SKILL.md+frontmatter / 正文≤2万 / 资源≤50；已支持单一包裹目录剥离） |
| 列表查询 | `GET /list`（`:26`） | ⚠️ 注释称"分页"但实际全量返回（`IReadOnlyList`），无分页参数 |
| 详情查询 | `GET /{id}`（`:37`） | ⚠️ 接口注释承诺"返回已冻结的技能正文"，但 Vo 无 `Content` 字段（`AiFoundationDtos.cs:55-63`） |
| 启用/停用 | `PUT /status`（`:70`） | ⚠️ 多 ID 批量、CAS 并发保护；无引用保护、无事务 |
| 删除 | `DELETE /{ids}`（`:84`） | ⚠️ 有智能体引用拦截（`SysAiSkillPackageCommands.cs:120-123`）；逻辑删但 OSS 字节不清理、无事务 |
| 权限/审计 | 5 个端点均有 `[RequirePermission]` + `[OperLog]` | ✅ 齐 |
| 版本化重传 | 无端点 | ❌ 缺失（同名直接拒绝，`SysAiSkillPackageCommands.cs:60-63`） |
| 内容预览/资源下载 | 无 | ❌ 前端仅展示资源路径名（`index.vue:392-405`） |
| 契约基线 | `ContractTests/Baselines/openapi.baseline.json`、`Baselines/permissions.baseline.json` 已收录 | ✅ 契约测试覆盖 |

### 2.2 数据模型与运行时链路

```
sys_ai_skill_package ──(ai_agent_skill_ref: agent_version_id + skill_package_id, skill_version 冻结)──> SysAiAgentVersion
        │ ZIP 字节 → OSS(前缀 ai-skill) + sys_oss
        ▼
发布快照 SkillRefs[(packageId, frozenVersion)]
        ▼  对话装配 MafAiChatClient.cs:829-833
AiToolCatalog.GetVisibleFunctionsAsync ── AiSkillPackageCatalog.ListEnabledByIds/ListEnabledByRefs
        ▼  仅 Status=Normal 且版本一致者可见
每个技能注册为 AIFunction skill_{name}（≤MaxInjectChars≈8000 截断）
        ▼  调用时 AiSkillToolBuilder.BuildContent
注入 = 防注入边界标记 + 元信息 + 资源清单摘要(路径/字节/摘要) + SKILL.md 正文
```

设计亮点（值得保留）：

- 正文按**不可信内容**处理，注入时加边界标记与角色声明（`AiSkillToolBuilder.cs:27-75`）。
- 发布快照按「ID + 冻结版本号」回读，版本不一致时该技能**缺席而不是静默换新版**（`AiSkillPackageCatalog.cs:8-9`、`AgentSkillRef.cs:11-14`）——这是正确的分布一致性语义。
- 删除的引用保护覆盖全部版本（`AiAgentSkillStore.cs:105-106`）。

## 3. 验证发现：缺陷清单（按优先级）

### P0-1　版本机制空转，"覆盖更新入口"不存在

- **事实**：上传固定创建 v1（`SysAiSkillPackageCommands.cs:72`），同名冲突直接报错（`:60-63`），无任何升版/重传端点。
- **影响**：
  - `AgentSkillRef.SkillVersion` 的「发布冻结版本」语义永远只在 `v1` 上取值的**空转机制**；一旦未来允许升版而沿用现有「发布时重绑当前版本」逻辑（`SysAiAgentCommands.cs:307-312`），已发布快照将失去冻结意义。
  - Controller 注释宣称"同名冲突时提示覆盖更新入口"（`AiSkillPackageController.cs:52`），但系统中不存在该入口——**注释失实**，会误导后续维护者与用户。
  - 内容无 hash（`SysAiSkillPackage` 无内容指纹列），无法回答"两个 v1 是否同内容"。
- **产品判断**：技能包本质是"可演进的能力资产"。只进不出、不能升级，是用户心智中排名最高的缺口（详见 §6）。

### P0-2　运行期「静默失效」——停用即从对话中消失，无消费侧反馈

- **事实**：
  - 运行时目录只返回 `Status=Normal`（`SysAiSkillPackageRepository.cs:69-73,103`）；停用后技能工具直接从模型可见集消失，**对话链路无任何报错、降级提示或用户可见反馈**（全仓 `SkillUnavailable` 仅存在于发布校验器）。
  - **停用没有引用保护**：删除有（`SysAiSkillPackageCommands.cs:120-123`），停用无（`SetStatusHandler` `:79-110`）——管理员可以把**正在服务已发布智能体**的技能停掉。
  - 草稿绑定校验只查"存在且未删"、不查启用状态（`AiAgentSkillStore.cs:119-128`），直到发布体检才 Block（`AiAgentPublishValidator.cs:263-302`）。
- **影响**：线上对话能力突然缩水，用户与运营人员均无感知，属于**管理态与运行态状态不同步**的典型断层。

### P0-3　写命令缺事务语义（违反仓库硬约束）

- **事实**：三个写命令均未实现 `ITransactionalCommand`（`SysAiSkillPackageCommands.cs:17-24`；Handler 类签名 `:43-50/:79-80/:112-113`）。事务管道对未标记命令直接放行（`TransactionPipelineBehavior.cs:19-28`）。
- **影响**：
  - 多 ID 启停/删除逐条执行（`:91-107`/`:118-128`），中途失败**部分生效**，与 AGENTS.md §4「需要事务的写命令必须标 ITransactionalCommand」直接冲突（门禁靠人工检查，无自动拦截）。
  - 上传先 OSS 后入库（`:65-74`），两步无原子性：入库失败留**孤儿 OSS 对象**且无补偿；反向则产生"记录指向缺失字节"。
- **备注**：AGENTS.md 禁止用 `IAdo.Transaction` 包裹异步外部 I/O。正确解法是「DB 操作纳入事务 + OSS 失败补偿（outbox/清理任务）」，而非简单全包。

### P0-4　删除残留 + 更新时间空洞

- **删除残留**：逻辑删仅置 `DelFlag`（`SysAiSkillPackageRepository.cs:131-143`），ZIP 字节与 `sys_oss` 记录永久残留，全仓无孤儿清理任务。存储成本随"上传-删除"循环单调增长。
- **更新时间为空**：Insert 审计只填 `create_time`（`FreeSqlConfigurator.cs:168-182`），`update_time` 映射可空（`AiExtensionEntityMappings.cs:70`）、仅 Update 分支填充（`FreeSqlConfigurator.cs:184-193`）。上传后从未修改的行 `UpdateTime=null`，读模型原样透出（`AiSkillPackageQueryHandlers.cs:35`）→ **前端卡片显示 "-"**（本次实测截图即为该现象，`ai-skill-package-card.vue:27-29`）。这既是展示缺陷，也侧面印证"无版本演进"。

### P1 级（重要但非阻断）

| # | 缺陷 | 证据 | 影响 |
| --- | --- | --- | --- |
| P1-1 | 列表"伪分页"：UI 有翻页器，后端全量返回，前端 `paged:false` | `AiSkillPackageController.cs:25` vs `index.vue:58,116` | 数据量增长后首屏与交互劣化；与 RuoYi 列表心智不符 |
| P1-2 | 死参数：Query 暴露 `beginTime/endTime/status`，搜索表单只有关键字+状态 | `model.d.ts:20-21`、`skill-package-search.vue:14-26` | 契约冗余，易误导调用方 |
| P1-3 | `Ai:Skill:Enabled` 开关仅作用于上传校验，配置注释宣称覆盖"全部相关操作" | `AiOptions.cs:123` vs `AiSkillZipValidator.cs:43-46` | 运维预期与行为不符（功能开关语义漂移） |
| P1-4 | 管理端看不到 SKILL.md 正文（详情接口注释承诺 vs Vo 无 Content） | `AiSkillPackageController.cs:36` vs `AiFoundationDtos.cs:55-63` | 用户无法审核技能内容，信任链断裂 |
| P1-5 | 资源仅路径列表：无预览、无下载、无摘要明细 | `index.vue:392-405`、`AiSkillPackageVo.Resources` | 技能包"黑盒"，排查困难 |

### P2 级（体验细节）

- 上传成功无 toast；失败仅依赖全局错误通知，无重试引导（`index.vue:160-163`）。
- 启停/删除无 loading 与 try/catch，失败会产生未处理的 Promise rejection（`index.vue:185-192,226-231`）。
- 详情弹窗缺 version / status / 创建时间（截图与代码一致）。
- 卡片视图不支持批量启停（设计如此，`index.vue:271` 注释）；同名冲突文案没有配套的覆盖/改名引导。

## 4. 逻辑漏洞与逻辑断层专题

### 4.1 逻辑断层（结构性问题，比单点 bug 更值得关注）

1. **管理态 ↔ 运行态断层**：禁用即静默消失（P0-2）；停用不保护引用、绑定不校验启用——同一个"状态"在三个环节（绑定/发布/运行）三种语义。
2. **"冻结"半截机制**：只冻结版本号、无内容 hash、无升版路径，且发布时会把引用**重绑**到当前版本（`SysAiAgentCommands.cs:307-312`）。当前因只有 v1 而无实际影响，但语义承诺与能力储备不匹配，属于**预埋的逻辑债**。
3. **OSS ↔ DB 双写无一致性策略**：先 OSS 后入库、删除不回收、无 outbox/对账（P0-3/P0-4）。
4. **契约漂移**：三处注释/签名与实现不符（分页、详情正文、覆盖入口）+ 死参数 + 开关作用域漂移（P1-1/2/3/4）。契约测试只锁端点集合与权限，锁不住语义。
5. **操作可逆性不对称**：启用↔停用可逆、删除不可逆且有保护，唯独"停用"这个**看起来最轻的操作**能伤到线上。

### 4.2 逻辑漏洞核查（未发现问题的方面，明确记录）

- **越权面**：无。5 端点均挂权限码，列表/详情用 `ai:skill:list`，写操作 `ai:skill:manage`。
- **并发**：启停用 `ForUpdate`+CAS（`:93-105`）；同名唯一索引 `uk_sys_ai_skill_package_name` 真实存在（`AiExtensionEntityMappings.cs:72`），并发重复上传由数据库兜底（报唯一键异常而非静默重复）。
- **注入安全**：ZIP 校验链完整；SKILL.md 在注入时视为不可信并加边界标记——这两点是**同类系统最容易翻车的地方，本实现做对了**。
- **对外契约**：R<T>、OperLog、OpenAPI 分组均符合仓库规范。

### 4.3 前后端链路完整性核查表

| 环节 | 状态 | 说明 |
| --- | --- | --- |
| 页面 → API → Controller → Command/Query | ✅ | 5 端点一一对应，参数对齐 |
| 校验（结构/安全/长度） | ✅ | 后端完整，前端只做 2MB 预检（分工合理） |
| 权限 / 审计 | ✅ | 权限码与 OperLog 齐备，契约基线收录 |
| 列表字段 → 前端渲染 | ⚠️ | UpdateTime 可空导致 "-"；无真分页 |
| 详情 → 前端展示 | ⚠️ | 缺正文/版本/时间；资源不可访问 |
| 上传结果反馈 | ⚠️ | 成功后端返回 Message，前端未提示 |
| 写操作事务/一致性 | ❌ | 见 P0-3 |
| 管理动作 → 运行时可见性 | ❌ | 停用静默生效，无反馈闭环 |
| 版本演进 | ❌ | 无路径 |

## 5. 用户心智分析（产品经理视角）

### 5.1 目标用户与心智模型

- **主要用户**：AI 平台管理员（维护技能资产）、智能体编排者（为智能体挑选技能）。
- **自然心智**：「技能包 ≈ 应用商店里可安装的插件」——期望**浏览（名称/版本/说明/内容）→ 安装 → 升级新版本 → 停用可恢复 → 卸载无残留 → 被占用时有明确出路**。

### 5.2 现状心智落差

1. **"只进不出"的登记处**：不能升版、不能看内容、不能下资源——用户把它理解为"ZIP 文件登记簿"而非"能力资产库"。
2. **状态语义困惑**：既然有"已启用"标签，用户预期"禁用=下线但有痕迹"；实际"禁用=线上对话立即少个工具且无人知晓"。
3. **风险预告缺失**：删除弹了"智能体编排中移除"的出路（好），但停用什么都没有（更危险的操作反而更安静）。
4. **成就感缺失**：上传成功没有正反馈；失败只有一条错误；详情页信息量不足以支撑"要不要装这个技能"的决策。

### 5.3 完善方向（按用户价值排序）

1. **技能内容可见**：详情页渲染 SKILL.md（Markdown 视图）+ 资源摘要/下载 → 让用户"装之前能看清"。（P1-4/5，低成本高收益）
2. **版本化重传**：同名上传转为「覆盖为 vN+1（默认沿用上次选择）」；已发布快照按冻结版本继续服务旧版，草稿/新发布用新版 —— 需要同时修订发布重绑逻辑与 `SkillVersion` 校验口径。（P0-1，核心价值）
3. **停用保护/预告**：停用被引用技能时返回引用清单（哪些智能体的哪些版本），二次确认或引导解绑；可选：运行时把缺席技能以系统提示形式告知会话。（P0-2）
4. **删除可回收**：逻辑删同步删 OSS（软删宽限期 + 定时清理），并在删除确认中明示"字节将释放"。（P0-4）
5. **事务与一致性**：多 ID 命令标 `ITransactionalCommand`；OSS 上传移入事务后的补偿路径（失败重试/清理）。（P0-3）
6. **细节体验**：修复更新时间展示、真分页、成功 toast、按钮 loading/异常处理、批量操作反馈。（P1/P2）

## 6. 改进路线建议

| 阶段 | 内容 | 对应缺陷 | 验收要点 |
| --- | --- | --- | --- |
| 第一批（正确性） | 写命令事务化；停用引用保护与影响面返回；删除清理 OSS；修复 UpdateTime 展示 | P0-2/3/4 | 多 ID 操作原子；停用被引用时给出引用清单；OSS 无残留；列表时间非空 |
| 第二批（可用性） | 详情接口补 Content（或直接开新版详情页）；资源下载端点；Markdown 预览；成功/失败反馈完善 | P1-4/5、P2 | 管理端可审阅技能正文与资源 |
| 第三批（演进） | 重传升版（vN+1）+ 发布冻结口径修订（取消发布重绑或改为显式选择）；内容 hash；删除/覆盖的注释与契约同步 | P0-1 | 同名可升版；已发布快照不受升版影响（或明示语义） |
| 第四批（体验） | 真分页 + 时间筛选；开关作用域澄清；死参数清理；批量体验统一 | P1-1/2/3、P2 | 契约无冗余参数；分页与筛选项与 UI 一致 |

## 7. 结论

- **做对的**：安全校验链、不可信内容注入边界、发布快照版本冻结语义、删除引用保护、权限/审计/契约基线。
- **要治的**：版本机制空转（P0-1）、运行期静默失效（P0-2）、写命令无事务与 OSS 残留（P0-3/4），以及由此派生的 5 处逻辑断层。
- **总体判断**：这是一个**"能用的最小实现"**：CRUD 与安全合格，但距离"用户可信赖的技能资产管理系统"还差「可见性（内容/版本）+ 状态闭环（停用预告/反馈）+ 一致性（事务/存储回收）」三块基建。建议优先落地第一批（正确性），成本低、风险收敛立竿见影；第三批的版本化是产品价值最大但需要需求复审的部分。

---

## 附录 A：关键证据索引

| 主题 | 位置 |
| --- | --- |
| 端点全集/权限/审计 | `backend/hosts/MudAdmin.Api/Controllers/Ai/AiSkillPackageController.cs:26-96` |
| 命令与 Handler（无 ITransactionalCommand） | `backend/framework/MudAdmin.Application/System/SysAiSkillPackageCommands.cs:17-24,43-131` |
| ZIP 校验链 | `backend/framework/MudAdmin.Application/System/AiSkillZipValidator.cs:40-135` |
| 列表字段与更新时间 | `ReadModels/System/AiSkillPackageQueryHandlers.cs:30-36`；`EntityMappings/AiExtensionEntityMappings.cs:70,72`；`Persistence/FreeSqlConfigurator.cs:168-193` |
| 运行时目录（仅启用可见） | `ReadModels/System/AiSkillPackageCatalog.cs:12-21`；`Repositories/SysAiSkillPackageRepository.cs:69-73,103` |
| 引用绑定不校验启用 | `Repositories/AiAgentSkillStore.cs:105-128` |
| 发布体检拦截 | `backend/framework/MudAdmin.Application/System/AiAgentPublishValidator.cs:263-302` |
| 发布时重绑版本 | `backend/framework/MudAdmin.Application/System/SysAiAgentCommands.cs:307-312` |
| 工具注册与注入 | `backend/framework/MudAdmin.Ai/Tools/AiToolCatalog.cs:388-416`；`Tools/AiSkillToolBuilder.cs:27-75` |
| 前端交互断点 | `frontend/admin/src/views/ai/skill-package/index.vue:58,116,160-163,185-192,226-231,392-405` |
| 契约/权限基线 | `backend/tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json`、`Baselines/permissions.baseline.json` |

## 附录 B：术语

- **技能包（Skill Package）**：符合 Claude Skills 规范的 ZIP 分发单元，根目录（或唯一顶层目录）含 `SKILL.md`（frontmatter 需 name/description）。
- **冻结版本（SkillVersion）**：智能体发布快照记录的 skill_package 版本号；运行期按「ID+版本」回读正文，版本不一致即缺席。
