# AI 菜单与权限域重组方案

> 状态：**已全量实施**（2026-11-26，未发布项目，一次性落地，实施偏差见 §12）　|　版本：v1.1　|　日期：2026-11-26
> 上游文档：`ai-config-remediation-plan.md`（模型配置）、`ai-model-config-ux-remediation-plan.md`（配置 UX）、`ai-assistant-remediation-plan.md`（助手对话）、`ai-maf-integration.md`（MAF/MCP/会话）
> 本方案只处理**信息架构与权限域**，不改 AI 运行时行为。

## 0. 决策基线

已确认的三项决策，构成本方案不可协商的前提：

| # | 决策 | 影响 |
| --- | --- | --- |
| D1 | AI 智能体页面在近期路线内 | 一次性搬迁到位，不做"先建空目录"的过渡结构 |
| D2 | `ai:usage:*` 独立成权限码 | 用量看板从模型页弹窗升为独立页面，权限码 `ai:usage:list` |
| D3 | 接受 URL 从 `/system/ai-model` 变为 `/ai/model` | 菜单 `path` 可自由重排，仅需同步 1 处前端硬编码与 2 处文档 |

## 1. 现状诊断

### 1.1 结构现状

| 能力 | 前端页面 | 菜单注册 | 侧栏可达 |
| --- | --- | --- | --- |
| AI 助手 | `views/ai/assistant/`（11 个组件） | 一级菜单 `AI 助手`（`C` 型） | ✅ |
| AI 模型配置 + 用量弹窗 | `views/system/ai-model/` | 系统管理下 sort 13，**隐藏** | ❌ |
| AI 提示词资产 | `views/system/ai-prompt/` | 系统管理下 sort 17，**隐藏** | ❌ |
| AI 工具授权 | `views/system/ai-tool/` | 系统管理下 sort 16，**隐藏** | ❌ |
| AI 智能体 | **无页面** | **无菜单、无种子权限码** | ❌ |
| 用量分析 | 仅 `ai-usage-modal.vue` 弹窗 | 无菜单 | ❌ |

```134:137:backend/framework/MudAdmin.Infrastructure/Install/InstallSeedData.cs
                new(SystemDirId, 0, "系统管理", 1, "M", "system", null, null, "eos-icons:system-group"),
                new(MonitorDirId, 0, "系统监控", 3, "M", "monitor", null, null, "solar:monitor-camera-outline"),
                new(ToolDirId, 0, "系统工具", 4, "M", "tool", null, null, "ant-design:tool-outlined"),
                new(AssistantMenu, 0, "AI 助手", 5, "C", "assistant", "ai/assistant/index", "ai:chat:use", "lucide:bot"),
```

### 1.2 三个必须解决的问题

**P-1 治理能力不可发现。** 三个管理页 `Hidden: true` 且无侧栏入口，只能手输 URL；`views/ai/assistant/index.vue` 里的引导按钮硬编码了隐藏页路径。

```141:143:frontend/admin/src/views/ai/assistant/index.vue
function goModelConfig() {
  router.push("/system/ai-model")
}
```

**P-2 目录语义过载。** `系统管理` 下已 19 个菜单项（13 可见 + 6 隐藏），AI 的 3 项夹在「单据规则」「敏感词规则」之间。AI 模型密钥 / 提示词 / 工具授权属**业务能力配置**，与账号权限字典不是同类。

**P-3 权限域与菜单结构不同源。** 已出现两类失衡：

- `ai:agent:*` 5 个权限码只在 `AiAgentController` 与 `permissions.baseline.json` 中存在，**种子未登记** → 无法授权给任何角色。
- `ai:prompt:list` 是**孤儿权限码**：菜单 `C` 型声明的 perms 是 `ai:prompt:list`，但 `AiPromptController` 的 list 端点要求 `ai:prompt:query`，基线 `codes` 里也没有 `ai:prompt:list` → 授予该菜单并不能调用对应接口。

```277:289:backend/framework/MudAdmin.Infrastructure/Install/InstallSeedData.cs
            // AI 模型配置（setDefault/changeStatus/test 复用 ai:model:edit，不额外建孤儿权限点）
            Btn(1761400000000001630L, AiModelMenu, "模型查询", "ai:model:list", 1),
            ...
            // AI 提示词资产（list 由菜单权限覆盖）
            Btn(1761400000000001080L, AiPromptMenu, "提示词查询", "ai:prompt:query", 1),
```

**P-4 用量权限越权。** 看板复用 `ai:model:list`，给运营看用量等于给 `apiKey` 编辑页的入口。

```14:27:backend/hosts/MudAdmin.Api/Controllers/Ai/AiUsageController.cs
/// AI 用量看板（docs/ai-config-remediation-plan.md §5.3 / P3）：
/// 只读聚合接口，权限沿用 <c>ai:model:list</c>（谁能看模型清单，谁就能看模型用量，
/// 不另建 <c>ai:usage:*</c> 权限码——避免只授了查看权却看不到用量这类孤儿权限问题）。
/// </summary>
[ApiController]
[Route("ai/usage")]
[Authorize]
public sealed class AiUsageController(IMediator mediator) : ControllerBase
{
    [OperLog("AI 用量", BusinessType.Other, Action = "查询用量总览", Target = "AI 用量")]
    [HttpGet("overview")]
    [RequirePermission("ai:model:list")]
```

