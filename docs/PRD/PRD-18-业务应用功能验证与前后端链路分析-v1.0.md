# 业务应用功能验证与前后端链路分析报告

| 项目     | 内容                                                                 |
| -------- | -------------------------------------------------------------------- |
| 文档版本 | v1.0                                                                 |
| 分析日期 | 2026-12-08                                                           |
| 分析角色 | 产品经理 / 系统架构师                                                |
| 分析范围 | 管理端业务应用治理、业务端“我的应用”目录、发布态入口与路由权限链路   |
| 结论     | **主链路可用，但存在 3 个 P0 级链路缺陷、3 个 P1 级一致性缺陷及若干 P2 级体验/契约问题，建议修复后再交付。** |

---

## 一、验证对象与方法

### 1.1 验证对象

| 层次     | 关键文件                                                                                                             |
| -------- | -------------------------------------------------------------------------------------------------------------------- |
| 管理端页面 | `frontend/admin/src/views/system/business-app/index.vue`、`app-modal.vue`、`menus-modal.vue`、`scope-editor.vue`、`business-app-search.vue`、`data.ts`、`user-options.ts` |
| 管理端 API | `frontend/admin/src/api/system/business-app/index.ts`、`model.d.ts`                                                   |
| 业务端消费 | `frontend/home/src/views/dashboard/index.vue`、`frontend/home/src/router/guard.ts`、`frontend/home/src/router/biz-menu-to-routes.ts` |
| 后端接口 | `backend/hosts/MudAdmin.Api/Controllers/System/SysBusinessAppController.cs`                                           |
| 应用层   | `backend/framework/MudAdmin.Application/System/SysBusinessAppCommands.cs`、`SysBusinessAppQueries.cs`、`SysBusinessAppEntryResolver.cs`、`SysBusinessAppValidators.cs` |
| 领域层   | `backend/framework/MudAdmin.Domain/System/SysBusinessApp.cs`、`SysMenu.cs`                                            |
| 持久化   | `backend/framework/MudAdmin.Persistence.FreeSql/Persistence/Repositories/SysBusinessAppRepository.cs`、`ReadModels/System/SysBusinessAppQueryHandlers.cs`、`SysMenuReader.cs`、`Directories/EntryAccessReader.cs` |
| 测试     | `backend/tests/MudAdmin.UnitTests/FrontendSplit/SysBusinessAppPublishVisibilityTests.cs`、`frontend/admin/src/api/__tests__/business-app.test.ts` |

### 1.2 验证方法

1. **静态链路走查**：按“管理端操作 → API 请求 → Controller → MediatR Command/Query → Domain → Repository → 返回 → 业务端消费”逐段核对。
2. **契约核对**：比对前端 API 拼接的 URL、HTTP 方法与后端 Controller 路由、OpenAPI 基线。
3. **状态机核对**：核对 `draft / published / offline` 三种状态在各操作下的可达性与不变量。
4. **权限核对**：核对页面按钮权限码、Controller `RequirePermission`、业务端 `ClientAccess` 与 `/my` 端点。
5. **已有测试验证**：
   - 后端 `SysBusinessAppPublishVisibilityTests`：net10.0 / net11.0 各 10 个用例全部通过。
   - 前端 `business-app.test.ts`：1 个用例通过。
   - 说明：现有测试覆盖的是“正常发布/可见/下架”主路径，未覆盖下述高风险分支。

---

## 二、功能梳理

### 2.1 角色与使用场景

| 角色             | 场景                                                                                       |
| ---------------- | ------------------------------------------------------------------------------------------ |
| 平台管理员/业务管理员 | 在管理端维护业务应用：建档、设置可见范围、挂载业务菜单、发布/下架、删除空草稿。               |
| 业务用户（PC）     | 登录业务工作台，在“我的应用”卡片中看到已发布且命中可见范围的应用，点击进入其首个有效菜单入口。 |
| 业务用户（APP）    | 通过 `/system/business-app/my` 仅获取带 `mobile=true` 入口的应用。                         |
| 菜单管理员         | 在系统菜单页维护业务域菜单、业务应用归属、移动入口标记与停用状态。                         |

### 2.2 功能清单

