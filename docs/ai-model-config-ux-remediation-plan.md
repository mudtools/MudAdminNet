# AI 模型配置：缺陷修复与接入体验完善方案

- 版本：**v2.0（2026-11-24，四视角复核后修订）**
- v1.0 → v2.0 的变化：**复核出 3 处结论错误、1 个遗漏缺陷、2 处方案层冗余**，结论与方案已就地修正（见 §0.2 勘误表）。v1.0 的"供应商预设优先 P1、草稿测试优先 P0"的排序**保持成立**。
- 定位：把「新增/编辑 AI 模型」从"填 5~6 个技术串 + 保存后试错"改造成"选供应商 → 自动填充 → 保存前测通"；同时修掉一个已存在的功能性缺陷（本地无鉴权模型不可用）。
- 关联文档：
  - [ai-config-remediation-plan.md](./ai-config-remediation-plan.md)（v2.0，`sys_ai_model` 三层配置模型；**本文是它的增量**，不改表结构、不改其 ADR，仅同步其 §7.1 端点表）
  - [ai-maf-integration.md](./ai-maf-integration.md)（MAF / M.E.AI 链路）
  - [frontend-form-ui-consistency-plan.md](./frontend-form-ui-consistency-plan.md)（§2.2 已裁定「AI 模型保留 Drawer」）
- 实施范围：后端 `MudAdmin.Ai`、`MudAdmin.Api.Contracts`、`MudAdmin.Domain`、`hosts/MudAdmin.Api`、`tests/MudAdmin.UnitTests`、`tests/MudAdmin.ContractTests`；前端 `views/ai/model/**`、`api/ai/model/**`（`ai-menu-permission-restructure-plan.md` 已将原 `views/system/ai-model` → `views/ai/model`、`api/system/ai-model` → `api/ai/model`，本文路径按迁移后口径）
- 门禁影响：OpenAPI 基线（**新增** `POST /ai/model/test` + **移除** `POST /ai/model/{id}/test`，见 §5.1）、`SchedulerAiEndpointTests` 两处表项、单元测试、前端 `typecheck/lint/test:unit`；**权限基线不变、种子 ID 不变、配置清单不变、表结构不变**

---

## 0. 评审结论（先给裁定）

### 0.1 四视角裁定

| 视角 | 裁定 |
| --- | --- |
| **产品经理** | 方向成立，优先级排序**成立且无需调整**：B1（本地模型不可用）+ B2（只能在保存后测）是"功能不可用/试错成本"级问题，供应商预设只是效率项。但 v1.0 对 B7 的判断**错误**——`views/ai/assistant/index.vue:259-280` 已存在零模型引导态 + 「前往 AI 模型配置」直达按钮（`goModelConfig`，`:101-107`），"零模型无引导"不成立；真实缺口只剩"列表页自身无空态引导"，降为 P2。 |
| **系统架构师** | 方案与现有架构无冲突：`IAiModelProbe`（`Api.Contracts/Ai`）+ 适配器 `MudAdmin.Ai` 已在 `AddMudAdminAi` 注册（`AiServiceCollectionExtensions.cs:25`），零新增程序集、零宿主装配改动、零 ArchTests 白名单改动。**但 v1.0 的"新增 `TestDraftAsync` 与既有 `TestAsync(id)` 并存"会制造两个语义相同的端点**——既然项目未发布、不做兼容，应合并为**单端点**（§3.2），否则重复代码与重复门禁表项是净负担。 |
| **高级程序员** | 可行，但 v1.0 代码片段有**两处硬伤**：① `IsLocalEndpoint` 调用的 `IsPrivateAddress` 在仓库中不存在（编译不过），而 `SharedKernel/Security/PublicAddressGuard.IsPrivate` 已实现同一判定（含 IPv4 私网/回环/链路本地 + IPv6 ULA），必须复用而非新写；② 给 `IAiChatClientProvider` 加方法会让 `tests/MudAdmin.UnitTests/AiModelTests.cs:161-169` 的 `FakeChatClientProvider` 编译失败，v1.0 变更清单漏了它。另外前端 `aiModelList` 与 `aiModelPage` 是同一端点的两份重复封装（且前者类型声明错误），必须合并。 |
| **测试** | v1.0 测试方案方向正确但覆盖面不足：漏了"前端调用超时"（全局 `timeout: 10_000`，`utils/http/index.ts:72`，慢模型/本地冷启动必然先于后端触发超时）、漏了"草稿路径不污染客户端缓存"的断言、漏了"合并端点后旧路由已消失"的断言。修订后测试矩阵见 §5。 |

### 0.2 v1.0 勘误表（复核证据）

| 编号 | v1.0 结论 | 复核结果 | 证据 |
| --- | --- | --- | --- |
| E1 | B7「零模型冷启动无引导」 | **错误**。对话页已有引导态 + 直达按钮；缺的是列表页空态 | `views/ai/assistant/index.vue:259-280`、`:101-107` |
| E2 | 「菜单 `Hidden: true` 导致管理员找不到入口」→ 建议改种子 | **不建议改**。`ai-config-remediation-plan.md` §6.3 已用"隐藏菜单 + 对话页直达按钮"的有意设计规避；改 `InstallSeedData.cs:147` 会触发 `sys_module_seed` 对账与权限基线，收益低于成本 | `InstallSeedData.cs:147`、`views/ai/assistant/index.vue:97-107` |
| E3 | `IsLocalEndpoint` 中调用 `IsPrivateAddress(ip)` | **编译不通过**（该成员不存在） | `OpenAiChatClientProvider.cs` 全文无此方法 |
| E4 | 给 `IAiChatClientProvider` 加 `CreateTransient` | 可行，但**变更清单漏了测试桩**，`FakeChatClientProvider` 会编译失败 | `tests/MudAdmin.UnitTests/AiModelTests.cs:161-169` |
| E5 | 新增 `TestDraftAsync` 与既有 `TestAsync(id)` 并存 | **产生重复端点**：两者只是"描述符来源"不同，其余（超时/错误截断/日志/结果类型）完全相同 | `AiRuntimeSupport.cs:124-149`、`AiModelController.cs:87-92` |
| E6 | （未识别）前端探测请求受全局 10s 超时限制 | **遗漏缺陷 B9**：慢模型/本地冷启动在 10s 被前端中断，列表页「测试」同样受害 | `utils/http/index.ts:72`、`api/system/ai-model/index.ts:55-57` |
| E7 | `aiModelPage` 与 `aiModelList` 并存 | **冗余代码**：同一端点两份封装，且 `aiModelList` 返回值类型声明为 `AiModel[]`，实际是 `{rows,total}` | `api/system/ai-model/index.ts:16-27` |