> 原注释担心的"孤儿权限"问题，在本方案里通过**同时补齐种子按钮**解决（见 §4.3），不会出现"授了看不到"。

### 1.3 后端能力已经就绪，缺的只是入口

| 维度 | 现状 |
| --- | --- |
| AI 端点 | 36 个（对话 6 / 会话 4 / 模型 8 / 提示词 5 / **智能体 10** / 工具 2 / 用量 1）+ MCP 3 个 |
| AI 数据表 | 10 张（含 `sys_ai_agent` / `sys_ai_agent_version` / `sys_ai_agent_knowledge_ref` / `sys_ai_usage`） |
| 智能体契约 | 草稿（含乐观锁 `DraftVersion`）、发布冻结快照、版本历史、知识引用表全套就绪（`Api.Contracts/Ai/AiAgentContracts.cs`） |
| 智能体种子 | 内置 `system-assistant` + `system.assistant` 提示词已声明（`InstallSeedData.cs:411+`） |
| 助手消费侧 | 已实现智能体下拉（`chat-header.vue:104`），数据来自 `/ai/config` 的 `agents` |

**结论：智能体页面是"照着契约画 UI"，不需要新增任何后端端点。**

## 2. 目标信息架构

### 2.1 菜单树

```
AI 助手    (C, assistant, ai/assistant/index, ai:chat:use)          ← 一级，保持不动
AI 管理    (M, ai, —)                                                ← 新建一级目录
 ├ AI 模型      (C, model,   ai/model/index,   ai:model:list)    sort 1
 ├ 提示词资产   (C, prompt,  ai/prompt/index,  ai:prompt:query)  sort 2
 ├ 工具授权     (C, tool,    ai/tool/index,    ai:tool:list)     sort 3
 ├ AI 智能体    (C, agent,   ai/agent/index,   ai:agent:query)   sort 4
 └ 用量分析     (C, usage,   ai/usage/index,   ai:usage:list)    sort 5
```

设计取舍：

1. **助手不进目录**。助手是全员高频（`ai:chat:use`），治理页是超管低频（`ai:model:*`）。混进同一容器后，只有 `ai:chat:use` 的普通用户会看到"一个只含 1 项对自己可见的目录"，点击成本 +1 无任何收益。
2. **系统管理减负 3 项**（可见项 13 → 10）。
3. **`Hidden` 全部取消**，治理页回到侧栏，可发现性从"手输 URL"变为"两次点击"。

### 2.2 URL 变更

| 页面 | 旧 URL | 新 URL | 说明 |
| --- | --- | --- | --- |
| 模型配置 | `/system/ai-model` | `/ai/model` | 硬编码修正点 1 处 |
| 提示词资产 | `/system/ai-prompt` | `/ai/prompt` | 无外部引用 |
| 工具授权 | `/system/ai-tool` | `/ai/tool` | 无外部引用 |
| AI 智能体 | — | `/ai/agent` | 新增 |
| 用量分析 | — （弹窗） | `/ai/usage` | 新增 |

`RouterPath` 只返回自身 `path`，前端路由按 `parentPath/childPath` 拼接（`import.meta.glob('../views/**/*.vue')` 按 `component` 字符串解析物理路径，`router/access.ts:201`）。因此**子菜单 `path` 必须短名**（`model` 而非 `ai-model`），`component` 必须与物理文件路径严格一致。

### 2.3 权限码矩阵

| 权限码 | 改造前 | 改造后 | 变化 |
| --- | --- | --- | --- |
| `ai:chat:use` | 类级，菜单已种 | 不变 | — |
| `ai:model:list/add/edit/remove` | 已种，一致 | 不变 | — |
| `ai:tool:list/edit` | 已种，一致 | 不变 | — |
| `ai:prompt:query/add/edit/remove` | 已种 | 不变 | 阶段一：菜单 `C` 的 perms 改 `ai:prompt:list` → `ai:prompt:query`，修孤儿 |
| `ai:agent:query/add/edit/remove/publish` | **未种**（代码与基线有） | 5 个按钮种子 | 阶段三：新增，消孤儿 |
| `ai:usage:list` | **不存在** | 控制器 + 菜单 + 按钮 | 阶段二：新增，拆越权 |

**命名规则（写入本方案约束）**：菜单 `C` 型的 `perms` 必须等于其落地页面首个 list 端点的实际权限码。这是防止 `ai:prompt:list` 类孤儿再次出现的最小纪律。

## 3. 种子变更清单

### 3.1 ID 分配（均为核心段 `< 1761400000000020000`，已核实空闲）

| 用途 | ID | 类型 |
| --- | --- | --- |
| AI 管理目录 | `1761400000000000005L` | `M` |
| AI 智能体菜单 | `1761400000000000139L` | `C` |
| 用量分析菜单 | `1761400000000000140L` | `C` |
| 智能体查询/新增/修改/删除/发布 | `1761400000000001642L` ~ `1646L` | `F` |
| 用量查询 | `1761400000000001650L` | `F` |