| 功能         | 管理端入口             | 后端接口                                       | 业务规则摘要                                                       |
| ------------ | ---------------------- | ---------------------------------------------- | ------------------------------------------------------------------ |
| 分页查询     | 列表页搜索             | `GET /system/business-app`                     | 支持 code/name/status/keyword；需 `system:business-app:list`。      |
| 查看详情     | 编辑弹窗打开           | `GET /system/business-app/{id}`                | 返回可见范围与关联菜单；需 `system:business-app:query`。            |
| 新增草稿     | 新增按钮               | `POST /system/business-app`                    | 编码永久唯一；可暂不配置可见范围；负责人必填。                     |
| 修改应用     | 编辑按钮               | `PUT /system/business-app/{id}`                | 编码不可改；可见范围整批替换；版本 CAS。                           |
| 配置菜单     | “配置菜单”             | `PUT /system/business-app/{id}/menus`          | 传完整目标集合；仅业务域 M/C；被其他应用占用则拒绝；旧菜单自动解绑。 |
| 发布         | 发布按钮               | `POST /system/business-app/{id}/publish`       | 至少一个正常可用业务菜单 + 完整目录链 + 至少一个可见范围；版本 CAS。 |
| 下架         | 下架按钮               | `POST /system/business-app/{id}/offline`       | 仅已发布可下架；下架后立即从目录、路由、深链移除。                 |
| 删除单条     | 行内删除               | `DELETE /system/business-app/{id}`             | 仅 `draft` 且无关联菜单。                                          |
| 批量删除     | 工具栏删除             | 前端请求 `DELETE /system/business-app/{ids}`   | 前端按逗号拼接 ID；后端仅接受单个 long。**链路不一致**。            |
| 我的应用     | 业务工作台首页         | `GET /system/business-app/my`                  | 已发布 + 可见范围命中 + 角色菜单交集 + 至少一个完整入口。           |
| 应用入口跳转 | 首页应用卡片           | 无独立接口，使用 `/my` 返回的 `entry.path`     | 前端 `router.resolve` 校验后跳转。                                 |

### 2.3 状态机

```text
             发布（需有效菜单 + 可见范围）
   draft ───────────────────────────────▶ published
     │                                      │   ▲
     │ 删除（仅空草稿）                      │   │ 重新发布
     ▼                                      ▼   │
  [已删除]                                offline
                                            │
                                            └── 无法直接删除（仅草稿可删）
```

> 结论：状态机本身自洽，但“发布态必须始终拥有至少一个有效入口与可见范围”这一不变量只在发布瞬间校验，后续可被菜单侧操作破坏（见 P1-1）。

---

## 三、前后端链路核对结果

| 操作             | 前端实现                                                        | 后端实现                                                     | 核对结论 |
| ---------------- | --------------------------------------------------------------- | ------------------------------------------------------------ | -------- |
| 列表             | `GET /system/business-app`，参数 name/status/pageNum/pageSize    | `GetSysBusinessAppPageQuery` + `SysBusinessAppBo` 绑定        | ✅ 一致   |
| 详情             | `GET /system/business-app/{id}`                                 | `GetSysBusinessAppQuery`                                     | ✅ 一致   |
| 新增             | `POST /system/business-app`                                     | `AddSysBusinessAppCommand`                                   | ✅ 一致   |
| 修改             | `PUT /system/business-app/{id}`                                 | `UpdateSysBusinessAppCommand`                                | ✅ 一致   |
| 菜单配置         | `PUT /system/business-app/{id}/menus`                           | `UpdateSysBusinessAppMenusCommand`                           | ✅ 方法/路径一致，但归属不变量不完整（P0-2） |
| 发布             | `POST /system/business-app/{id}/publish`                        | `PublishSysBusinessAppCommand`                               | ✅ 一致   |
| 下架             | `POST /system/business-app/{id}/offline`                        | `OfflineSysBusinessAppCommand`                               | ✅ 一致   |
| 单条删除         | `DELETE /system/business-app/{ids}`（数组单元素）                | `[HttpDelete("{id:long}")]`                                  | ✅ 单元素可匹配 |
| 批量删除         | `DELETE /system/business-app/1,2`                               | `[HttpDelete("{id:long}")]`                                  | ❌ **路由不匹配（P0-1）** |
| 我的应用         | `GET /system/business-app/my`                                   | `GetMySysBusinessAppsQuery`                                  | ✅ 一致   |
| 我的应用入口路由 | 前端 `router.resolve(entry.path)`                               | 后端 `SysBusinessAppEntryResolver` 生成完整路径              | ⚠️ 常规一致，跨应用父目录场景断裂（P0-2） |
| 页面按钮权限     | add/remove/edit/publish                                         | 同名 `RequirePermission`                                     | ✅ 一致   |
| 详情权限耦合     | 编辑按钮仅要求 `edit`，打开弹窗调用详情需 `query`                | 详情要求 `query`                                             | ⚠️ 权限组合缺口（P2-3） |

---