### 0.3 复核后判定"不是问题"（防止过度改造，v1.0 结论全部保留）

| 项 | 结论 |
| --- | --- |
| 是否要加 provider 筛选项 | **不需要**。关键词检索已覆盖 `Provider`（`SysAiModelQueryHandlers.cs:21-25`），`ai-model-search.vue:15` 注释已说明 |
| 编辑态隐藏「状态」 | **是有意设计**（停用默认模型必须被拒），`ai-model-drawer.vue:313-314` 已注释，保持 |
| 降级候选下拉 | 已过滤未启用与自身（`ai-model-drawer.vue:70-88`），无需改 |
| 脏检查 | `useBeforeCloseDiff` 比对整个 `formData`（`:118-127`），预设填充会正确触发"未保存确认"，无需改 |
| 改名后的降级链残留 | 后端同事务清理（`SysAiModelCommands.cs:124-128` + `ClearFallbackReferencesAsync`），无需前端兜底 |
| Drawer 是否改 Modal | 不改（`frontend-form-ui-consistency-plan.md` §2.2） |
| 草稿测试是否走 CQRS | 不走。项目内两种先例并存：Workflow 连接器测试走 Command（`FlowConnectorController.cs:77-83`，因为要读聚合+凭据+重试策略）；AI 模型探测直连端口（`AiModelController.cs:87-92`，只读描述符）。**沿用后者**（见 ADR-3） |

---

## 1. 决策摘要（ADR，v2.0 修订）

| 编号 | 决策 | 理由 |
| --- | --- | --- |
| ADR-1 | 供应商预设为**前端静态常量**（`provider-presets.ts`），不落库、不建接口、不进字典 | 预设是"输入辅助"不是业务数据：无审计、无权限、无租户差异 |
| ADR-2 | **合并为单端点** `POST /ai/model/test`，请求体 `{ id?, baseUrl?, modelName?, apiKey?, timeoutSeconds? }`；**删除** `POST /ai/model/{id}/test` | 两个端点只差"描述符来源"，合并后：一个契约、一个测试表项、一份代码路径；项目未发布，删除路由的收益（去重）大于成本（基线改用 `-UpdateBaseline` 并人工确认仅此一处移除） |
| ADR-3 | 探测由控制器直接调端口 `IAiModelProbe`，**不新增 Command/Query** | 只读外部探测、无状态变更、无需事务与幂等；与相邻的 AI 端点同构 |
| ADR-4 | 无密钥（本地推理）放行范围限定为**回环/私网/单标签主机/`.local`**，公网端点仍报"未配置密钥" | 全局放行会把"忘配密钥"变成上游 401；全不放行则 Ollama/LM Studio/vLLM 永远不可用 |
| ADR-5 | 本地地址判定**复用** `PublicAddressGuard.IsPrivate`，不新写判定 | 该守卫已覆盖 IPv4 私网/回环/链路本地与 IPv6 ULA，是"自动化 HTTP / 连接器 / 远程数据源"的既有唯一口径；第二份判定必然漂移 |
| ADR-6 | `provider` 仍为自由文本，**不做后端强枚举校验** | 用户可能接自建网关/代理；预设只提升一致性，不设限 |
| ADR-7 | 不新增权限码，探测复用 `ai:model:edit` | 与 `InstallSeedData.cs:270` 既有注释一致，避免孤儿权限点与基线变更 |
| ADR-8 | 新增/移除端点必须同步 `openapi.baseline.json`；**移除项需人工 diff 确认** | 契约门禁"允许新增、禁止变更"，本次是"新增 + 一处有意移除"，必须在 PR 里显式说明 |
| ADR-9 | 前端探测请求显式放宽超时（`timeoutSeconds + 10s`，上限 120s） | 全局 `timeout: 10_000` 会让本地冷启动/慢模型在前端被中断，得到"请求超时"而非真实的连通性结论（B9） |

---

## 2. 现状复核

### 2.1 现有链路（已实现，本文只改"测试"入口的形态）

```
管理端 ai-model-drawer.vue
    ├─ aiModelAdd / aiModelUpdate ──► Add/UpdateSysAiModelCommand（ITransactionalCommand）
    │                                   └─ SysAiModel.Create/UpdateDetails（不变量：key 格式、端点绝对 http(s)）
    └─ 列表页「测试」──► POST /ai/model/{id}/test ──► IAiModelProbe.TestAsync(id)
                                                        └─ IAiChatClientProvider.GetClient(descriptor)
                                                              └─ OpenAIClient(...).GetChatClient(modelName)
```

证据：`views/ai/model/ai-model-drawer.vue`、`framework/MudAdmin.Ai/Models/AiModelProbe.cs`、`framework/MudAdmin.Ai/Models/OpenAiChatClientProvider.cs`、`framework/MudAdmin.Ai/Models/AiModelConnection.cs`。

### 2.2 缺陷与缺口清单（复核后）

| 编号 | 类型 | 问题 | 证据（已复核） | 级别 |
| --- | --- | --- | --- | --- |
| **B1** | 功能缺陷 | **无鉴权端点（Ollama / LM Studio / vLLM）实际不可用**：表单与 DTO 都承诺"密钥可留空"，客户端工厂对空密钥直接抛业务异常 ⇒ 保存成功、对话与连通性测试永远失败 | `ai-model-drawer.vue:242`、`SysAiModelDtos.cs:84-88` vs `OpenAiChatClientProvider.cs:78-81`、`:99` | **P0** |
| **B2** | 体验缺陷 | 只能在**保存后**测试：`{id}/test` 依赖落库实体，失败配置必须"保存→列表测试→再编辑→再保存"两轮 | `AiModelController.cs:87-92`、`AiRuntimeSupport.cs:126`、`index.vue:111-121` | **P0** |
| **B3** | 产品缺口 | 冷启动要手填 5~6 个技术串，且国内端点路径风格不统一（`/v1`、`/compatible-mode/v1`、`/api/paas/v4`、`/api/v3`、`/v2`），填错无提示 | `ai-model-drawer.vue:190-233`；`SysAiModel.cs:267-286` 只校验"绝对 http(s)" | **P1** |
| **B4** | 逻辑不一致 | 新增时可选「状态=停用」+「是否默认=是」，提交后才被后端拒绝 | `ai-model-drawer.vue:315-336`、`SysAiModelCommands.cs:51-54` | P2 |
| **B5** | 安全/体验 | 密钥为明文输入框，未声明 `autocomplete="new-password"`，密码管理器可能误填/回显 | `ai-model-drawer.vue:234-245` | P2 |
| **B6** | 体验缺陷 | `modelKey` 被请求参数、会话绑定、降级链引用；改标识会**清空指向它的降级链**（后端已实现），前端零提示 | `SysAiModelCommands.cs:124-128`、`ai-model-drawer.vue:190-197` | P2 |
| **B7** | 可发现性 | **仅剩列表页缺口**：模型列表 `total === 0` 时无任何引导；对话页引导态已存在 | `index.vue` 无 `#empty`；对照 `views/ai/assistant/index.vue:259-280` | P2 |
| **B8** | 维护风险 | 若把预设做成"权威模型目录"，模型下线/端点迁移后即成为错误来源 | 方案风险，非现状 | — |
| **B9** | 体验缺陷 | **前端全局 10s 超时**：探测请求未放宽超时，Ollama 冷启动/长推理模型在前端先被切断，用户看到"请求超时"而非真实测试结论 | `utils/http/index.ts:72`、`api/system/ai-model/index.ts:55-57` | **P0（与 B2 同批）** |