**菜单 ID 全部复用既有值**（`AiModelMenu=0134`、`AiToolMenu=0137`、`AiPromptMenu=0138`）——角色授权行按 `menuId` 存储，ID 不变则**授权零丢失**。

### 3.2 菜单行改写

`InstallSeedData.cs` 变更：

```csharp
// 常量区（约 :92-125）
public const long AiDirId = 1761400000000000005L;
private const long AiAgentMenu = 1761400000000000139L;
private const long AiUsageMenu = 1761400000000000140L;

// 一级菜单（约 :134-137）：追加
new(AiDirId, 0, "AI 管理", 6, "M", "ai", null, null, "lucide:sparkles"),

// 原三行（:152 / :155 / :156）从 SystemDirId 移出，改为挂 AiDirId、取消 Hidden、path 短名
new(AiModelMenu,  AiDirId, "AI 模型",    1, "C", "model",  "ai/model/index",  "ai:model:list",  "lucide:bot-message-square"),
new(AiPromptMenu, AiDirId, "提示词资产", 2, "C", "prompt", "ai/prompt/index", "ai:prompt:query", "lucide:notebook-pen"),
new(AiToolMenu,   AiDirId, "工具授权",   3, "C", "tool",   "ai/tool/index",   "ai:tool:list",   "lucide:wrench"),
new(AiAgentMenu,  AiDirId, "AI 智能体",  4, "C", "agent",  "ai/agent/index",  "ai:agent:query", "lucide:brain-circuit"),
new(AiUsageMenu,  AiDirId, "用量分析",   5, "C", "usage",  "ai/usage/index",  "ai:usage:list",  "lucide:chart-column"),
```

> 图标须存在于离线图标集（`pnpm generate-offline-icons`），落地时以该脚本校验；缺失会构建失败，不要在提交前跳过。

### 3.3 按钮新增（与所属菜单同批提交）

**硬约束**：`InstallSeedValidator` 会校验父级菜单存在（缺失报"父级 N"错误，见 `InstallSeedValidatorTests.cs:70-80`）。因此**菜单行与其按钮必须同一批落地**，不能"先建权限码、后建菜单"。三批分配的按钮如下：

```csharp
// 阶段二：AI 用量（只读，独立于 ai:model:*）—— 与 AiUsageMenu(0140) 同批
Btn(1761400000000001650L, AiUsageMenu, "用量查询", "ai:usage:list", 1),

// 阶段三：AI 智能体（草稿/版本/发布各自独立，不复用 edit）—— 与 AiAgentMenu(0139) 同批
Btn(1761400000000001642L, AiAgentMenu, "智能体查询", "ai:agent:query",   1),
Btn(1761400000000001643L, AiAgentMenu, "智能体新增", "ai:agent:add",     2),
Btn(1761400000000001644L, AiAgentMenu, "智能体修改", "ai:agent:edit",    3),
Btn(1761400000000001645L, AiAgentMenu, "智能体删除", "ai:agent:remove",  4),
Btn(1761400000000001646L, AiAgentMenu, "智能体发布", "ai:agent:publish", 5),
```

阶段一**不新增任何 AI 菜单与按钮**：只建 `AI 管理` 目录（`0005`）并把 3 个既有菜单改挂到它下面，`ai:agent:*` / `ai:usage:list` 维持现状（仍是"代码有、种子无"），等对应页面同批补齐。

## 4. 后端改动

### 4.1 拆用量权限码（阶段二，与用量页同批）

`AiUsageController.cs`：注释重写 + `RequirePermission("ai:usage:list")`。

注释要说明的是**现在为什么这样设计**，不要写"此前沿用 ai:model:list"这类过程叙事：

```
/// 只读聚合接口，独立权限码 ai:usage:list：
/// 授予运营岗查看用量时，不同时授予 ai:model:* （模型页含 apiKey 凭据编辑能力）。
```

### 4.2 重生成权限基线

`permissions.baseline.json` 是机器导出产物，**不要手改**：

```powershell
# backend/ 目录下
$env:MUDADMIN_CONTRACT_UPDATE=1; dotnet test tests/MudAdmin.ContractTests
Remove-Item Env:\MUDADMIN_CONTRACT_UPDATE
```

预期 diff（仅这两处，出现其它变动说明误改）：
- `actions["AiUsageController.Overview"]`：`["ai:model:list"]` → `["ai:usage:list"]`
- `codes`：`ai:model:list` 保留（模型端点仍在用），新增 `"ai:usage:list"`（字母序落在 `ai:tool:list` 之后）

审查该 diff 后再提交。阶段一不动控制器，故**基线零变化**。

### 4.3 无后端代码改动项

- **智能体**：10 个端点、DTO、发布快照、乐观锁、内置种子全部就绪，本方案不动后端。
- **菜单/权限落库**：种子同步支持更新既有菜单（`MenuUpdated` 计数），不需要删库重建；`Seeds:AutoSync=true`（默认）启动即生效，也可用 `POST /system/module-seed/sync` 手工触发。
- **路由祖先补齐**：`GetRoutersQueryHandler` 以 `includeAncestorDirs: true` 加载（`SysMenuQueryHandlers.cs:83-84`），自定义角色即使只授了子菜单，新目录也会被自动补进路由，**不会出现断链空白页**。