## 四、缺陷与风险清单

### P0-1 批量删除链路断裂：前端逗号 ID 与后端单 ID 路由不匹配

**严重级别：P0（功能不可用）**

**证据**

- 前端删除 API 将 `IDS` 数组直接插入路径：
  - `frontend/admin/src/api/system/business-app/index.ts:87-89`
    ```ts
    export function businessAppRemove(ids: IDS) {
      return runtime.http.deleteWithMsg<void>(`${Api.root}/${ids}`);
    }
    ```
  - `IDS = (number | string)[]`（`frontend/admin/src/api/common.d.ts:8`），模板字符串会得到 `1,2`。
- 前端批量删除按钮只在未选中时禁用，未限制状态/菜单数：
  - `frontend/admin/src/views/system/business-app/index.vue:167-182`
  - 同文件 `318-320` 仅对“单行删除”做了 `status !== 'draft' || menuIds > 0` 的禁用。
- 后端只声明单 ID 路由：
  - `backend/hosts/MudAdmin.Api/Controllers/System/SysBusinessAppController.cs:96-104`
    ```csharp
    [HttpDelete("{id:long}")]
    public async Task<R<object?>> Remove(long id, CancellationToken ct)
    ```
- OpenAPI 基线也只登记 `DELETE /system/business-app/{id}`：
  - `backend/tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json:330-338`

**复现步骤**

1. 打开“系统管理 → 业务应用”。
2. 勾选 2 个及以上应用行。
3. 点击工具栏“删除”，确认。
4. 请求实际发往 `/system/business-app/1,2`，无法匹配 `{id:long}`，返回 404/405，删除失败。

**影响**

- 批量删除功能完全不可用；用户只能逐条删除。
- 批量删除未按后端规则预筛“仅草稿且无菜单”，会向后台提交必然失败的请求，错误信息与用户预期不一致。
- 单行删除仍可用，因此问题具有隐蔽性，测试未覆盖。

**建议方案（二选一，推荐后端批量契约）**

- **方案 A（推荐，契约统一）**：后端新增 `DELETE /system/business-app/{ids}`，使用 `IdListUtils.ParseLongIds`，在同一事务内逐条执行删除规则；任一应用不满足“草稿且无菜单”则整体失败并返回明确名称。同步更新 OpenAPI 基线、权限基线。
- **方案 B（最小改动）**：前端批量删除改为 `for...of` 顺序调用单条删除，并在开始前过滤不可删除行；失败即停止并提示已成功/失败数量。缺点是部分成功语义需额外处理。
- 无论哪种方案，批量按钮都应按“选中行是否全部为可删除草稿”动态禁用，并补充前端 API 单测（断言 URL 与后端契约一致）。

---

### P0-2 跨应用父目录可被“绕过占用”挂载，导致发布成功但入口不可达

**严重级别：P0（核心业务闭环断裂）**

**证据**

1. 菜单选择弹窗只判断“节点自身”是否被其他应用占用，未判断祖先目录：
   - `frontend/admin/src/views/system/business-app/menus-modal.vue:76-79`
     ```ts
     disableCheckbox:
       menu.businessAppId != null &&
       String(menu.businessAppId) !== String(appId.value),
     ```
   - 同文件 `127-136` 的勾选过滤只排除自身被占用的节点。
2. 后端替换菜单时也只校验每个目标菜单自身的 `BusinessAppId`：
   - `backend/framework/MudAdmin.Application/System/SysBusinessAppCommands.cs:116-130`
3. 发布校验只判断“入口 C 菜单自身归属目标应用”，不要求祖先目录归属同一应用：
   - `backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/System/SysMenuReader.cs:64-73`
     ```csharp
     return SysBusinessAppEntryResolver.Resolve(menus)
         .Any(entry => byId[entry.MenuId].BusinessAppId == businessAppId);
     ```
4. `/my` 生成入口路径时使用“所有正常业务域目录”拼完整路径，不校验目录归属：
   - `backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/System/SysBusinessAppQueryHandlers.cs:99-112`
5. 业务端动态路由按“每个菜单自身的 `BusinessAppId` 是否可见”过滤；父目录归属其他应用且当前用户不可见时，父目录被剔除：
   - `backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/System/SysMenuQueryHandlers.cs:229-235`
   - 建树只从 `ParentId == 0` 开始：同文件 `263-272`
6. 首页直接按 `/my` 返回的路径跳转：
   - `frontend/home/src/views/dashboard/index.vue:145-155`

**可复现场景**