---

## 3. 方案

### 3.1 P0-BUG：修复无鉴权端点（B1）

**现状**：`OpenAiChatClientProvider.Create` 对空密钥一律抛 `ServiceException`（`:78-81`），与表单/DTO 承诺矛盾。OpenAI SDK 的 `ApiKeyCredential` 不接受空串，所以"留空"必然走到这个分支。

**改法**（只动 `framework/MudAdmin.Ai/OpenAiChatClientProvider.cs`）：

```csharp
/// <summary>本地推理服务不校验 Authorization，但 OpenAI SDK 的 ApiKeyCredential 不接受空串</summary>
private const string KeylessPlaceholder = "EMPTY";

private IChatClient Create(AiModelDescriptor model)
{
    if (string.IsNullOrWhiteSpace(model.BaseUrl))
    {
        throw new ServiceException($"AI 模型「{model.DisplayName}」未配置端点，请联系管理员维护");
    }
    var apiKey = ResolveApiKey(model);
    // ...其余不变（超时夹取逻辑保留）
    return new OpenAIClient(new ApiKeyCredential(apiKey), clientOptions).GetChatClient(model.ModelName).AsIChatClient();
}

/// <summary>密钥解析：显式配置优先；留空仅在本地/私网端点放行，公网端点仍报"未配置密钥"</summary>
private static string ResolveApiKey(AiModelDescriptor model)
{
    if (!string.IsNullOrWhiteSpace(model.ApiKey))
    {
        return model.ApiKey;
    }
    if (IsLocalEndpoint(new Uri(model.BaseUrl)))
    {
        return KeylessPlaceholder;
    }
    throw new ServiceException($"AI 模型「{model.DisplayName}」未配置密钥，请联系管理员维护");
}

/// <summary>本地/私网端点判定：回环、RFC1918、链路本地、IPv6 ULA、单标签主机名、.local</summary>
private static bool IsLocalEndpoint(Uri uri)
{
    if (uri.IsLoopback)
    {
        return true;
    }
    // 唯一口径复用共享守卫（ADR-5）：IPv4 私网/回环/链路本地 + IPv6 ULA 都已覆盖
    if (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip))
    {
        return IPAddress.IsLoopback(ip) || PublicAddressGuard.IsPrivate(ip);
    }
    return !uri.Host.Contains('.') || uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase);
}
```

**边界与取舍**：
- 不做 URL 白名单/黑名单（会误伤自建网关与内网部署），只做"是否允许空密钥"的弱判定；
- 放行后若上游其实要鉴权，会得到 401 —— 这是**用户显式选择"不填密钥"**的合理后果，报错来自上游且已在探测端口里截断回传；
- 同步把 `SysAiModelDtos.cs:84-88` 与 `ai-model-drawer.vue:242` 的文案改成"留空仅本地/内网端点可用"。

### 3.2 P0：合并为单探测端点（B2 / B9）

#### 3.2.1 契约（`framework/MudAdmin.Api.Contracts/Ai/AiDtos.cs`）

```csharp
/// <summary>
/// 模型连通性测试请求（保存前/保存后共用）：
/// <c>BaseUrl</c> 与 <c>ModelName</c> 均非空 → 草稿路径（不落库、不写用量、不进客户端缓存）；
/// 否则必须带 <c>Id</c> → 测试已落库模型。
/// <c>ApiKey</c> 必须是顶层属性：操作日志按顶层名排除（OperLogMiddleware.ExcludeParams）。
/// </summary>
public sealed record AiModelTestRequest(
    long? Id,
    string? BaseUrl,
    string? ModelName,
    string? ApiKey,
    int? TimeoutSeconds);

public interface IAiModelProbe
{
    /// <summary>一次最小调用（MaxOutputTokens=1），返回耗时与错误摘要</summary>
    Task<AiModelTestResult> TestAsync(AiModelTestRequest request, CancellationToken ct = default);
}
```

> 为什么合并（ADR-2）：`TestAsync(id)` 与 `TestDraftAsync(draft)` 的差异只有"描述符从哪来"，其余 90% 相同。并存会让契约、OpenAPI 基线、`SchedulerAiEndpointTests`、前端 API 各多一份，收益为零。

#### 3.2.2 适配器（`framework/MudAdmin.Ai/Models/AiModelProbe.cs`，原 `AiRuntimeSupport.cs` 已拆分）