## 5. 前端改动

### 5.1 文件迁移（推荐，与菜单同批）

`component` 字符串必须等于物理路径去掉 `views/` 前缀，否则动态 import 落到 `NotFound`。既然菜单要改，一次搬到语义正确的目录：

| 现路径 | 新路径 |
| --- | --- |
| `views/system/ai-model/**` | `views/ai/model/**` |
| `views/system/ai-prompt/**` | `views/ai/prompt/**` |
| `views/system/ai-tool/**` | `views/ai/tool/**` |
| `api/system/ai-model/**` | `api/ai/model/**` |
| — | `views/ai/agent/**`（新增） |
| — | `views/ai/usage/**`（新增） |
| — | `api/ai/agent/**`、`api/ai/usage/**`（新增） |

迁移后需同步各文件内的 `import` 路径（`@/api/system/ai-model` → `@/api/ai/model`）。

`api/system/ai-model/model.d.ts` 中的 `AiUsageOverview` / `AiUsageItem` 迁入 `api/ai/usage/model.d.ts`，模型页不再承载用量类型。

### 5.2 AI 智能体管理页（`views/ai/agent/index.vue`）

**列表**（`VxeGrid`，对齐 `ai-prompt` 页骨架）：

| 列 | 字段 | 备注 |
| --- | --- | --- |
| 标识 | `agentKey` | 等宽字体，创建后不可改 |
| 名称 | `name` | |
| 说明 | `description` | 超长省略号 |
| 状态 | `status` | `0` 启用 / `1` 停用（`el-tag`） |
| 内置 | `isBuiltIn` | `system-assistant` 行禁删 |
| 已发布版本 | `publishedVersionNo` | 空显示"未发布" |
| 更新时间 | `updateTime` | |
| 操作 | — | 编辑草稿 / 版本历史 / 发布 / 删除 |

筛选：`agentKey` / `name` / `status` / `isBuiltIn`（对应 `SysAiAgentQueryBo`）。

**草稿编辑器**（`agent-draft-drawer.vue`，按 `AiAgentDraftConfig` 分组）：

| 分组 | 字段 | 控件与数据源 |
| --- | --- | --- |
| 基础信息 | `agentKey` / `name` / `description` / `status` | 编辑态 `agentKey` 只读 |
| 运行 | `Mode`（当前仅 `single`） / `ModelKey` | 模型下拉取 `aiModelList`（仅启用项），空则提示"先在 AI 模型中启用模型" |
| 提示词 | `Prompt.PromptKey` / `Prompt.Version` | 下拉取 `aiPromptList` |
| 采样参数 | `Temperature` / `TopP` / `MaxOutputTokens` | 留空 = 用模型默认 |
| 知识召回 | `Recall` / `TopK` / `Threshold` / `NoHitReply` / `RerankModelKey` / `Ids` | `Ids` 仅用于草稿入参，知识引用以关系表为唯一真相；`RerankModelKey` 仅可从 Rerank 类型模型中选择，留空 = 不重排 |
| 技能 | `Skills.ToolNames`（多选，取 `/ai/tool/list`）/ `McpServerIds`（只读展示 `Ai:McpServers` 已配置项） | 授权由"工具授权"页承担 |
| 编排预算 | `Orchestration.MaxMessages` / `MaxContextChars` | 后端校验上下文字符 1000–1000000 |
| 交互增强 | `Basic.OpenScript` / `OpenQuestions` / `Commands` / `QuestionRecommend` / `BackgroundImg` / `WebSearch` | |

保存：新建 `POST /ai/agent/draft`，更新 `PUT /ai/agent/draft`（必须回传 `agentVersionId` + `draftVersion` 参与乐观锁）。冲突时后端抛业务异常，前端提示"草稿已被他人修改，请刷新后重试"。

**版本历史**（`agent-version-drawer.vue`）：`GET /ai/agent/{agentId}/versions` 列表（`VersionNo` / `Status` ∈ `Draft|Published|Archived` / `PublishedAt` / `ConfigHash` 前 8 位），点击 `GET /ai/agent/version/{id}` 只读展示 `ConfigJson`（`vue-json-pretty` 已具备依赖）。`ConfigJson` 只渲染，不提供回滚写入（见 §11-4）。

**发布**：`PUT /ai/agent/{agentId}/publish`，body `{ agentVersionId, version }`，二次确认框需展示"知识库未接入时召回配置不生效"提示。

**删除**：`DELETE /ai/agent/{ids}`，body `{ versions: number[] }`。控制器强校验 `Versions.Length === ids.Length`（`AiAgentController.cs:92-96`），**前端必须逐行传对应 `Version`**，不能用 `0` 占位。

> **页面不提供删除按钮**：`DeleteSysAiAgentCommandHandler` 在 `HasReferencingVersionsAsync` 为真时拒绝删除，而该判定包含 `Draft` 状态版本（`SysAiAgentRepository.cs:87-91`），创建智能体即产生首个草稿、草稿又没有归档/删除端点 → 删除路径在设计上不可达。管理端因此只提供「停用」（`status=1`）与 `ai:agent:remove` 权限码保留（端点与权限码仍由控制器使用，不构成孤儿）。需要真删除时应先补「归档草稿」能力，属独立需求。