1. 应用 A 拥有目录“业务门户”（`businessAppId = A`），其下有一个未归属的 C 菜单“合同管理”。
2. 在应用 B 的“配置菜单”弹窗中，目录“业务门户”显示为“已归属其他应用”并被禁用，但其子菜单“合同管理”仍可选。
3. 勾选“合同管理”并保存 → 后端仅校验该 C 菜单自身 `BusinessAppId` 为空，允许归属 B。
4. 发布应用 B → 发布校验通过（C 菜单自身属于 B，目录链正常）。
5. 用户只有应用 B 的可见范围与角色授权，没有应用 A 的权限。
6. `/my` 返回入口路径 `/portal/contract`；但 `getRouters` 已把“业务门户”目录按应用 A 过滤掉，“合同管理”因父节点不存在无法成为根路由。
7. 首页点击应用 B → `router.resolve('/portal/contract')` 命中 `FallbackNotFound`，提示“入口不可用”。

**根因**

- “业务应用对菜单树的所有权”被建模为**节点级字段**，但实际需要的是**祖先链级不变量**。
- 菜单配置、发布校验、路由过滤三处对目录归属的口径不一致：
  - 配置：只校验叶子自身；
  - 发布：只校验叶子自身；
  - 路由：按每个节点自身应用可见性过滤。
- 因此存在“发布校验认为有效、运行时路由认为不可用”的断层。

**影响**

- 用户看到应用卡片但无法进入，且管理端显示“已发布”，无法从状态上感知异常。
- 同一目录可能同时出现在多个应用的菜单树中，归属语义混乱。
- 移动端同样继承该问题。

**建议方案（推荐“独占层级”口径）**

1. **后端菜单配置**：
   - `UpdateSysBusinessAppMenusCommandHandler` 对每个目标菜单向上遍历父链，要求所有祖先目录要么已归属目标应用，要么包含在本次目标集合中；发现其他应用占用则拒绝并给出具体菜单名。
   - 或者在目标集合缺少祖先目录时，按明确规则将祖先目录纳入本次归属（需产品确认，不建议隐式抢占）。
2. **发布校验**：
   - `HasValidBusinessAppEntryAsync` 不仅校验入口自身，还要求其完整父链目录均归属同一应用。
3. **前端菜单树**：
   - 若节点自身或任一祖先被其他应用占用，则整棵子树禁用，而不是仅禁用该节点。
4. **回归测试**：
   - 新增“叶子挂到其他应用目录下必须被拒绝”的命令测试；
   - 新增“发布后 `/my` 入口路径必须能在 `getRouters` 结果中解析”的端到端测试；
   - 若产品确实希望目录可共享，则应反向调整：路由过滤不应把“仅作路径前缀”的目录按应用过滤，并在模型中显式表达共享目录。**两种口径必须二选一，当前实现是混合口径。**

---

### P0-3 有菜单的草稿无法通过 UI 清空菜单，导致无法删除

**严重级别：P0（删除闭环不可达）**

**证据**

- 删除条件要求“无关联菜单”：`frontend/admin/src/views/system/business-app/index.vue:318-320`
  ```vue
  :disabled="row.status !== 'draft' || (row.menuIds?.length ?? 0) > 0"
  ```
- 菜单弹窗在未勾选任何菜单时直接阻止保存：
  - `frontend/admin/src/views/system/business-app/menus-modal.vue:142-145`
    ```ts
    if (checkedKeys.value.length === 0) {
      window.message.warning(t('pages.system.businessApp.selectMenuRequired'));
      return;
    }
    ```
- 后端实际允许保存空菜单集合并解除旧归属：
  - `backend/framework/MudAdmin.Application/System/SysBusinessAppCommands.cs:110-111`（`MenuIds` 可为空）
  - 同文件 `133-145`（旧归属中不在目标集合的菜单逐个 `AssignToBusinessApp(null)`）
- 菜单管理中的“业务应用”字段是只读的，无法从菜单侧手动解绑：
  - `frontend/admin/src/views/system/menu/menu-drawer.vue:383-394`

**复现步骤**

1. 新建应用并为其配置任意一个菜单，保持草稿状态。
2. 尝试删除该应用 → 行内删除按钮因 `menuIds > 0` 被禁用。
3. 打开“配置菜单”，取消全部勾选 → 确认被前端拦截，提示“请至少选择一个业务菜单”。
4. 无法将菜单数降为 0，也就永远无法满足删除条件。

**影响**

- “仅空草稿可删除”的删除能力在 UI 上对“曾经配置过菜单的草稿”完全不可达。
- 用户只能留下废弃草稿，或通过菜单管理做破坏性删除（可能影响其他应用），数据治理成本高。
- 与后端领域规则不一致：后端允许空集合，前端却阻止。