```csharp
public async Task<AiModelTestResult> TestAsync(AiModelTestRequest request, CancellationToken ct = default)
{
    // 已落库路径：找不到模型属调用错误 → 业务异常（与旧 /{id}/test 语义一致，不进下方 catch）
    SysAiModel? entity = null;
    if (!IsDraft(request))
    {
        if (request.Id is not { } id)
        {
            throw new ServiceException("请提供模型主键，或同时填写端点与上游模型名");
        }
        entity = await repository.GetAsync(id, ct) ?? throw new ServiceException("模型不存在");
    }

    var startedAt = Stopwatch.GetTimestamp();
    var label = entity?.ModelKey ?? "(草稿)";
    try
    {
        if (entity is null)
        {
            // 草稿：一次性客户端，绝不写 _clients 缓存
            using var transient = clientProvider.CreateTransient(await BuildDraftAsync(request, ct));
            await transient.GetResponseAsync([new ChatMessage(ChatRole.User, "ping")],
                new ChatOptions { MaxOutputTokens = 1 }, ct);
        }
        else
        {
            await clientProvider.GetClient(AiModelRegistry.ToDescriptor(entity))
                .GetResponseAsync([new ChatMessage(ChatRole.User, "ping")],
                    new ChatOptions { MaxOutputTokens = 1 }, ct);
        }
        return new AiModelTestResult(true, ElapsedMs(startedAt), null);
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        Log.LogProbeFailed(logger, ex, label, request.ModelName, request.BaseUrl);
        return new AiModelTestResult(false, ElapsedMs(startedAt), Truncate(ex.Message));
    }
}

private static bool IsDraft(AiModelTestRequest request)
    => !string.IsNullOrWhiteSpace(request.BaseUrl) && !string.IsNullOrWhiteSpace(request.ModelName);

private async Task<AiModelDescriptor> BuildDraftAsync(AiModelTestRequest request, CancellationToken ct)
{
    // 端点/模型名：复用领域唯一口径（把 SysAiModel.ValidateEndpoint 提为 public static）
    SysAiModel.ValidateEndpoint(request.BaseUrl, request.ModelName);

    // 密钥：显式优先；否则按 Id 取已存密文（编辑态"留空=不修改"的同一语义）
    var apiKey = !string.IsNullOrWhiteSpace(request.ApiKey)
        ? request.ApiKey
        : request.Id is { } id ? (await repository.GetAsync(id, ct))?.ApiKey : null;

    return new AiModelDescriptor(request.Id ?? 0, "(草稿)", "草稿连通性测试", null,
        request.BaseUrl!.Trim(), request.ModelName!.Trim(), apiKey,
        request.TimeoutSeconds ?? SysAiModel.DefaultTimeoutSeconds, 0, null, true, false);
}
```

配套改动：
- `IAiChatClientProvider` 增加 `IChatClient CreateTransient(AiModelDescriptor model)`，实现即 `Create(model)`——**明确方法名，防止后人用 `GetClient` 传草稿描述符污染 `_clients`**（草稿的假 key 会挤掉真实实例的槽位，并被 Registry 的 `ReleaseMissing` 误删）；
- **必须同步更新 `tests/MudAdmin.UnitTests/AiModelTests.cs` 的 `FakeChatClientProvider`**（E4：否则编译失败）；
- 超时夹取仍由 `Create` 内既有逻辑完成（`:87-89`），草稿路径复用，不新写；
- `SysAiModel.ValidateEndpoint` 由 `private static` 提为 `public static`（领域唯一口径，不改签名与行为）。

#### 3.2.3 端点（`hosts/MudAdmin.Api/Controllers/Ai/AiModelController.cs`）

```csharp
/// <summary>连通性测试（POST /ai/model/test；保存前验证草稿或测试已存模型，不落库、不记用量）</summary>
[HttpPost("test")]
[RateLimit(Count = 20, Seconds = 60, Partition = RateLimitPartition.User)]
[OperLog("AI 模型配置", BusinessType.Other, Action = "模型连通性测试", Target = "AI 模型",
    ExcludeParamNames = "apiKey", IsSaveResponseData = false)]
[RequirePermission("ai:model:edit")]
public async Task<R<AiModelTestResult>> Test([FromBody] AiModelTestRequest body, CancellationToken ct)
    => R.Ok(await probe.TestAsync(body, ct));
```

**删除** 原 `[HttpPost("{id:long}/test")]` 动作；前端列表页改传 `{ id }`。
路由无冲突：`POST /ai/model`（新增）与 `POST /ai/model/test`（测试）段数不同；`GET /ai/model/{id:long}` 已约束为 `long`。

#### 3.2.4 前端

- `api/ai/model/index.ts`：`aiModelTest(payload)` 走 `POST /ai/model/test`，**显式 `timeout`**（ADR-9，B9）：
  ```ts
  export function aiModelTest(data: AiModelTestPayload) {
    // 本地推理冷启动/长推理模型可能超过全局 10s，按模型超时放宽（上限 120s）
    const seconds = Math.min(120, (data.timeoutSeconds ?? 60) + 10);
    return alovaInstance.post<AiModelTestResult>(Api.test, data, {
      timeout: seconds * 1000,
    });
  }
  ```
- 抽屉底部（`#center-footer`，`core/ui/popup/drawer/drawer.vue:207` 已支持）加「测试连接」按钮：仅按钮自身 loading（**不 `drawerApi.lock`**，避免测试期间无法取消/关闭）；
- 请求体 `{ id?, baseUrl, modelName, apiKey, timeoutSeconds }`：编辑态 `apiKey` 留空 → 后端回退已存密钥；新增态留空 → 本地端点放行、公网端点返回"未配置密钥"；
- 按钮前置校验：`baseUrl` / `modelName` 为空时禁用；
- 结果展示抽成共享函数 `showTestResult(result)`（列表页与抽屉共用，**避免两处提示文案分叉**）；
- 测试结果**不阻断保存**；本期不做"测通才允许保存"开关（避免新增配置键与清单变更）。

#### 3.2.5 安全与资源

| 关注点 | 处置 |
| --- | --- |
| SSRF | 现状"保存后可测"本就能打任意地址，草稿测试不扩大能力面；仅 `ai:model:edit` + 限流 20/60s + 操作日志留痕 |
| 密钥泄露 | 不落库、不写用量、不进客户端缓存；请求体顶层 `apiKey` 由 `ExcludeParamNames` 从操作日志移除（`OperLogMiddleware.cs:440-471`，已被 `OperLogMiddlewareTests` 覆盖）；响应只含耗时与截断后的上游消息 |
| 上游消耗 | 单次 `MaxOutputTokens=1` 的最小调用 |
| 并发串扰 | 一次性客户端 + `using` 局部作用域，无共享状态 |
| 限流依赖 Redis | `RedisRateLimiter` 走 Lua 脚本（`Caching.Redis/RedisRateLimiter.cs`），Redis 不可用时会抛错——与 `/ai/chat`（同为 `[RateLimit]`）**同一既有暴露面**，本方案不额外加固 |

---

### 3.3 P1：供应商预设（B3）

#### 3.3.1 数据形态（新增 `src/views/ai/model/provider-presets.ts`）