### 5.3 AI 用量分析页（`views/ai/usage/index.vue`）

从 `ai-usage-modal.vue` 升为页面，数据源不变（`GET /ai/usage/overview?days=N`，窗口夹在 `[1,90]`）：

- 顶部卡片：`TotalCalls` / `SuccessRate` / `Failures` / `DegradedCalls` / `InputTokens + OutputTokens` / `AvgDurationMs`
- 明细表：按 `ModelKey` 聚合的 `Calls` / `Failures` / `SuccessRate`（前端算）/ `InputTokens` / `OutputTokens` / `AvgDurationMs`
- 时间窗：7 / 14 / 30 / 90 天切换
- 空态文案："所选窗口内没有调用记录"（不要写成"AI 未启用"，两者语义不同）

删除 `ai-usage-modal.vue`：模型页工具栏按钮改为「用量分析」跳转 `/ai/usage`，按 `ai:usage:list` 门控显示，消除双实现。

### 5.4 跳转与文案修正

| 位置 | 改动 |
| --- | --- |
| `views/ai/assistant/index.vue:142` | `router.push("/system/ai-model")` → `/ai/model` |
| 助手引导态按钮 | 改为按 `ai:model:list` 门控 + 上方新路径 |
| 模型页工具栏 | 移除弹窗调用，改为跳转用量页 |

## 6. 权限与角色迁移

| 角色 | 迁移结果 |
| --- | --- |
| 超管（`SuperAdminRoleId`） | 种子同步自动授予全量（含新目录与 5 个新菜单） |
| 内置「本部门及以下」「仅本人」 | `InstallSeedWriter.EnsureRoleGrantsAsync` 覆盖；"仅本人"按 `selfServiceMenuIds` 判定，**AI 管理目录不应进入自助范围** |
| 自定义角色 | **不会自动补授权**。需在「角色管理」勾选 `AI 管理` 目录及其子项；未勾父目录时路由仍可用（祖先补齐），但树上是半选态，需在发布说明里写明 |

**运营岗配置建议**（写入发布说明）：新角色「AI 运营」只勾 `AI 管理 > 用量分析`（`ai:usage:list`），不勾模型配置 —— 这正是 D2 的落地价值。

## 7. 门禁与测试

### 7.1 必改（不改即红）

| 文件 | 改动 |
| --- | --- |
| `tests/MudAdmin.ContractTests/SeedPermissionCoverageTests.cs:56-77` | 两条 `[Fact]` 的断言 `ParentId == SystemDirId` / `Hidden == true` / `Component == "system/ai-*/index"` 全部失效。阶段一重写为：断言 `ParentId == AiDirId`、`Hidden == false`、`Component == "ai/*/index"`；阶段二/三再分别把 `ai:usage:list`、`ai:agent:*` 纳入"必须有按钮种子"的覆盖集合（建议一开始就改成数据驱动表，避免逐条追加） |
| `tests/MudAdmin.ContractTests/Baselines/permissions.baseline.json` | 阶段二 `MUDADMIN_CONTRACT_UPDATE=1` 重生成（§4.2）；阶段一/三无需变动 |

### 7.2 新增测试

| 阶段 | 用例 | 断言 |
| --- | --- | --- |
| 一 | `AI管理目录下菜单必须可见且权限码与端点一致` | 遍历 `AiDirId` 子菜单：`Hidden == false`；`perms` ∈ 基线 `codes`（阶段一 3 项，终态 5 项，用例按当前子项数遍历即可） |
| 一 | `AI菜单不得残留在系统管理目录` | 不存在 `ParentId == SystemDirId && Perms.StartsWith("ai:")` |
| 二 | `用量看板权限码必须与模型配置分离` | 基线中 `AiUsageController.Overview` 的权限码 == `ai:usage:list`，且全量 `codes` 含该码 |
| 三 | `智能体权限码必须全部有按钮种子` | `ai:agent:query/add/edit/remove/publish` 均在 `SeededButtonPermissions()` 中 |
| 一 | 新 ID 段无占用 | `AiDirId` / `0139` / `0140` / `1642-1646` / `1650` 唯一（`InstallSeedValidator` 已覆盖重复主键，只需确保不撞号） |

### 7.3 无需改动

- `SchedulerAiEndpointTests`：只校验路由存在与匿名拒绝，权限码由基线精确断言，路由未变 → 不受影响。
- `InstallSeedValidatorTests.cs:57-67`：断言 `AI 助手` 菜单（`0004`）的名称/权限码/组件，助手菜单不动 → 不受影响。

### 7.4 验收命令

```powershell
# 后端（backend/ 下）
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ContractTests
dotnet test tests/MudAdmin.ArchTests
dotnet test tests/MudAdmin.UnitTests

# 前端（frontend/admin/ 下）
pnpm typecheck
pnpm lint
pnpm test:unit
pnpm generate-offline-icons
```

## 8. 分期与交付物

> **实际执行**：项目未发布、无需兼容旧数据与过渡方案，三阶段已按用户决策**合并为一次性全量落地**（结果见 §12）。下文保留分期口径，仅用于说明各项改动之间的前置依赖（如"菜单与按钮必须同批"、"用量页与权限码拆分同批"）。