**建议方案**

- 移除“至少选择一个菜单”这一硬性拦截，允许保存空集合；仅在“已发布应用”清空时给出强提示或要求先下架。
- 或在菜单弹窗增加“解除全部菜单归属”动作，并在应用列表删除前提供“解除并删除”引导。
- 后端发布校验已经保证“无菜单无法发布”，因此清空操作本身应在草稿态被允许。
- 补充 UI 测试：草稿配置 1 个菜单 → 清空保存 → 删除成功。

---

### P1-1 已发布应用的完整性可被菜单侧写破坏，状态仍显示“已发布”

**严重级别：P1（状态与事实不一致）**

**证据与场景**

1. **级联删除菜单**不检查业务应用归属，且会连带删除角色授权：
   - `backend/framework/MudAdmin.Application/System/SysMenuCommands.cs:274-293`
   - 管理端菜单页在开启“级联删除”后，删除一个目录会把其下所有子菜单一并删除：`frontend/admin/src/views/system/menu/index.vue:348-356`
2. **单菜单删除**只检查子菜单与角色分配，不检查业务应用归属：
   - `backend/framework/MudAdmin.Application/System/SysMenuCommands.cs:258-270`
3. **菜单停用/改域/改父级**没有“所属应用已发布”保护：
   - `backend/framework/MudAdmin.Application/System/SysMenuCommands.cs:213-235`
4. **应用菜单替换**后端允许空集合，可清空已发布应用的全部菜单：
   - `backend/framework/MudAdmin.Application/System/SysBusinessAppCommands.cs:110-111,133-145`
5. 发布态只在发布瞬间校验：
   - `backend/framework/MudAdmin.Domain/System/SysBusinessApp.cs:97-118`

**后果**

- 已发布应用的唯一 C 型入口被停用/删除后：
  - `/system/business-app/my` 返回空；
  - 管理端列表仍显示“已发布”，发布按钮隐藏，只剩“下架”；
  - 用户侧应用消失，但管理员无法从状态判断原因。
- 若目录被级联删除，残留的“已发布”应用成为不可恢复的空壳（除非重建菜单再发布）。

**建议方案**

- 建立统一“业务应用菜单完整性守卫”，被以下路径调用：
  - 业务应用菜单替换；
  - 菜单新增/修改/删除/级联删除；
  - 菜单状态、域、父级、移动标记变更。
- 对已发布应用：禁止会破坏“至少一个完整有效入口”的修改，要求先下架；或在操作后自动/提示下架并记录审计。
- 增加管理端“发布态健康检查”标记（入口失效、范围失效），并提供一键修复/下架。
- 补充测试：发布 → 停用入口菜单 → `/my` 为空且健康检查报告异常；级联删除必须被拒绝。

---

### P1-2 可见范围只校验数量，不校验目标实体有效性

**严重级别：P1（可发布出“无人可见”的应用）**

**证据**

- 范围归一化只校验类型与 `ScopeId > 0`，不校验角色/部门/用户是否存在或启用：
  - `backend/framework/MudAdmin.Domain/System/SysBusinessApp.cs:205-233`
- 发布只校验 `_scopes.Count == 0`：
  - 同文件 `112-115`
- 可见性判定要求角色状态正常、部门链、用户匹配：
  - `backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/System/SysBusinessAppQueryHandlers.cs:200-227`

**影响**

- 通过 API 或脏数据构造的角色/部门/用户范围可以在发布时通过，但运行时无人命中。
- 范围目标后续被停用/删除时，应用仍显示“已发布”，但实际不可见。
- 负责人 `OwnerUserId` 同样只校验 `> 0`，不校验用户存在（`SysBusinessApp.cs:49-52,66-73`）。

**建议方案**

- 发布前校验每个范围目标真实存在且可用（角色启用、部门存在、用户启用）；建议新增 `ISysBusinessAppScopeValidator` 端口，避免 Application 直接依赖 Persistence。
- 对失效范围提供管理端告警与清理入口。
- 负责人建议在新增/修改时校验用户存在（前端远程选择已限制，但后端仍需兜底）。

---

### P1-3 批量删除前未按可删除规则筛选，交互语义与后端不一致

**严重级别：P1（与 P0-1 同源，修复时一并处理）**

**证据**

- 批量删除按钮只在 `checkedRows.length === 0` 时禁用：`frontend/admin/src/views/system/business-app/index.vue:246`
- 同文件 `167-182` 直接取全部勾选行删除，不判断 `status/menuIds`。
- 提示文案却写明“仅未发布且无关联菜单的草稿允许删除”：`frontend/packages/foundation/src/i18n/langs/zh-CN/pages/system/businessApp.json:29`