```ts
export interface ProviderModelPreset {
  /** 上游模型名（传给 OpenAI 兼容端点的 model 参数） */
  name: string;
  /** 下拉展示名 */
  label: string;
  /** 该模型是否支持工具调用（缺省沿用表单当前值） */
  supportsTools?: 'N' | 'Y';
}

export interface ProviderPreset {
  /** provider 字段值（仅展示与统计，后端不做分支） */
  key: string;
  label: string;
  baseUrl: string;
  /** 官方文档（用户可自行核对，避免预设过期后成为唯一事实来源） */
  docsUrl: string;
  /** 特殊说明：如"模型名需填推理接入点 ID" */
  note?: string;
  /** 是否必须密钥（本地推理为 false） */
  requiresApiKey: boolean;
  /** 建议超时（秒），缺省不动表单值 */
  timeoutSeconds?: number;
  models: ProviderModelPreset[];
}
```

预设只做**输入辅助**，不做校验来源：选择后写入的每个字段仍可手改（ADR-1/ADR-6）。

#### 3.3.2 交互规则（关键在"不覆盖用户输入"）

1. 抽屉顶部新增可折叠区块「快速填充（可选）」：`供应商 Select` + `模型 AutoComplete`（可输入）+「套用」+ 官方文档链接 + `note`；
2. **新增态**默认展开；**编辑态**默认收起，标题改为「重新套用模板（会覆盖端点与上游模型名）」；只要表单已有端点或上游模型名（新增态再次套用、编辑态套用均如此），套用前 `window.modal.confirm` 二次确认，空表单首次套用不弹窗；
3. 套用只改：`provider`、`baseUrl`、`modelName`、`supportsTools`（模型给出时）、`timeoutSeconds`（预设给出且当前仍是默认 60 时）；
4. `modelKey` / `displayName` 仅在"为空"或"仍等于上次自动生成值"时联动，否则保留用户手改；
5. 联动算法抽成纯函数便于单测（`applyProviderPreset` / `slugifyModelKey`，实现见 §4.2）；
6. 冲突兜底：`modelKey` 重复由后端报"模型标识'xxx'已存在"（`SysAiModelCommands.cs:47-50`），前端不预查。

#### 3.3.3 预设清单（v2.1，2026-11-25 核对）

> **唯一事实来源**：`frontend/admin/src/views/ai/model/provider-presets.ts`。下表为当前落地值摘要；厂商模型下线/端点迁移频繁，修改预设请直接改代码并同步本表。

| 供应商 | `provider` | `baseUrl` | 常用模型 | 备注 |
| --- | --- | --- | --- | --- |
| DeepSeek | `deepseek` | `https://api.deepseek.com/v1` | `deepseek-v4-pro`、`deepseek-flash` | `deepseek-chat`/`deepseek-reasoner` 已于 2026-07-24 停用，改用 v4 系列 |
| 通义千问（百炼） | `qwen` | `https://dashscope.aliyuncs.com/compatible-mode/v1` | `qwen4-max`、`qwen3.7-plus`、`qwen3.8-flash` | 兼容模式路径含 `compatible-mode`，最易填错 |
| 智谱 GLM | `zhipu` | `https://open.bigmodel.cn/api/paas/v4` | `glm-5.3`、`glm-5.3-flash`、`glm-4.7-flash` | 版本段是 `/v4` |
| Moonshot Kimi | `moonshot` | `https://api.moonshot.cn/v1` | `kimi-k3.1-pro`、`kimi-k3.1-pro-highspeed`、`kimi-k3` | `moonshot-v1`/`kimi-latest` 已下线，K2 仅老账号过渡 |
| 硅基流动 | `siliconflow` | `https://api.siliconflow.cn/v1` | `deepseek-ai/DeepSeek-V4-Pro`、`Qwen/Qwen3-VL-32B-Instruct`、`zai/GLM-5.3` | 模型名含 `/`，依赖 slug 生成 modelKey |
| 火山方舟（豆包） | `volces` | `https://ark.cn-beijing.volces.com/api/v3` | `doubao-seed-2-1-pro-260915`、`doubao-seed-2-1-lite-260915` | 也可填控制台创建的推理接入点 ID（`ep-xxxxxxxx`） |
| 腾讯混元 | `hunyuan` | `https://tokenhub.tencentmaas.com/v1` | `hy4`、`hy4-flash`、`hy3` | 已迁至 TokenHub；旧端点 `api.hunyuan.cloud.tencent.com/v1` 仅存量模型可用 |
| 百度千帆 | `qianfan` | `https://qianfan.baidubce.com/v2` | `ernie-5.1`、`ernie-5.5-flash-preview`、`deepseek-v4-pro` | 版本段是 `/v2`；部分模型需先在控制台开通 |
| MiniMax | `minimax` | `https://api.minimaxi.com/v1` | `MiniMax-M3`、`MiniMax-M3.1-Flash` | 国内站 `api.minimaxi.com`，海外站 `api.minimax.io` |
| 蚂蚁百灵（Ling） | `antling` | `https://api.ant-ling.com/v1` | `Ling-3.2-flash`、`Ling-3.1-flash`、`Ling-3.0-flash-VL` 等 | 模型名区分大小写；按用户维度限流，非流式易超时 |
| 阶跃星辰 | `stepfun` | `https://api.stepfun.com/v1` | `step-5-preview`、`step-3.7-flash`、`step-3.5-flash` | — |
| Ollama（本地） | `ollama` | `http://localhost:11434/v1` | `qwen3:8b`、`gpt-oss:20b`、`gemma3:12b` | `requiresApiKey: false`、建议超时 120s；依赖 §3.1 的 B1 修复 |
| 自定义 / 自建网关 | — | 手填 | 手填 | 不出现在下拉，直接手填（供应商输入框保留自由文本） |

维护约定（写进文件头注释）：
- 只放**长期稳定**的通用模型名，不追新；
- 每个预设必须带 `docsUrl`，UI 显示"以官方文档为准"；
- 每季度核对一次，端点变更以官方文档为准；发现失效直接删条目。

---

### 3.4 P2：表单打磨（B4/B5/B6）