### 阶段一：目录搬迁（纯结构，零后端改动）

1. `InstallSeedData.cs` §3.2：新增 `AiDirId`（`0005`）一级目录；3 个既有 AI 菜单改挂 `AiDirId`、`Hidden: false`、`path` 短名、`component` 指向新物理路径；同时把 `AiPromptMenu` 的 perms 修为 `ai:prompt:query`。
2. 前端 3 页迁移（`views/system/ai-*` → `views/ai/*`）+ `api/system/ai-model` → `api/ai/model` + 助手跳转路径修正。
3. `SeedPermissionCoverageTests` 两条断言重写为 §7.1 口径。
4. **不动** `AiUsageController`、**不动**权限基线、**不新增**任何 AI 菜单/按钮（`0139`/`0140`/`1642-1646`/`1650` 均不落地）。

**交付判定**：侧栏出现 `AI 管理`（3 子项，全部可打开）；`系统管理` 可见项 13 → 10；契约基线与后端代码零 diff；无 404 菜单。

### 阶段二：用量分析页（D2 落地）

1. `views/ai/usage/index.vue` + `api/ai/usage/**`。
2. `AiUsageController` 权限码拆分（§4.1）+ 基线重生成（§4.2）。
3. 删 `ai-usage-modal.vue`，模型页工具栏改跳转。
4. **同批**新建 `用量分析` 菜单（`0140`）与按钮（`1650`）。
5. `SeedPermissionCoverageTests` 覆盖集合纳入 `ai:usage:list`。

**交付判定**：只持 `ai:usage:list` 的账号能看到 `/ai/usage`，访问 `/ai/model` 被拒（菜单不可见 + 接口 403）。

### 阶段三：AI 智能体页（D1 落地）

1. `views/ai/agent/**` + `api/ai/agent/**`。
2. **同批**建菜单（`0139`）与 5 个按钮（`1642-1646`）。
3. `SeedPermissionCoverageTests` 覆盖集合纳入 `ai:agent:*`（5 个）。

**交付判定**：管理员新建智能体 → 保存草稿 → 发布 → **助手页顶部智能体下拉出现该条目**（前提：其 `ModelKey` 对应模型处于启用态，见 §9-2）。

### DoD

1. 三个治理页从侧栏两次点击可达（改造前 0 次可达）。
2. `系统管理` 可见项 13 → 10。
3. AI 能力在菜单树中收敛为「AI 助手 + AI 管理」两个一级入口，无隐藏页残留。
4. 无孤儿权限码：基线 `codes` 与种子 perms 双向一致；`ai:prompt:list` 已消失。
5. 只持 `ai:usage:list` 的账号不能进入模型配置页。
6. 后端四套件（Contract / Arch / Unit / Integration 离线子集）与前端 `lint` / `typecheck` / `test:unit` 全绿。
7. 文档同步：`ai-config-remediation-plan.md` §11.2 / §12.1 的 `/system/ai-model` 与"隐藏入口"表述改为现状；`AGENTS.md` 无需变更。

## 9. 风险与已知约束

| # | 风险/约束 | 影响 | 处置 |
| --- | --- | --- | --- |
| 1 | ~~无知识库模块~~ 已交付：`Modules.AiKnowledge` 提供知识库与关系表，`Ids` 可作为草稿入参 | 知识召回可选知识库；`RerankModelKey` 仅在配置 Rerank 类型模型后生效 | 知识库按资源授权过滤；重排模型缺失/调用失败时降级为融合原顺序 |
| 2 | **已发布智能体仅在 `ModelKey` 处于启用模型列表时对助手可见**（`AiRuntimeSupport.cs:59-63` 用启用模型集合过滤 `agents`） | 管理员发布成功但助手下拉看不到，无从排查 | 发布前校验模型启用态；列表页对"模型已停用"的智能体加警示标签 |
| 3 | 运行时仅支持 `Mode = single`（`AiAgentConfigCodec.cs:56-58` 非 `single` 直接抛异常） | 页面若暴露模式切换会 100% 失败 | 模式下拉锁定 `single`，置灰并说明 |
| 4 | 版本 `ConfigJson` 只读，无"从历史版本回滚为草稿"端点 | 版本历史是审计视图，不是回滚开关 | 页面不提供回滚按钮；如需回滚另立需求（涉及新命令） |
| 5 | 自定义角色不自动补授权，角色树父目录半选 | 管理员困惑 | 发布说明写明"需勾选 AI 管理目录" |
| 6 | 图标名需在离线图标集内 | 构建失败 | 落地时先跑 `pnpm generate-offline-icons` |
| 7 | `ai:usage` 数据维度仅按 `ModelKey` 聚合，无用户/部门/会话维度，且 `sys_ai_usage` 无保留期清理作业 | 看板回答不了"谁在烧钱"，表会无限增长 | 本方案不扩维度；二期单列"用量多维聚合 + usage 保留期清理"需求 |

## 10. 明确不做