**建议**

- 批量按钮启用条件改为“选中行全部满足可删除规则”，并在提示中列出不可删除项。
- 与 P0-1 的接口修复一起交付，避免出现“前端允许提交、后端必然拒绝”的组合。

---

## 五、P2 级问题与体验/契约待完善项

| 编号  | 问题                                                                                                                | 证据                                                                                                       | 建议                                                                                     |
| ----- | ------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------- |
| P2-1  | 菜单树只加载正常状态菜单，停用父目录缺失时其子菜单会被提升为根节点并可勾选；保存成功但发布失败且错误不指名菜单。         | `menus-modal.vue:55-68,90-98`；`SysBusinessAppCommands.cs:116-130` 未校验目标菜单 `Status`                  | 后端拒绝非正常菜单归属；前端将正常节点的停用祖先作为“不可勾选的路径节点”展示，或排除孤儿节点。 |
| P2-2  | `/my` 只返回“有入口”的应用，前端首页却保留了 `canEnter=false`/“无菜单”分支，属于不可达 UI；统计卡片“我的应用数”口径也需统一。 | `SysBusinessAppQueryHandlers.cs:107-128`；`dashboard/index.vue:419-433`；测试 `SysBusinessAppPublishVisibilityTests.cs:183-184` | 产品明确口径：要么返回“可见但无入口”的应用并置 `canEnter=false`，要么删除前端死分支并调整统计说明。 |
| P2-3  | 编辑按钮只要求 `edit`，但打开弹窗调用详情接口要求 `query`；仅授予 `edit` 的角色会打开失败。                          | `index.vue:284-295`；Controller `SysBusinessAppController.cs:37-43`                                          | 详情接口允许 `query` 或 `edit`，或前端编辑按钮同时检查 `query`；在角色授权页说明依赖关系。 |
| P2-4  | 删除命令不带版本号，缺少乐观锁；新增编码唯一性依赖“先查后插”，并发时可能抛出数据库唯一约束异常。                    | `DeleteSysBusinessAppCommand(long Id)`；`SysBusinessAppCommands.cs:42-44,51-53`                              | 删除增加版本 CAS；新增捕获唯一约束并返回友好错误。                                       |
| P2-5  | 负责人名称、范围用户选项按 ID 回填时单次最多 100 人，超出部分显示原始 `#id`。                                        | `index.vue:80-84`；`user-options.ts:46-50`                                                                  | 提高上限或分批加载；对无法解析的 ID 给出占位提示。                                       |
| P2-6  | 搜索仅提供“名称/状态”，后端实际支持 `code` 与 `keyword`；管理端 `myBusinessApps` API 除测试外无消费方。               | `business-app-search.vue:15-23`；`SysBusinessAppQueries.cs:8-13`；管理端 API `index.ts:27-30`                | 增加编码/关键字搜索；删除未使用 API 或在后续“应用市场”场景中显式启用。                    |
| P2-7  | 菜单配置弹窗没有“未保存变更”关闭确认；`statusMeta` 保留后端不存在的 `online` 别名。                                    | `menus-modal.vue` 无 `useBeforeCloseDiff`；`index.vue:195-200`                                              | 复用 `useBeforeCloseDiff`；移除无效状态别名。                                             |
| P2-8  | 已下架应用按现有规则永久不可删除（前后端一致），缺少归档/清理策略。                                                    | `SysBusinessApp.cs:136-146`；前端删除禁用条件 `318-320`                                                       | 产品确认生命周期：允许“已下架且无引用”删除、提供归档状态，或明确永久保留并写入文档。       |
| P2-9  | `/my` 入口模型不携带菜单 `QueryParam`，首页直接按 `entry.path` 跳转，带默认查询参数的业务入口可能丢失上下文。          | 后端 `SysBusinessAppEntryResolver` 无 query；前端 `BusinessAppEntry` 无 query；`dashboard/index.vue:145-155`   | 待产品确认是否存在“入口必须带参”的场景；如有，扩展 `EntryVo` 与路由跳转。                 |

---

## 六、链路完整性总评