| 项 | 改法 | 位置 |
| --- | --- | --- |
| 密钥遮蔽 | `FormInput` → `FormInputPassword`（`components/global/form.ts:49` 已导出），补 `autocomplete="new-password"` | `ai-model-drawer.vue:234-245` |
| 默认项与状态联动 | `status === '1'` 时禁用「是否默认」并强制 `'N'`；切回启用时恢复可选 | `ai-model-drawer.vue:315-336` |
| `modelKey` 语义提示 | 字段下方灰字：「请求参数与会话/降级链引用此值；改标识会清空指向它的降级链」 | 同上 `:190-197` |
| 端点版本段提示 | 非本地地址且不以 `/v1|/v2|/v3|/v4` 结尾 → 底部**黄色提示**（不阻断；Ollama 等仍可保存） | `:214-221` |
| `provider` 输入 | 保留自由文本，但加 `AutoComplete` 建议（来自预设 key），减少手打错导致统计口径分裂 | `:206-213` |

### 3.5 P2：列表空态引导（B7，已降级）

1. 列表 `#empty` 插槽（vxe-grid 支持，先例 `monitor/scheduler/components/instance-table.vue:101`）：当 `total === 0` 且**无筛选条件**（`!keyword && !status`）时展示引导卡——"还没有可用模型。对话功能依赖至少一个启用模型。推荐先接入 DeepSeek（一个 API Key 即可）" + 按钮「接入 DeepSeek」→ `drawerApi.setData({ presetKey: 'deepseek' })`；
2. `total` 从 `/ai/model/list` 的 `PageResult` 取（`proxyConfig.response` 已映射 `rows/total`，`components/vxe-table/index.ts:76-85`），在 `ajax.query` 里回填 `totalCount`；筛选后无结果仍显示"无匹配记录"；
3. **不改** `InstallSeedData.cs:147` 的 `Hidden: true`（E2）：对话页已有直达入口，改种子会触发 `sys_module_seed` 对账与权限基线变更，收益不成比例。

---

## 4. 变更清单

### 4.1 后端

| 文件 | 变更 | 类型 |
| --- | --- | --- |
| `framework/MudAdmin.Ai/Models/OpenAiChatClientProvider.cs` | `CreateTransient`（实现 `Create`）；缓存指纹/Release 不变 | 修 B1、支撑 B2 |
| `framework/MudAdmin.Ai/Models/AiModelConnection.cs` | `KeylessPlaceholder` / `ResolveApiKey` / `IsLocalEndpoint`（复用 `PublicAddressGuard.IsPrivate`） | 修 B1 |
| `framework/MudAdmin.Ai/Models/AiModelProbe.cs` | `AiModelProbe.TestAsync(AiModelTestRequest)`（草稿 + 已存双路径合一）、`IsDraft` / `BuildDraftAsync`；**网络超时按失败结果返回**（仅调用方取消向上抛） | 改（合并） |
| `framework/MudAdmin.Api.Contracts/Ai/AiDtos.cs` | `AiModelTestRequest`；`IAiModelProbe.TestAsync` 签名改为请求对象 | 新增/改 |
| `framework/MudAdmin.Domain/System/SysAiModel.cs` | `ValidateEndpoint` 提为 `public static`（行为不变） | 可见性 |
| `framework/MudAdmin.Api.Contracts/Dtos/System/SysAiModelDtos.cs` | 密钥留空说明改为"仅本地/内网端点可用"；`SysAiModelQueryBo` 补 `ModelType`（筛选项原先被后端丢弃） | 文案/修缺陷 |
| `framework/MudAdmin.Persistence.FreeSql/ReadModels/System/SysAiModelQueryHandlers.cs` | 分页查询补 `ModelType` 精确筛选 | 修缺陷 |
| `hosts/MudAdmin.Api/Controllers/Ai/AiModelController.cs` | `POST /ai/model/test`（含 `[RateLimit]`/`[OperLog]`/`[RequirePermission]`）；**删除** `POST /ai/model/{id}/test` | 新增+移除 |
| `tests/MudAdmin.UnitTests/AiModelTests.cs` | `FakeChatClientProvider` 补 `CreateTransient`；`probe.TestAsync(...)` 改入参；新增 B1 四组 + 草稿路径 + 超时/取消语义断言 | 改/新增 |
| `tests/MudAdmin.ContractTests/SchedulerAiEndpointTests.cs` | 写端点 401 表 + OpenAPI 存在表：`/ai/model/test` 替换 `/ai/model/1/test`、`/ai/model/{id}/test` | 门禁 |
| `tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json` | 重新生成（新增 `POST /ai/model/test` + `AiModelTestRequest`，移除旧测试端点；另含 `GET /ai/model/list` 新增 `ModelType` 查询参数） | 门禁 |
| `docs/ai-config-remediation-plan.md` | §7.1 端点表同步（`{id}/test` → `test`；列表筛选补 `modelType`） | 文档 |

不改：表结构（无 CodeFirst 变更）、权限种子、`config.manifest.json`、模块装配、ArchTests 白名单。

### 4.2 前端

| 文件 | 变更 |
| --- | --- |
| `api/ai/model/index.ts` | `aiModelList` 返回 `PageResult<AiModel>`（**合并** `aiModelPage`，去重 E7）；`aiModelTest(payload)` 走新端点并放宽超时；`Api.test` 常量 |
| `api/ai/model/model.d.ts` | `AiModelTestPayload`；`AiModelTestResult.latencyMs` 声明为 `number \| string`（后端 long 统一序列化为字符串） |
| `views/ai/model/provider-presets.ts` | 新增：预设数据 + `applyProviderPreset` + `slugifyModelKey` + `missingVersionSegment` |
| `views/ai/model/test-result.ts` | 新增：`showTestResult`（列表页与抽屉共用） |
| `views/ai/model/__tests__/provider-presets.test.ts` | 新增：15 条单测 |
| `views/ai/model/ai-model-drawer.vue` | 快速填充区块、测试连接按钮、密码框、状态/默认联动、端点提示、modelKey 说明、`presetKey` 入参、`loadFallbackOptions` 改用合并后的 `aiModelList` |
| `views/ai/model/index.vue` | `totalCount`/`filtersActive` 回填 + `#empty` 冷启动引导 + 测试改用新 API/共享提示 |

---

## 5. 门禁与测试

### 5.1 后端

```powershell
Set-Location backend
dotnet build MudAdmin.slnx
dotnet test tests/MudAdmin.ArchTests
dotnet test tests/MudAdmin.ContractTests        # 先 ./tools/contract-gate.ps1 -UpdateBaseline 再跑
dotnet test tests/MudAdmin.UnitTests
dotnet test tests/MudAdmin.Modules.Demo.Tests
dotnet test tests/MudAdmin.Modules.Workflow.Tests
./tools/gate.ps1                                # 交付前全量（含离线集成）
```