1. **不把「AI 助手」降级为 `AI 管理` 的子菜单**（D1 决策下仍不合并，理由见 §2.1-1）。
2. **不在智能体 UI 就绪前建 `/ai/agent` 菜单**（否则侧栏出现 404 项）。
3. **不新建后端智能体端点**（10 个已就绪）。
4. **不扩用量聚合维度、不新增工具调用审计表**（属独立需求，见 §9-7）。
5. **不迁移 `sys_ai_usage` 历史数据、不改表结构**。
6. **不做 URL 兼容层**（`/system/ai-model` 不保留 301/别名），依据 D3；同时确认无外部系统书签依赖。

## 11. 附：改造后对照速查

| 项 | 改造前 | 改造后 |
| --- | --- | --- |
| 一级菜单数 | 4 | 5（+`AI 管理`） |
| `系统管理` 可见项 | 13 | 10 |
| AI 隐藏菜单数 | 3 | 0 |
| AI 权限码数 | 16 | 17（+`ai:usage:list`） |
| 孤儿权限码 | `ai:agent:*` ×5、`ai:prompt:list` ×1 | 0 |
| AI 前端页面数 | 4 | 6（+智能体、+用量） |
| 用量看板形态 | 模型页弹窗 | 独立页 + 独立权限 |

## 12. 实施结果与偏差（2026-11-26）

### 12.1 已落地清单

| 层 | 文件 | 改动 |
| --- | --- | --- |
| 种子 | `backend/framework/MudAdmin.Infrastructure/Install/InstallSeedData.cs` | 新增 `AiDirId=1761400000000000005L` 一级目录；5 个子菜单（`0134`/`0138`/`0137`/`0139`/`0140`）全部可见、短 `path`、新 `component`；`AiPromptMenu` perms 修为 `ai:prompt:query`；新增按钮 `1642-1646`（智能体）、`1650`（用量） |
| 后端 | `backend/hosts/MudAdmin.Api/Controllers/Ai/AiUsageController.cs` | `RequirePermission("ai:model:list")` → `ai:usage:list`，注释改为现状口径 |
| 门禁 | `backend/tests/MudAdmin.ContractTests/Baselines/permissions.baseline.json` | 机器重生成，diff 仅 2 处（Overview 动作 + codes 新增） |
| 门禁 | `backend/tests/MudAdmin.ContractTests/SeedPermissionCoverageTests.cs` | 重写为数据驱动：5 个 AI 菜单逐项断言父目录/名称/组件/可见/按钮种子/基线收录；新增"AI 菜单不得残留系统管理目录""子项数量 5 且全可见""智能体 5 码全种""用量权限与模型权限分离" |
| 前端 | `views/system/ai-model|ai-prompt|ai-tool` → `views/ai/model|prompt|tool`（git mv） | 物理路径与 `component` 对齐 |
| 前端 | `api/system/ai-model` → `api/ai/model` | 引用同步；用量类型与接口拆出 |
| 前端 | `api/ai/agent/{index.ts,model.d.ts}`（新增） | 10 个端点封装 + 与后端 DTO 逐字段对齐的类型 |
| 前端 | `api/ai/usage/{index.ts,model.d.ts}`（新增） | `aiUsageOverview` 从模型模块迁出 |
| 前端 | `views/ai/usage/index.vue`（新增） | 独立用量页：6 张指标卡 + 按模型汇总表 + 7/30/90 天切换 |
| 前端 | `views/ai/agent/index.vue`（新增） | 列表（筛选/分页）+ 编辑配置 + 版本历史 + 发布 + 启停 |
| 前端 | `views/ai/agent/agent-draft-modal.vue`（新增） | 草稿编辑器：基础/运行/提示词/采样/知识召回/技能/编排/交互 八组字段，草稿与资产双 CAS |
| 前端 | `views/ai/agent/agent-version-modal.vue`（新增） | 版本列表 + 快照只读查看 |
| 前端 | `views/ai/model/ai-usage-modal.vue`（删除） | 双实现消除，模型页工具栏改跳 `/ai/usage`（`ai:usage:list` 门控） |
| 前端 | `views/ai/assistant/index.vue` | 引导态跳转 `/system/ai-model` → `/ai/model` |
| 前端 | `icons/iconify-offline/offline-icons.ts` | 重新生成，+2 图标（`lucide:brain-circuit`、`lucide:chart-column`；`lucide:sparkles` 本已存在） |
| 文档 | 本文件 + `ai-config-remediation-plan.md` §3.1/§11.2/§12.1/§12.2 | 隐藏入口与 `/system/ai-model` 表述改为现状 |

### 12.2 与方案的三处偏差（均已落地并记录原因）

| # | 方案原文 | 实际做法 | 原因 |
| --- | --- | --- | --- |
| 1 | 智能体列表提供"删除"（含 `versions` 一一对应校验） | **不露出删除按钮**，只提供"停用" | `HasReferencingVersionsAsync` 把 `Draft` 也算作引用（`SysAiAgentRepository.cs:87-91`），而创建即产生草稿且草稿无归档/删除端点 → 删除必然失败；不提供必然报错的操作 |
| 2 | 列表页对"模型已停用"的智能体加警示标签 | 改为**发布确认框显式提示**，且草稿编辑器的模型下拉只列启用模型 | `SysAiAgentVo` 无 `modelKey` 字段（配置在版本 `ConfigJson` 内），列表页拿不到该信息；不为此新增后端字段 |
| 3 | 发布入参 `version` 用资产版本 | 发布前先取草稿版本，传**草稿版本自身的 `Version`** | `PublishSysAiAgentCommandHandler` 对 `SysAiAgentVersion` 执行 `MarkExpectedVersion(command.Version)`（`SysAiAgentCommands.cs:191`）；资产版本在 `SaveSysAiAgentDraft` 路径使用 |