| 链路                         | 结论                                                                                     |
| ---------------------------- | ---------------------------------------------------------------------------------------- |
| 新增/编辑应用 + 可见范围      | ✅ 完整；前后端字段、版本 CAS、长度校验基本一致。                                          |
| 菜单配置（单节点归属）        | ⚠️ 基本可用；跨应用祖先链不变量缺失（P0-2），停用菜单/孤儿节点处理不完整（P2-1）。         |
| 发布/下架状态迁移             | ✅ 状态迁移与版本 CAS 完整；❌ 发布后的持续完整性无保障（P1-1、P1-2）。                    |
| 我的应用目录（PC/APP）        | ✅ 正常场景可用；⚠️ 跨应用父目录场景会返回不可达入口（P0-2）。                             |
| 动态路由与深链权限            | ✅ 服务端按业务应用可见性实时过滤；⚠️ 与 `/my` 入口生成口径存在不一致（P0-2）。             |
| 单条删除                     | ✅ 前后端规则一致，可用。                                                                 |
| 批量删除                     | ❌ 路由契约不一致，不可用（P0-1）；❌ 未按规则筛选（P1-3）。                               |
| 草稿清空菜单 → 删除           | ❌ UI 阻断，删除闭环不可达（P0-3）。                                                      |
| 权限控制                     | ✅ 主要操作权限码齐全；⚠️ 详情 `query` 与编辑 `edit` 存在组合缺口（P2-3）。                 |

**总体判断：功能骨架完整、正常发布主路径可运行，但“菜单树所有权”“批量删除”“草稿清理”三处存在确定性缺陷，且发布态不变量缺少持续保障。当前版本不建议直接交付，应先完成 P0 修复并补齐 P1 一致性保护。**

---

## 七、修复优先级与实施建议

### 7.1 第一阶段（P0，必须修复）

1. **统一删除契约（P0-1 / P1-3）**
   - 决策并实现批量删除接口或前端逐条删除；
   - 批量选择仅允许满足规则的行；
   - 更新 OpenAPI 基线、权限基线；
   - 增加前端 API URL 契约测试 + 后端批量删除测试。
2. **建立“祖先链归属”不变量（P0-2）**
   - 在菜单配置命令、发布校验、菜单树 UI 三处统一规则；
   - 增加“跨应用父目录”负向测试与“`/my` 入口可在 `getRouters` 中解析”的集成测试。
3. **允许草稿清空菜单（P0-3）**
   - 移除零菜单硬拦截，发布态仅做提示/要求先下架；
   - 增加“配置菜单 → 清空 → 删除草稿”回归用例。

### 7.2 第二阶段（P1，交付前一并完成）

1. 为已发布应用增加菜单写操作保护（新增/修改/删除/级联删除/启停用/改父级/改域）。  
2. 发布前校验可见范围目标与负责人有效性；失效范围提供健康检查。  
3. 批量删除与单条删除共用同一领域规则，避免语义分叉。

### 7.3 第三阶段（P2，排期优化）

- 菜单树展示祖先上下文、孤儿节点处理；
- `/my` 与首页“无入口”口径统一；
- 权限组合、版本 CAS、用户选项分页、搜索能力、未保存提示、生命周期归档等体验完善。

### 7.4 测试与门禁补充建议

| 类型       | 建议新增用例                                                                                                   |
| ---------- | -------------------------------------------------------------------------------------------------------------- |
| 后端单元   | 批量删除（合法/非法混合）、跨应用祖先链拒绝、发布校验父链归属、已发布应用菜单删除保护、范围目标失效、空菜单草稿保存。 |
| 后端集成   | 发布 → `/my` 入口路径 → `getRouters` 路由可解析；下架 → 路由消失；菜单停用 → 发布态健康检查。                     |
| 前端单元   | `businessAppRemove` URL 与后端契约一致；批量按钮禁用逻辑；菜单清空保存；权限组合。                                |
| 契约测试   | 将前端 API URL/Method 纳入契约校验，避免仅后端 OpenAPI 基线自证。                                              |
| 手工 E2E   | 两个应用共享“父目录/子菜单”的攻防场景；APP 端 `mobile` 入口；深链直接访问已下架应用菜单。                        |

---

## 八、验收清单

- [ ] 勾选 2 个以上可删除草稿，批量删除成功；包含已发布/有菜单行时按钮禁用并给出原因。
- [ ] 应用 A 的目录下存在未归属 C 菜单时，应用 B 无法选择该 C 菜单；若强行提交，后端明确拒绝并指出父目录归属。
- [ ] 正常发布的应用，`/my.entry.path` 一定能在业务端动态路由中解析成功。
- [ ] 草稿应用配置 1 个菜单后，可通过菜单弹窗清空并成功删除。
- [ ] 已发布应用的入口菜单被停用或级联删除时，操作被拒绝，或应用自动转为下架并产生可观测告警。
- [ ] 仅授予 `system:business-app:edit` 的角色可以正常打开编辑弹窗，或授权页明确要求同时授予 `query`。
- [ ] 发布时角色/部门/用户范围目标失效会得到明确错误，不会产生“无人可见的已发布应用”。
- [ ] 现有后端 `SysBusinessAppPublishVisibilityTests`、前端 `business-app.test.ts` 与全量门禁保持全绿。