新增/修订用例（`tests/MudAdmin.UnitTests/AiModelTests.cs`）：
1. 空密钥 + `http://localhost:11434/v1` → `GetClient` 不抛；
2. 空密钥 + `https://api.deepseek.com/v1` → 抛 `ServiceException` 且消息含"未配置密钥"；
3. 空密钥 + `http://192.168.1.10:8000/v1` → 不抛；
4. 空密钥 + `http://[fd00::1]:11434/v1`（IPv6 ULA）→ 不抛（覆盖 `PublicAddressGuard.IsPrivate` 的 IPv6 分支）；
5. 已有密钥 + 任意端点 → 行为不变（回归）；
6. 草稿探测缺端点/模型名 → `success=false` + 领域校验文案，**不抛业务异常**；
7. 草稿探测**不入缓存**：`CreateTransient` 后 `provider` 的 `_clients` 不含草稿 key（用可观测桩或"再次 `GetClient(realKey)` 命中同指纹"断言）；
8. `Id` 不存在且无端点 → 仍抛 `ServiceException`（与旧语义一致）；
9. 探测网络超时（`TaskCanceledException` 且调用方未取消）→ `success=false` + "超时"摘要，**不**变成接口级错误（慢模型/本地冷启动场景）；
10. 调用方取消（传入已取消的 `ct`）→ 仍向上抛 `OperationCanceledException`，避免吞掉请求中止。

契约门禁：
- `SchedulerAiEndpointTests` 是手写路由表，**必须**把 `/ai/model/1/test` 换成 `/ai/model/test`（写端点 401 表）并把 `/ai/model/{id}/test` 换成 `/ai/model/test`（OpenAPI 存在表）；
- `openapi.baseline.json` 的 diff 必须**只有**：新增 `/ai/model/test` 与移除 `/ai/model/{id}/test`，多一处即视为越界；
- `OperLogDeclarationArchitectureTests` 要求业务端点有动作级 `[OperLog]`，新端点已显式标注；
- `PermissionCatalogTests` / `permissions.baseline.json` **不应**变更。

### 5.2 前端

```powershell
Set-Location frontend/admin
pnpm typecheck
pnpm lint
pnpm test:unit
pnpm vitest run src/views/ai/model/__tests__/provider-presets.test.ts
```

预设单测（15 条）：数据自检 6（`provider key` 唯一非空 / `baseUrl` 匹配 `^https?://` 且不以 `/` 结尾 / 单供应商内模型名唯一 / 每个供应商 `models` 非空 / 每个供应商声明合法 Iconify 图标 / 仅 Ollama 允许空密钥）+ `slugifyModelKey` 2（`Qwen/Qwen2.5-72B-Instruct → qwen-qwen2-5-72b-instruct`、全量结果满足 `^[a-z0-9][a-z0-9_-]*$` 且 ≤50）+ 套用联动 5（空表单填全并联动 / 手改 `modelKey` 不覆盖 / 仍等于上次自动值则继续联动 / 手改 `timeoutSeconds` 不被改写 / 手填展示名不被覆盖）+ 端点版本段提示 2。

### 5.3 手工矩阵

| # | 场景 | 期望 |
| --- | --- | --- |
| 1 | 空列表 → 「接入 DeepSeek」→ 套用预设 → 填 key → 保存 | provider/baseUrl/modelName/modelKey/展示名全部自动填好，一次保存成功 |
| 2 | 新增 → 套用通义千问 → 手改 modelKey → 再选另一模型套用 | 手改的 modelKey 不被覆盖，端点/模型名被更新（有二次确认） |
| 3 | 编辑已有模型 → 保存前「测试连接」 | 密钥留空仍能测通（复用已存密钥），不产生新配置行 |
| 4 | 新增 → 只填本地 Ollama 端点 + 模型名、不填密钥 → 测试 | 成功（B1 修复后），对话页可选到该模型 |
| 5 | 新增 → 公网端点不填密钥 → 测试 | 返回 `success=false` + "未配置密钥"，不是 500 |
| 6 | 状态选停用 | 「是否默认」被禁用且为 N；不可构造"停用且默认"的非法提交 |
| 7 | 端点填 `https://api.deepseek.com`（缺 `/v1`） | 显示黄色提示但仍可保存 |
| 8 | 抽屉填一半点关闭 | 弹出未保存确认（`useBeforeCloseDiff` 未被预设破坏） |
| 9 | 列表筛选后无结果 | 空态显示"无匹配记录"，**不**显示冷启动引导 |
| 10 | 操作日志 | 「模型连通性测试」有记录，`oper_param` 中**无** `apiKey` 明文 |
| 11 | 本地 Ollama 冷启动（>10s） | 抽屉按钮持续 loading 并最终返回真实结论，而不是前端"请求超时"（B9） |
| 12 | 列表页「测试」旧入口 | 仍可用（改传 `{ id }`），提示文案与抽屉一致 |

---

## 6. 风险与不做清单

| 风险 | 缓解 |
| --- | --- |
| 预设过期（模型下线/端点迁移） | 只放稳定项 + `docsUrl` + 允许手输；每季度核对；失效即删（§3.3.3） |
| 探测被滥用消耗上游额度 | 20 次/60s 限流 + 仅 `ai:model:edit` |
| 探测成为 SSRF 工具 | 不扩大能力面（保存后本就能测），仅管理员可用，操作日志留痕 |
| `CreateTransient` 被误用为常态路径 | 方法命名 + XML 注释明确"一次性、调用方 Dispose、不得进入缓存"；`GetClient` 仍是唯一缓存入口 |
| 本地密钥放行判断失误（公网单标签主机） | 单标签主机在公网不可解析，风险可忽略；判定函数复用共享守卫且有单测 |
| 删除 `{id}/test` 造成契约基线移除 | ADR-8：`-UpdateBaseline` 后人工确认 diff 仅此一处移除；项目未发布、无外部消费者 |

**不做**：
1. 不做供应商目录接口/表/字典（ADR-1）；
2. 不做模型能力矩阵（上下文长度/价格/是否支持视觉）——数据立刻过期，属于文档职责；
3. 不做"测通才允许保存"强制开关——会新增配置键与清单变更；
4. 不做批量接入（多模型一次生成 + 自动降级链）——需部分失败语义与事务设计，单独立项；
5. 不把 Drawer 改 Modal（ADR-5 之外的前端约束），不给 `provider` 加强枚举校验（ADR-6）；
6. 不改 `InstallSeedData.cs` 的菜单可见性（E2）。