### 12.3 门禁结果

| 套件 | 结果 |
| --- | --- |
| `dotnet build MudAdmin.slnx` | 0 错误（既有 400+ 警告不变） |
| `MudAdmin.ContractTests` | **113/113** |
| `MudAdmin.ArchTests` | **79/79** |
| `MudAdmin.UnitTests` | **1081/1081** |
| `MudAdmin.IntegrationTests`（离线子集） | **224/224** |
| `vue-tsc --noEmit`（admin） | **0 错误** |
| ESLint（`src/views/ai/**`、`src/api/ai/**`） | **0 error**（5 个 `vue/first-attribute-linebreak` warning 为既有） |
| `vitest run --dom`（全量） | **79 文件 / 599 用例全过** |
| `generate-offline-icons --check` | 已同步，103 个图标 |

### 12.4 运行时冒烟（SQLite + 本地 Redis，2026-11-26）

环境：`FreeSql:Provider=sqlite`（库文件在系统 Temp，非仓库内）、`Redis:Configuration=127.0.0.1:6379`、`ASPNETCORE_ENVIRONMENT=Development`、`Auth:CaptchaEnabled=false`（仅为脚本免验证码）。安装走 `POST /install/execute`（`useCurrentConfig=true`），7 步全 `success`：**数据表 65 个实体 + QRTZ 表、菜单 231 项、权限点 203 个、角色 1/3/4 授权完整**。

| 验证项 | 结果 |
| --- | --- |
| 菜单落库（`/system/menu/list?parentId=AiDirId`） | 5 个子菜单，`visible=0`、`status=0`、`perms` 与端点一致、`component` 与新物理路径一致 |
| 超管动态路由（`/system/menu/getRouters`） | 顶层出现 `/ai`（title=AI 管理，icon=lucide:sparkles）含 5 子项；`/system` 子项 19 → 16，AI 三页已移出 |
| 前端页面渲染（vite dev + Playwright） | `/ai/model`、`/ai/prompt`、`/ai/tool`、`/ai/agent`、`/ai/usage` 五页全部正常渲染，无 404、无组件解析错误 |
| 智能体闭环 | `POST /ai/agent/draft` 新建 → `PUT /ai/agent/{id}/publish` 发布 → `GET /ai/config` 的 `agents` 由 1 变 2，`smoke-agent` v2 出现在助手端 |
| 草稿二次编辑（资产 CAS + 无草稿场景） | 发布后无草稿时 `PUT /ai/agent/draft` 自动创建 v2 草稿；配置字段（temperature/topK/maxContextChars/openScript）与中文名称均正确落库 |
| 用量权限拆分（D2） | 超管 `GET /ai/usage/overview` → 200；页面切换窗口实际请求 `200 /ai/usage/overview?days=30` |
| 权限隔离（自建「AI 运营」角色，仅 `ai:usage:list`） | `getRouters` 仅返回 `AI 管理 > 用量分析`；`/ai/usage/overview` 200，`/ai/model/list`、`/ai/agent/list`、`/ai/prompt/list`、`/ai/tool/list` 全部业务码 403；前端访问 `/ai/model` 落到 404 页（未暴露资源） |
| 内置 AI 资产补种 | 日志确认：`内置智能体 system-assistant 已补种并发布版本 1，冻结模型 smoke-chat` |

**验证期间发现并处理的两处问题**

| # | 现象 | 结论与处置 |
| --- | --- | --- |
| M1 | 编辑「已发布但没有草稿」的智能体时，草稿弹窗所有字段为空（模型/提示词都显示占位符） | **真实 UX 缺陷**，已修：`agent-draft-modal.vue` 在无 `draftVersionId` 时回退读取 `publishedVersionId` 的快照作为初始值；复测确认模型与提示词正确回填 |
| M2 | 首次启动（未安装）→ 随后执行安装，内置提示词/智能体不会落库 | **既有机制**（`ModuleSeedSyncHostedService` 在「未安装」时跳过），非本次引入；部署注意：安装完成后需重启一次 Api 才会补种内置 AI 资产，已在表内记录 |

**验证环境注意事项**

- 前端 Development 会开启请求加密（`ApiDecrypt:Enabled=true`，与前端密钥对配对）。若用脚本直连后端做明文断言，需临时 `ApiDecrypt__Enabled=false`，否则 `POST /auth/login` 会因密文体解析报 400。
- 本机 5666 端口可能被历史遗留的 `vite` 进程占用；若 `import.meta.glob` 展开结果仍是迁移前路径（`views/system/ai-*`），先确认访问的是**当前** dev server 端口，旧进程的模块图不会自动更新。
- 临时项已清理：`appsettings.Install.json`（gitignore，已删）、Playwright 巡检脚本（已删）；SQLite 库文件保留在系统 Temp 供后续复验。