---

## 九、证据索引

| 主题                 | 文件与行号                                                                                                   |
| -------------------- | ------------------------------------------------------------------------------------------------------------ |
| 前端批量删除 URL     | `frontend/admin/src/api/system/business-app/index.ts:87-89`；`frontend/admin/src/api/common.d.ts:8`           |
| 前端批量删除交互     | `frontend/admin/src/views/system/business-app/index.vue:167-182,246,318-320`                                   |
| 后端单 ID 删除路由   | `backend/hosts/MudAdmin.Api/Controllers/System/SysBusinessAppController.cs:96-104`                           |
| OpenAPI 删除基线     | `backend/tests/MudAdmin.ContractTests/Baselines/openapi.baseline.json:330-338`                                |
| 菜单弹窗零菜单拦截   | `frontend/admin/src/views/system/business-app/menus-modal.vue:142-145`                                        |
| 菜单弹窗仅禁用当前节点 | `frontend/admin/src/views/system/business-app/menus-modal.vue:76-79,127-136`                                |
| 菜单树孤儿提升       | `frontend/admin/src/views/system/business-app/menus-modal.vue:55-68,90-98`                                    |
| 后端菜单归属校验     | `backend/framework/MudAdmin.Application/System/SysBusinessAppCommands.cs:110-154`                             |
| 发布入口校验         | `backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/System/SysMenuReader.cs:64-73`                    |
| 发布领域校验         | `backend/framework/MudAdmin.Domain/System/SysBusinessApp.cs:97-118`                                           |
| 可见性解析           | `backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/System/SysBusinessAppQueryHandlers.cs:200-227`    |
| 我的应用入口生成     | `backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/System/SysBusinessAppQueryHandlers.cs:99-112`     |
| 动态路由应用过滤     | `backend/framework/MudAdmin.Persistence.FreeSql/ReadModels/System/SysMenuQueryHandlers.cs:229-235,263-272`    |
| 首页入口跳转         | `frontend/home/src/views/dashboard/index.vue:145-155`                                                         |
| 菜单级联删除         | `backend/framework/MudAdmin.Application/System/SysMenuCommands.cs:258-293`；`frontend/admin/src/views/system/menu/index.vue:348-356` |
| 菜单状态修改         | `backend/framework/MudAdmin.Application/System/SysMenuCommands.cs:213-235`                                     |
| 删除规则             | `backend/framework/MudAdmin.Domain/System/SysBusinessApp.cs:135-146`                                          |
| 删除接口             | `backend/hosts/MudAdmin.Api/Controllers/System/SysBusinessAppController.cs:96-104`                            |
| 范围归一化           | `backend/framework/MudAdmin.Domain/System/SysBusinessApp.cs:205-233`                                            |
| 负责人校验           | `backend/framework/MudAdmin.Domain/System/SysBusinessApp.cs:45-52,66-73`                                       |
| 菜单归属字段只读     | `frontend/admin/src/views/system/menu/menu-drawer.vue:383-394`                                                 |
| 权限码               | 前端 `index.vue:236-319`；后端 `SysBusinessAppController.cs:32-99`；种子 `InstallSeedData.cs:401-405`           |
| 现有测试             | `backend/tests/MudAdmin.UnitTests/FrontendSplit/SysBusinessAppPublishVisibilityTests.cs`；`frontend/admin/src/api/__tests__/business-app.test.ts` |

---

## 十、结论

业务应用功能已经具备完整的产品骨架：**应用建档 → 可见范围 → 菜单挂载 → 发布 → 业务端“我的应用” → 动态路由进入**，正常路径可跑通，权限与状态迁移设计也基本合理。

但本次验证确认了 3 个会直接阻断业务闭环的 P0 缺陷：

1. 批量删除前后端契约不一致；
2. 跨应用父目录导致“发布成功但入口不可达”；
3. 草稿有菜单时 UI 无法清空，删除闭环不可达。

同时，发布态不变量只在发布瞬间校验，后续可被菜单删除、停用、改父级等操作破坏，属于架构级一致性问题。建议按本文第七节的阶段顺序修复，并将“祖先链归属”“发布态完整性”“批量删除契约”“草稿清空”纳入自动化门禁，再进入交付验收。