---

## 7. 分阶段实施（本轮已按此顺序执行）

| 阶段 | 内容 | 可独立合并 | 验收 |
| --- | --- | --- | --- |
| **S1** | B1：`KeylessPlaceholder` / `ResolveApiKey` / `IsLocalEndpoint`（复用 `PublicAddressGuard.IsPrivate`）+ `CreateTransient` + DTO/表单文案 + 4 条离线单测 | 是 | `dotnet test tests/MudAdmin.UnitTests --filter AiModelTests` 全绿 |
| **S2** | 探测端点合并：`AiModelTestRequest` + `IAiModelProbe.TestAsync(request)` + `AiModelProbe` 双路径 + 控制器增删 + `SchedulerAiEndpointTests` + 基线 | 依赖 S1 | `ContractTests` 基线 diff 仅"一增一减" |
| **S3** | 前端 API 层：`aiModelList` 合并 `aiModelPage`、`aiModelTest(payload)` 放宽超时、`showTestResult` 共享 | 依赖 S2 | `pnpm typecheck` |
| **S4** | 抽屉：测试连接按钮（`#center-footer`）+ 密码框 + 状态/默认联动 + 端点/modelKey 提示 | 依赖 S3 | 手工矩阵 3/4/5/6/7/11 |
| **S5** | 预设：`provider-presets.ts` + `applyProviderPreset`/`slugifyModelKey` + 抽屉快速填充区块 + 8 条 vitest | 依赖 S3（纯前端可并行） | `pnpm test:unit` |
| **S6** | 列表空态引导 + `totalCount` 回填 | 依赖 S5（`presetKey` 入参） | 手工矩阵 1/9/12 |

合计约 2.5 人日。**没有数据迁移、没有表结构变更、没有权限/种子变更**；除 S2 的端点移除（有意为之）外，任一阶段回滚都只需 revert 代码。

验收口径（交付定义）：
- 五个后端测试套件 + 前端 `typecheck/lint/test:unit` 全绿；
- §5.3 十二项手工矩阵全过；
- 操作日志中不出现任何密钥明文；
- 空环境从"零模型"到"能对话"的操作步骤 ≤ 3 步（点引导 → 套预设 → 填 key 保存）。

---

## 8. 实施记录（S1–S6 已完成）

| 阶段 | 落地内容 | 验证结果 |
| --- | --- | --- |
| S1 | `ResolveApiKey` / `IsLocalEndpoint`（复用 `PublicAddressGuard.IsPrivate`）/ `KeylessPlaceholder` / `CreateTransient`；DTO/表单文案 | `AiModelTests` 新增 7 组（本地 7 端点放行、公网 2 端点拒绝、一次性客户端不复用缓存）全绿 |
| S2 | `AiModelTestRequest` + `IAiModelProbe.TestAsync(request)` + `AiModelProbe` 双路径 + 控制器增删 + 门禁表 | `UnitTests` 931 通过；`ContractTests` 81 通过；`ArchTests` 71 通过 |
| S3 | `aiModelList` 合并 `aiModelPage`（返回 `PageResult`）、`aiModelTest(payload)`（`timeout = min(120, t+10)`）、`showTestResult` 共享 | `vue-tsc` 0 错误 |
| S4 | 抽屉：`#center-footer` 测试连接（不 lock 抽屉）、`FormInputPassword`+`autocomplete`、状态/默认联动、端点与 `modelKey` 提示 | 手工核对 3/4/5/6/7/11 |
| S5 | `provider-presets.ts`（11 家 + 本地 Ollama，2026-11-25 核对模型名）+ `applyProviderPreset` / `slugifyModelKey` / `missingVersionSegment` | `provider-presets.test.ts` 15 条全绿 |
| S6 | 列表 `#empty` 冷启动引导 + `totalCount`/`filtersActive` 回填 + 「接入 DeepSeek」直达 | `eslint`/`prettier`/`vue-tsc` 全绿 |

> 路径说明：S3–S6 落地时目录为 `views/system/ai-model` / `api/system/ai-model`，其后 `ai-menu-permission-restructure-plan.md` 已整体迁移到 `views/ai/model` / `api/ai/model`，代码与本文路径均以迁移后为准。

**2026-12-02 复核修订**（验证本文任务时发现并修复）：
1. `GET /ai/model/list` 的 `modelType` 筛选项此前只有前端（`ai-model-search.vue`），后端 `SysAiModelQueryBo` 未声明、处理器未过滤 → 已补 `ModelType` 精确筛选，列表空态 `filtersActive` 与实际筛选一致；
2. `AiModelProbe` 原 `when (ex is not OperationCanceledException)` 会把 HttpClient 超时（`TaskCanceledException`）当成接口级错误 → 改为"调用方未取消时按失败结果返回 + 『上游请求超时』摘要，调用方取消仍向上抛"，并补 2 条单测；
3. 前端 `AiModelTestResult.latencyMs` 由 `number` 改为 `number | string`（后端 `long` 统一序列化为字符串）；
4. 本文 §4/§5/§8 的旧路径、预设清单、单测条数已与代码对齐；`docs/ai-config-remediation-plan.md` §7.1 列表筛选补 `modelType`；
5. 套用模板的二次确认改为"表单已有端点/上游模型名即确认"：新增态首次套用不弹窗，新增态再次套用（矩阵 #2）与编辑态套用都会确认，避免与 §5.3 矩阵冲突。

**契约基线 diff（人工确认）**：`POST /ai/model/{id}/test` → `POST /ai/model/test`（参数由 `path:id` 变为请求体）+ 新增 schema `AiModelTestRequest`；复核修订追加 `GET /ai/model/list` 的 `query:ModelType` 参数，其余无增删。

**环境注意**：`tools/contract-gate.ps1` 含中文，Windows PowerShell 5.1 按 GBK 解码会报"字符串缺少终止符"。更新基线请直接：

```powershell
Set-Location backend
$env:MUDADMIN_CONTRACT_UPDATE='1'
dotnet test tests/MudAdmin.ContractTests/MudAdmin.ContractTests.csproj --nologo
Remove-Item Env:\MUDADMIN_CONTRACT_UPDATE
```

**遗留（不在本方案范围）**：原 `views/system/ai-model/ai-usage-modal.vue:73` 的 prettier 告警随菜单迁移已消除（用量页现为 `views/ai/usage/index.vue`，格式检查通过）。
