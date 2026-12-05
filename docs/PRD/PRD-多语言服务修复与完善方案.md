# PRD：多语言服务缺陷修复与能力完善方案

| 项目 | 内容 |
| --- | --- |
| 文档编号 | PRD-I18N-001 |
| 文档状态 | 评审通过 · 实施中 |
| 适用版本 | MudAdmin.Net（.NET 10 + Vue 3 三端） |
| 关联基线 | `docs/需求说明-01-系统基础设施.md` §FR-2 配置治理、§FR-3.4 请求管道 |
| 参考项目 | `D:\Repose\RuoYi\RuoYi-Vue-Plus`（Java 原版，仅后端；其前端在独立仓库） |
| 评审角色 | 产品经理、系统架构师、前端负责人、后端负责人、测试负责人 |

---

## 0. 评审结论（四视角）

> 结论：**问题真实、根因判断基本准确**，但原方案存在 4 处事实/成本偏差，已在本文正文直接修订。项目未发布，历史数据与过渡方案一律不做（不保留 A/B 双写、不做存量库刷库脚本）。

### 0.1 产品经理视角

| 检查项 | 结论 | 说明 |
| --- | --- | --- |
| 问题真实性 | 成立 | 根因是“标题值本身是中文 + 菜单组件未调用 `$t`”，而非翻译运行时不可用 |
| 方案必要性 | 必要 | 国际化是海外交付门槛；菜单/表头/字典是用户第一眼可见区域 |
| 业务逻辑完整性 | 补 3 条 | ①自定义菜单必须保持中文且不泄漏 key；②后端种子新增键后，运行期同步要能自动补齐；③菜单管理页必须能维护键且列表展示翻译名 |
| 是否最优解 | 修订后成立 | 原方案把“键”下放到 `MenuRecordRaw` 并逐页写响应式重建，成本偏高；修订为入口归一化 + 集中翻译（见 §0.2/§0.3） |
| 事实修正 | — | `title: '中文'` 实测 **395 处 / 80 文件**（原写 265 处 / 60+ 文件）；`pages.json` 现状描述准确 |

### 0.2 系统架构师视角

1. **闭环缺口被低估**：`shell/use-tabbar.ts`、`shell/widgets/breadcrumb.vue`、`admin/bootstrap.ts` **已经**调用 `$t(meta.title)`。真正的缺口只有两处：标题值是中文；`@mud/ui` 的菜单组件（`sub-menu.vue` / `normal-menu.vue`）直接渲染 `menu.name`。
2. **不需要给 `MenuRecordRaw` 新增 `i18nKey`**：在 admin 路由装配边界（`backMenuToVbenMenu`）把 `meta.title` 归一化为 `i18nKey || title`（键优先、中文兜底），下游所有已有 `$t` 出口零改动即可生效；同时避免“同一语义在 stores/组件/路由里各存一份”。
3. **数据链路**：`sys_menu.i18n_key` → `SysMenuVo/RouterMetaVo.I18nKey` → admin `backMenuToVbenMenu` 归一化 → `RouteMeta.title` → 侧边栏/面包屑/页签/浏览器标题/全局搜索统一 `$t`。自定义菜单 `i18n_key` 为空 → `title` 仍是中文 → `$t('中文')` 原样返回，不泄漏 key。
4. **语言协商**：前端统一 BCP-47；后端新增自定义 `RequestCultureProvider`，按 `Content-Language` → `Accept-Language` → `?lang=` → 默认语言解析，并对 `_` 做归一化。保留 `Content-Language` 只为对齐 Java 源端行为，不否定标准 `Accept-Language`。
5. **资源包 baseName**：`ResourceManager("i18n.messages", ...)` 与 .NET SDK 的清单名（`RootNamespace.目录.文件名`）永远不匹配，必须改为真实清单名并确保 `.resx` 以 `EmbeddedResource` 打包。
6. **兼容性**：新增可空列由 CodeFirst 自动同步；后端 DTO 只新增可选字段；契约基线允许新增、禁止变更。

### 0.3 高级程序员视角（重复与冗余）

| 发现 | 处理 |
| --- | --- |
| 菜单管理页 tooltip 建议“menuName 写 `menu.system.user`”，且列表用 `$t(row.menuName)`，与新列语义冲突 | 统一为 **`menu_name` 永远存中文展示名，`i18n_key` 单独存键**；菜单管理页新增“国际化键”输入并展示翻译名 |
| 原方案要求 60+ 页面各自写 `watch(locale)` 重建列定义 | 收敛到 `withDefaultVxeGridOptions` 与共享 `SearchForm`：页面只把中文字面量换成键，翻译与 locale 监听只实现一次 |
| `MenuRecordRaw.i18nKey` 与 `RouteMeta.title` 重复 | 删除前者，只保留归一化后的 `RouteMeta.title` |
| `MessageUtils` 无资源、无调用，属于空转能力 | 本方案落地资源包与参数重载，并在异常/校验出口接入；不保留“永远返回 key”的假能力 |

### 0.4 质量保障视角

原方案的测试方向正确，但缺少落点。修订后的可落地自动化：

- 前端：`zh-CN`/`en-US` 键集合一致性（递归比对）、菜单/字典键抽查、语言头格式；列标题与搜索标签切换暂以手工回归为主（组件测试随阶段 2 补）。
- 后端：`Content-Language`/`Accept-Language`/下划线归一化用例、`MessageUtils` 中英双语与占位符用例；`sys_menu.i18n_key` 种子同步由安装写入逻辑覆盖。
- 契约：菜单 DTO 新增字段后重写 OpenAPI 基线（只允许新增）。
- “中文硬编码扫描”若一次性全量开启，会在存量 395 处未迁移时直接红。修订为**按模块白名单推进**：模块迁移清零后从白名单移除，最终白名单为空并转强制门禁。

### 0.5 评审后确定的关键决策

1. 菜单国际化采用 **新增 `i18n_key` 列**（不是复用 `menu_name` 存 key）。
2. 本期只做“用户级语言偏好”（localStorage），不做服务端 `sys_user.lang` 跨设备同步。
3. 字典本期做 **前端词条覆盖 + 数据库中文兜底**；后端字典多语留到 P2，且不在本期建表。
4. 服务端消息先落地资源包与协商链路，业务异常按“错误域分批”迁移，新增代码禁止中文直写。
5. 业务端（home）与移动端（app）保持现状，本期不跟随发布；但共享层（列/搜索/字典）改造后它们自动受益。
6. 首次进入不跟随浏览器语言，默认 `zh-CN`（与现网一致，降低回归面）。

---

## 1. 背景与问题定义

### 1.1 现象

管理端顶部切换到 **English** 后：

- 侧边栏菜单仍是中文（系统管理、用户管理、部门管理…）；
- 表格表头仍是中文（序号、部门名称、类别编码、创建时间、排序、状态、操作）；
- 搜索区出现中英混排：`Keyword / Search / Reset` 为英文，而“部门状态”等字段标签仍为中文；
- 字典标签“正常/停用”不切换；
- 部分静态页面标题停留在上一次语言（如顶部出现英文 Dashboard 与中文菜单并存）。

### 1.2 影响

| 影响对象 | 影响 |
| --- | --- |
| 英文用户 / 海外交付 | 无法获得可用的英文界面，达不到国际化交付门槛 |
| 实施与运维 | 菜单、表头、错误消息中英混杂，培训与排障成本高 |
| 二次开发 | 缺少统一词条规范与门禁，新增页面继续硬编码中文，债务持续扩大 |
| 产品一致性 | 同为“共享组件”的 Search/Reset 已国际化，页面级文案却没有，体验割裂 |

### 1.3 原始 Java 项目基线审查

审查范围：`D:\Repose\RuoYi\RuoYi-Vue-Plus`（仓库只含后端，前端为独立工程，不在本次审查范围）。

| 能力 | Java 原版实现 | 实际覆盖与局限 |
| --- | --- | --- |
| 语言协商 | `I18nLocaleResolver` 读取请求头 `content-language`，`_` 替换为 `-` 后 `Locale.forLanguageTag`，缺省回退 `Locale.getDefault()`（`ruoyi-common-web/.../core/I18nLocaleResolver.java`） | 只认 `content-language`，不读 `Accept-Language`；语言状态不落库，依赖请求头 |
| 服务端消息资源 | `spring.messages.basename=i18n/messages`（`ruoyi-admin/src/main/resources/application.yml`），提供 `messages.properties`（中文默认）、`messages_zh_CN.properties`、`messages_en_US.properties` | 覆盖登录、验证码、权限、限流、重复提交、上传、短信/邮箱验证码等**服务端消息**，不覆盖业务数据与 UI 文案 |
| 消息读取工具 | `MessageUtils.message(code, args)` → `MessageSource` + `LocaleContextHolder.getLocale()`，未命中返回 code（`ruoyi-common-core/.../MessageUtils.java`） | 仅服务端使用；未命中静默返回 key |
| 参数校验国际化 | `ValidatorConfig` 把 `MessageSource` 注入 `LocalValidatorFactoryBean`，注解 `@NotBlank(message="{not.null}")` 支持资源键（`ruoyi-common-core/.../ValidatorConfig.java`） | 仅覆盖 Bean Validation 注解消息 |
| 业务异常国际化 | `BaseException.getMessage()` 按 `code + args` 调 `MessageUtils`（`ruoyi-common-core/.../BaseException.java`） | 仅实现了 code 机制的异常；大量业务分支仍直接写中文 |
| 响应字段翻译 | `@Translation(type, mapper, other)` + `TranslationType` 实现 + `TranslationJsonFieldProcessor` 三阶段（collect → prepare → process）批量回填（`ruoyi-common-translation`） | 只做 **ID → 显示名**：字典值转标签、用户 ID 转账号/昵称、部门 ID 转名称、OSS ID 转 URL；**没有 locale 维度** |
| 字典标签 | `DictTypeTranslationImpl` 调 `dictService.getDictLabel(type, value)`，返回 `sys_dict_data.dict_label`（单语字段） | 字典标签不随语言切换 |
| 菜单数据 | `script/sql/ry_vue.sql` 中 `sys_menu` 种子全部为中文（如“系统管理”“用户管理”） | 后端没有任何菜单国际化字段或翻译链路 |
| 前端 UI 文案 | 不在本仓库 | 无法从 Java 仓库直接得出前端覆盖度；当前 .NET 前端沿用了同类 vue-i18n 方案 |

**审查结论**：

1. Java 原版的“多语言”本质是 **服务端消息国际化 + 响应字段显示名翻译**，并没有解决菜单、表格表头、字典标签、页面静态文案的国际化。
2. 当前 .NET 重写忠实移植了这套骨架（`RequestLocalization`、`TranslationResultFilter`、`TranslationProvider`、`MessageUtils`），但：
   - **资源包缺失**：`MessageUtils` 指向 `i18n.messages`，仓库内没有任何 `.resx`，服务端消息实际未生效；
   - **语言标签格式不匹配**：前端发送 `zh_CN` / `en_US`（下划线），ASP.NET 默认按 BCP-47（`zh-CN`）解析，英文消息大概率回退到默认中文；
   - **前端只移植了壳层 i18n**，菜单与页面文案没有接入；
   - 因此“Java 原版能解决多语言”是一个误判，本次必须补齐原版未覆盖的部分。
3. **事实补正（评审新增）**：壳层页签、面包屑、浏览器标题**已经**调用 `$t(meta.title)`，`SearchForm` 的 Search/Reset/关键词也已接入；真正未接入的是“标题值与标签值本身是中文”以及 `@mud/ui` 菜单组件。修复面因此比原描述更聚焦。

---

## 2. 产品目标与范围

### 2.1 产品目标

| 编号 | 目标 | 衡量口径 |
| --- | --- | --- |
| G1 | 切换语言后，内置页面可见文案全部切换 | 英文模式下内置页面中文残留 = 0（用户录入业务数据除外） |
| G2 | 菜单、面包屑、页签、浏览器标题、全局搜索使用同一套翻译结果 | 五处标题一致率 100% |
| G3 | 表格表头、搜索标签、表单字段、按钮、空态、提示语全部可翻译 | 词条覆盖率 100%，缺词条 = 0 |
| G4 | 字典标签（状态、类型、性别等）随语言切换 | 内置字典覆盖 100% |
| G5 | 服务端错误/校验/认证消息按请求语言返回 | 中英文黄金报文用例通过 |
| G6 | 切换语言不刷新页面、不重复请求业务接口 | 切换耗时主观无感；网络面板无业务请求 |
| G7 | 新增页面无法再引入中文硬编码 | CI/本地门禁拦截 |

### 2.2 非目标（本期不做）

- 不翻译用户录入的业务数据：部门名称、用户姓名、流程标题、公告正文、文档内容、AI 生成内容等。
- 不做租户级/组织级语言策略（本期为“用户级语言偏好”）。
- 不做第三方内容（外部链接、iframe、第三方系统）的翻译。
- 不改变现有业务接口语义与权限模型。
- 不引入机器翻译；英文词条由产品/研发维护。

### 2.3 成功指标

- 英文模式下页面级中文残留：内置页面 **0**；用户数据允许中文。
- `zh-CN` / `en-US` 语言包键集合差异：**0**。
- 服务端消息资源覆盖率（登录/认证/校验/权限/上传/限流）：**100%**。
- 新增中文硬编码门禁：**0 容忍**。
- 语言切换相关线上缺陷：发布后 **0 P0/P1**。

---

## 3. 用户与核心场景

| 角色 | 场景 | 诉求 |
| --- | --- | --- |
| 系统管理员 | 首次安装后切换英文，检查菜单与系统管理页面 | 菜单、表头、按钮、状态全部英文 |
| 海外业务用户 | 使用业务工作台（home）与移动端 | 待办、文档、消息、个人中心英文 |
| 接口调用方 | 用 `Accept-Language: en-US` 调 API | 错误消息、校验消息为英文 |
| 二次开发者 | 新增模块页面 | 有明确词条规范与检查脚本，不靠人肉 review |
| 实施人员 | 存量库升级 | 不丢菜单、不破坏用户自定义菜单，英文自动生效 |

### 3.1 关键用户故事

- **US-01**：作为管理员，我切换语言后，侧边栏、面包屑、页签、浏览器标题同时切换，无需刷新。
- **US-02**：作为管理员，我打开任意内置列表页，表头、搜索标签、按钮、状态标签均为当前语言。
- **US-03**：作为管理员，我新建自定义菜单并填写中文名称，切英文时该菜单保持中文（允许），不会显示异常 key。
- **US-04**：作为接口调用方，我用 `Accept-Language: en-US` 触发校验失败，返回英文错误消息。
- **US-05**：作为开发者，我新增页面时若写死中文，`pnpm test:unit` 直接失败并指出文件与行号。

---

## 4. 需求清单

> 优先级：P0 = 本期必须修复（阻断国际化交付）；P1 = 本期完善；P2 = 后续增强。

### EPIC-1 菜单与导航国际化（P0）

| 需求 | 说明 | 验收 |
| --- | --- | --- |
| FR-1.1 菜单国际化键 | 菜单数据支持国际化键；内置菜单种子声明键；用户自定义菜单可不填 | 内置菜单切英文后全部英文；自定义中文菜单原样显示 |
| FR-1.2 统一渲染出口 | 侧边栏、面包屑、页签、浏览器标题、全局搜索统一使用同一翻译函数 | 五处标题一致 |
| FR-1.3 缺省兜底 | 无键/缺词条时回退中文名称，不显示 `menu.xxx` | 英文模式下无 key 泄漏 |
| FR-1.4 存量迁移 | 内置菜单通过启动种子同步自动补齐键，不要求手工刷库 | 升级后无需人工干预 |
| FR-1.5 菜单管理可维护 | 菜单新增/编辑支持填写国际化键，并在列表中展示翻译后的名称 | 管理页可维护、可搜索中文名 |

**方案决策（架构师建议）**：

| 方案 | 做法 | 存量迁移 | 搜索/导出 | 结论 |
| --- | --- | --- | --- | --- |
| A. 复用 `menu_name` 存 key | 种子直接写 `menu.system.user` | 种子同步自动改名 | 中文模糊搜索失效；直接读库/导出看到 key | 仅作为“禁止改表”时的应急方案 |
| **B. 新增 `i18n_key` 列（推荐）** | `menu_name` 保留中文展示名，`i18n_key` 存语义键 | 种子同步按 ID 补齐键 | 搜索、导出、报表均不受影响 | **采用** |
| C. 中文当 key 的前端字典 | 以 `系统管理` 作为 key 做英文映射 | 无需迁移 | 词条重复、易冲突 | 不采用 |

### EPIC-2 页面静态文案国际化（P0/P1）

| 需求 | 说明 | 验收 |
| --- | --- | --- |
| FR-2.1 列定义国际化 | `data.ts(x)` 中的表头改为 `pages.<module>.<page>.*` 词条，列定义改为工厂函数 | 切换语言表头即时更新 |
| FR-2.2 搜索/表单国际化 | `SearchField[]`、表单 label、placeholder、校验提示接入词条 | 无中文残留 |
| FR-2.3 按钮/弹窗/提示国际化 | 新增、编辑、删除、确认框、成功/失败提示统一词条 | 无中文残留 |
| FR-2.4 响应式重建 | 列定义/搜索项在语言变化时重建，不依赖模块加载时求值 | 切换语言无需刷新 |
| FR-2.5 迁移范围 | 管理端全部内置页面；业务端（home）与移动端（app）按 P2 补齐 | 见 §7 验收矩阵 |

**范围盘点（审查数据）**：

- 管理端 `views/**` 中 `title: '中文'` 实测 **395 处、分布于 80 个文件**（原写 265 处 / 60+ 文件；评审按当前代码重新统计）。
- `pages.json` 当前只有 `pages.common.*` 与 `pages.workflow.startScope/category.*`；`system/ai/document/monitor/tool` 无页面词条。
- 共享 `SearchForm`、`SearchButtonGroup` 已接入 `$t`，因此出现中英混排。

### EPIC-3 字典与枚举标签国际化（P1）

| 需求 | 说明 | 验收 |
| --- | --- | --- |
| FR-3.1 前端字典覆盖 | `DictTag`、`renderDict`、下拉选项按 `dict.<type>.<value>` 覆盖标签，缺失回退数据库标签 | 状态列切英文 |
| FR-3.2 字典缓存按语言 | 字典数据缓存键加入语言维度（P2 后端多语时） | 切换语言不串数据 |
| FR-3.3 后端字典多语（P2） | 字典数据支持多语标签，`DictTranslationProvider` 按 `CurrentUICulture` 返回 | 接口与导出也英文 |

**方案决策**：

- 短期（P1）：**前端词条覆盖 + 数据库中文兜底**。不改 `sys_dict_data`，不破坏字典管理页、导出、第三方消费。
- 长期（P2，若接口/导出/邮件也要求多语）：新增 `sys_dict_data_i18n`（`dict_type + dict_value + locale + label`）或 `dict_label_i18n` JSON 列；`IDictService` 增加语言参数；缓存键加入语言；写入时按语言失效。

### EPIC-4 服务端消息国际化（P1）

| 需求 | 说明 | 验收 |
| --- | --- | --- |
| FR-4.1 资源包落地 | 新增 `i18n/messages` 资源（`zh-CN` 默认 + `en-US`），`MessageUtils` 真正可读 | 单测 `Message("user.password.not.match")` 返回双语 |
| FR-4.2 参数化消息 | `MessageUtils.Message(code, args)` 支持 `string.Format` 占位符 | `{0}` 正确替换 |
| FR-4.3 语言来源 | `CurrentUICulture` 而非 `CurrentCulture`；请求本地化中间件生效 | `Accept-Language: en-US` 返回英文 |
| FR-4.4 语言标签标准化 | 前端发送 BCP-47（`zh-CN`/`en-US`）；后端兼容 `_` 与 `content-language` | 下划线与连字符都能识别 |
| FR-4.5 校验消息 | FluentValidation 自定义消息按词条解析 | 中英文校验消息正确 |
| FR-4.6 业务异常迁移 | `ServiceException` / `DomainException` 逐步改为错误码 + 词条；禁止新增中文硬编码 | 门禁扫描通过 |

**审查发现的缺陷**：

- `backend/framework/MudAdmin.SharedKernel/Utils/MessageUtils.cs` 使用 `ResourceManager("i18n.messages", ...)`，但仓库内 **没有任何 `.resx`**（`Glob backend/**/*.resx` 为空），且全仓库 **没有任何 `MessageUtils.Message` 调用**，属于“移植后未落地”的空转能力。
- `MessageUtils` 使用 `CultureInfo.CurrentCulture`，未使用 `CurrentUICulture`。
- 前端 `frontend/packages/core/src/runtime/http.ts` 发送 `getLocale().replace('-', '_')`（`zh_CN`），ASP.NET 默认 `AcceptLanguageHeaderRequestCultureProvider` 按 BCP-47 解析，下划线格式会导致回退默认语言。
- Java 原版读 `content-language`，.NET 默认只读 `Accept-Language`；当前前端两者都发，但后端未消费 `content-language`，与源端行为不一致。

### EPIC-5 业务端与移动端覆盖（P2）

| 需求 | 说明 | 验收 |
| --- | --- | --- |
| FR-5.1 home 英文包 | `bizMessages` 目前仅中文；补齐 `en-US`，或将 biz 文案迁入 foundation 语言包 | 业务工作台英文可用 |
| FR-5.2 app 接入 | 移动端按 foundation 同步词条能力接入（已有 `resolveLocaleMessage` 同步查表能力） | 移动 H5 英文可用 |
| FR-5.3 三端一致 | 菜单、字典、服务端消息共用同一 locale 与词条策略 | 三端行为一致 |

### EPIC-6 语言偏好与切换体验（P1）

| 需求 | 说明 | 验收 |
| --- | --- | --- |
| FR-6.1 偏好持久化 | 当前 `preferences-locale` 仅 localStorage；可选服务端 `sys_user.lang` 跨设备同步 | 换设备保持语言（若启用） |
| FR-6.2 切换反馈 | 语言包加载失败保留原语言并提示；加载中给出轻量状态 | 无白屏、无异常 |
| FR-6.3 文档语言 | `<html lang>`、浏览器标题、antdv/dayjs locale 同步 | 语言属性正确 |
| FR-6.4 缺词可观测 | 开发环境告警缺失 key；生产环境静默回退并打点 | 可定位漏翻 |

### EPIC-7 资源治理与质量门禁（P1）

| 需求 | 说明 | 验收 |
| --- | --- | --- |
| FR-7.1 词条规范 | 命名空间、键名、占位符、复数规则统一 | 规范文档 + 示例 |
| FR-7.2 键集合一致性 | `zh-CN` 与 `en-US` 键集合必须一致 | `pnpm test:unit` 失败即拦截 |
| FR-7.3 中文硬编码扫描 | 扫描 `views/**` 的 `title/label/placeholder` 中文字面量 | 白名单外新增即失败（随模块迁移收口） |
| FR-7.4 菜单键登记 | 后端种子引用的菜单键必须在前端语言包存在 | 本期前端键抽查；ArchTests 双向校验随阶段 2 补齐 |
| FR-7.5 服务端黄金报文 | 中英文错误/校验响应纳入契约测试 | ContractTests 通过 |

---

## 5. 总体技术方案

### 5.1 架构总览

```
┌──────────────────────────── 用户语言偏好 ────────────────────────────┐
│ preferences.app.locale (zh-CN | en-US)  →  localStorage / 可选服务端   │
└───────────────┬───────────────────────────────────────┬──────────────┘
                │                                       │
                ▼                                       ▼
     vue-i18n (foundation 语言包)              HTTP 头：Accept-Language
     ├─ 页面静态文案 pages.*                     Content-Language（BCP-47）
     ├─ 菜单 menu.*（i18nKey）                          │
     ├─ 字典 dict.*                                     ▼
     ├─ 共享组件 ui/common                 ASP.NET RequestLocalization
     └─ fallbackLocale = zh-CN              → CurrentUICulture
                                                     │
                            ┌────────────────────────┼────────────────────────┐
                            ▼                        ▼                        ▼
                    MessageUtils (.resx)     FluentValidation 消息     DictService/Translation
                    auth/validation/error    自定义消息词条解析          Provider（按语言取标签）
```

### 5.2 语言协商与回退

**前端**

- `createI18n` 增加 `fallbackLocale: 'zh-CN'`；
- 缺失 key 时：当前语言 → `zh-CN` → 调用方传入的默认值（中文数据名）→ key；
- 请求头统一 BCP-47：
  - `Accept-Language: zh-CN` / `en-US`
  - `Content-Language: zh-CN` / `en-US`（保留与 Java 源端兼容）
- 移除 `http.ts` 中的 `.replace('-', '_')`，并更新对应单测断言。

**后端**

- 保留 `Localization:DefaultCulture=zh-CN`、`SupportedCultures=[zh-CN,en-US]`；
- 新增自定义 `RequestCultureProvider`，解析顺序：
  1. `Content-Language`（兼容 Java 源端，`_` 自动转 `-`）
  2. `Accept-Language`（标准 BCP-47）
  3. `?lang=`（可选，便于接口调试）
  4. `Localization:DefaultCulture`
- 解析失败不抛异常，记录一次告警并回退默认语言。

### 5.3 菜单国际化（推荐方案 B）

**数据模型**

- `sys_menu` 新增 `i18n_key varchar(100) null`，用于内置菜单的语义键；
- `menu_name` 继续保存中文展示名（自定义菜单可为空键）；
- FreeSql CodeFirst 自动同步列；实体映射显式声明；
- 种子记录新增 `I18nKey` 字段，`InstallSeedWriter.ApplyMenuSeed` 在种子同步时补齐/更新。

**接口契约**

- `getRouters` 的 `meta` 增加 `i18nKey`（可选），`title` 继续返回中文兜底名；
- 菜单列表 DTO 增加 `i18nKey`；树选择 DTO 暂不新增（角色授权树仍显示中文，P2 处理）；
- **不给 `MenuRecordRaw` 增加 `i18nKey`**（评审修订）：admin 在 `backMenuToVbenMenu` 中把 `meta.title` 归一化为 `meta.i18nKey || meta.title`，键优先、中文兜底；下游侧边栏/面包屑/页签/浏览器标题/全局搜索沿用已有 `$t` 出口；
- OpenAPI 契约测试按“允许新增、禁止变更”更新基线。

**前端渲染**

```ts
// admin/src/router/access.ts —— 唯一归一化入口
meta: {
  ...menu.meta,
  title: menu.meta?.i18nKey || menu.meta?.title,
}
```

```vue
<!-- packages/ui/src/ui/menu/sub-menu.vue / normal-menu.vue —— 唯一仍缺 $t 的出口 -->
const { t } = useI18n();
const label = computed(() => t(props.menu.name));
```

- 内置菜单：`i18nKey` 有值 → 归一化后 `title`/`name` 就是键 → `$t` 命中；
- 自定义菜单：`i18nKey` 为空 → `title` 仍是中文 → `$t('中文')` 原样返回，不泄漏 key；
- 语言切换后无需重新请求 `getRouters`，渲染层 `t()` 自动响应（页签已有 locale 监听，面包屑随路由渲染）。

**种子与词条**

- 核心菜单与模块菜单（Core、Workflow、DocumentLibrary、AI 入口）逐条补充键；
- `menu.json` 按现有 `menu.*` 结构补齐：core、workflow、document、ai、tool、biz；
- 本期先由 `foundation` 的键集合一致性 + 菜单/字典键抽查测试兜底；全量菜单键登记夹具与 ArchTests 双向校验在阶段 2 收尾时补齐（避免在存量页面未迁移时引入必红门禁）。

**为什么不用“menu_name 直接存 key”**

- 会破坏菜单管理的中文模糊搜索、直接读库、报表/导出可读性；
- 用户自定义菜单与内置菜单会形成“有的存 key、有的存中文”的混合数据；
- 需要所有消费方（角色授权树、业务应用菜单选择、工作流分类）同时改 `$t`，回归面更大。

### 5.4 页面静态文案

**列定义改造范式（评审修订：集中翻译，不逐页写响应式）**

```ts
// views/system/dept/data.ts —— 模块常量直接存“键”
export const deptColumns: VxeGridProps['columns'] = [
  { type: 'seq', title: 'pages.common.serial', width: 60 },
  { field: 'deptName', title: 'pages.system.dept.name', treeNode: true },
  { field: 'deptCategory', title: 'pages.system.dept.category' },
  { field: 'createTime', title: 'pages.common.createTime' },
  { field: 'orderNum', title: 'pages.system.dept.order' },
  { field: 'status', title: 'pages.common.status' },
  { field: 'action', title: 'pages.common.action' },
];
```

```ts
// packages/ui/src/ui/grid/index.ts —— 只实现一次
export function withDefaultVxeGridOptions<T>(gridOptions: VxeGridProps<T>) {
  const options = reactive(/* 合并默认配置 + 克隆 */);
  applyI18nTitles(options.columns, t);   // 有 '.' 视为键，翻译并记录原始键
  watch(locale, () => applyI18nTitles(...)); // locale 变更时按原始键重译
  return options;
}
```

- 页面只做“中文字面量 → 键”的机械替换，**不再新增 60+ 份 `watch(locale)`**；
- 不以 `.` 判断语言（`t()` 未命中会原样返回），因此对未迁移页面零副作用；
- 分组表头递归处理。

**搜索项**

- `SearchField[]` 保持模块常量，`label` / `placeholder` 直接写键；
- 共享 `SearchForm` 在渲染时统一 `$t(field.label)` / `$t(field.placeholder)`（缺词条原样返回），无需每页 computed；
- 字典型字段的选项 label 走 `dict.*` 覆盖；
- 保持 `SearchForm` 现有 `pages.common.keyword*` 逻辑。

**静态路由标题**

- 路由 `title` 改为词条 key（如 `page.dashboard.title`），不再在模块加载时 `$t(...)` 求值；
- 由侧边栏/面包屑/页签/浏览器标题在渲染时翻译；
- 排查所有 `document.title`、页签、全局搜索消费点，确保没有漏网。

### 5.5 字典标签

**P1 前端覆盖**

```ts
// packages/ui/src/ui/business/dict-tag/index.vue / 字典解析器
const label = computed(() =>
  t(`dict.${dictType}.${props.value}`, current?.dictLabel ?? ''),
);
```

- `dict.json` 按 `dict.<dictType>.<dictValue>` 组织；
- 缺词条回退数据库 `dictLabel`，保证业务自定义字典不受影响；
- 下拉选项、标签展示、搜索表单共用同一解析函数，避免多处实现。

**P2 后端多语（按需）**

- 新增 `sys_dict_data_i18n` 表（或 JSON 列），种子与字典管理页支持多语；
- `IDictService.GetDictDataByTypeAsync(type, culture)`；
- `DictTranslationProvider` 使用 `CultureInfo.CurrentUICulture`；
- 缓存键：`dict:{type}:{culture}`；写操作按语言失效；
- 导出、站内信、接口响应同步使用。

### 5.6 服务端消息

**资源目录与加载**

```
backend/framework/MudAdmin.SharedKernel/I18n/Messages.resx
backend/framework/MudAdmin.SharedKernel/I18n/Messages.en-US.resx
```

- 将资源以 `EmbeddedResource` 嵌入；`MessageUtils` 的 baseName 与资源名对齐；
- `MessageUtils.Message(code, params object[] args)`：
  - 使用 `CultureInfo.CurrentUICulture`；
  - 未命中返回 code（与 Java 源端一致）；
  - 参数 `string.Format`。

**错误码与业务异常**

- 扩展 `ErrorCodes`：认证、权限、校验、上传、限流、重复提交等；
- `ServiceException`/`DomainException` 增加“错误码 + 参数”构造，逐步替换中文直写；
- `GlobalExceptionHandler` 优先按错误码取词条，未配置时回退异常 message；
- 迁移顺序：认证/登录 → 权限 → 校验 → 通用系统管理 → 业务模块；新增代码禁止中文直写。

**FluentValidation**

- 校验器消息使用词条键（如 `validation.userName.required`）；
- 在验证管道统一把 `ValidationFailure.ErrorMessage` 按词条解析，避免每个校验器注入本地化器；
- 保留兜底：未登记词条时使用原 message。

### 5.7 缓存与失效

| 缓存 | 现状 | 变更 |
| --- | --- | --- |
| 翻译缓存 `trans:{typeKey}:{id}` | 60s 正缓存 / 30s 负缓存 | P2 多语时加入 `{culture}`；写入时按语言或全量失效 |
| 字典 Redis 缓存 | 按字典类型 | P2 加入语言维度；语言包本身不打服务端缓存 |
| 前端语言包 | `import.meta.glob` 懒加载 | 保持；切换语言只加载一次；缺失 key 开发期告警 |
| 菜单数据 | 登录后 `getRouters` 一次 | 不增量请求；渲染层翻译 |

### 5.8 安全与合规

- 只翻译“系统内置文案”，不翻译用户数据、日志正文、AI 输出；
- 词条渲染保持 Vue 文本插值，禁止 `v-html` 拼接翻译结果；
- 服务端消息资源不包含堆栈、SQL、内部路径；
- 日志、审计仍使用中文/英文稳定描述，不随请求语言变化（避免日志检索困难）；
- 语言偏好属于用户设置，不参与权限判定。

---

## 6. 数据模型与接口变更清单

| 对象 | 变更 | 兼容性 |
| --- | --- | --- |
| `sys_menu` | 新增 `i18n_key`（可空） | CodeFirst 自动加列；旧数据为空，回退中文 |
| `SysMenu` 领域实体 | 新增 `I18nKey` 属性与更新方法 | 工厂方法增加可选参数，旧调用不变 |
| `MenuSeed` | 新增 `I18nKey` | 可选，旧种子不填仍可编译 |
| `MenuSeed` 写入器 | 同步 `i18n_key` | 存量库启动自动补齐 |
| `RouterMetaVo` | 新增 `I18nKey` | 新增字段，前端可选 |
| `SysMenuVo` / `SysMenuTreeVo` | 新增 `I18nKey` | 契约基线更新 |
| 菜单管理页 | 新增“国际化键”输入项 | 老数据为空，不影响保存 |
| 字典（P2） | 新增多语表/列 | 单独版本，默认关闭 |
| `Localization` 配置 | 复用现有三键 | 不新增配置键则无需改 manifest |
| 前端 `MenuRecordRaw` | 不新增字段，`RouteMeta.title` 存“键或中文” | admin 入口归一化，home/app 不受影响 |
| 前端 `http.ts` | `Accept-Language` 改用 BCP-47 | 行为修正；更新单测 |
| `MessageUtils` | 增加参数重载、改用 `CurrentUICulture` | 内部工具，无外部契约 |

> 若新增配置键，必须同步 `backend/config.manifest.json`，否则 `ArchTests.ConfigManifestArchitectureTests` 会红。

---

## 7. 验收矩阵

### 7.1 功能验收

| 场景 | 操作 | 期望 |
| --- | --- | --- |
| 菜单 | 中文登录 → 切 English | 侧边栏、面包屑、页签、浏览器标题全部英文 |
| 表格 | 打开部门管理/用户管理 | 表头、按钮、状态标签英文 |
| 搜索 | 部门管理搜索区 | 关键词、字段标签、Search/Reset 文案一致 |
| 字典 | 状态列 | “正常/停用”变 “Enabled/Disabled”（按词条） |
| 自定义菜单 | 新建中文菜单 → 切英文 | 保持中文，无 key 泄漏 |
| 重建安装 | 全新安装后切英文 | 内置菜单英文生效，自定义菜单不受影响 |
| 服务端错误 | `Accept-Language: en-US` 触发登录失败 | 返回英文错误 |
| 校验 | 英文下提交空表单 | 返回英文校验消息 |
| 切换性能 | 连续切换中英 | 无页面刷新、无业务接口请求、无闪烁 |
| 缺词条 | 删除某 en 词条 | 回退中文，不显示 key（开发环境告警） |

### 7.2 自动化门禁

- 前端：
  - `pnpm typecheck`
  - `pnpm lint`
  - `pnpm test:unit`（i18n 键集合一致性 + 门禁脚本测试）
  - `pnpm check:i18n`（中文硬编码扫描，白名单已空，强制门禁）
- 后端：
  - `dotnet test tests/MudAdmin.ArchTests`（新增本地化架构门禁）
  - `dotnet test tests/MudAdmin.ContractTests`（新增双语黄金报文）
  - `dotnet test tests/MudAdmin.UnitTests` / `Modules.*` / 离线集成
- 已落地测试：
  - `frontend`：`foundation/src/i18n/__tests__/i18n.test.ts`（键集合一致性 + 菜单/字典键抽查）、`core/runtime/__tests__/runtime.test.ts`（语言头）、`scripts/check-i18n.test.mjs`（注释/字符串/白名单/忽略标记）、`admin/src/test/setup.ts` 与 `home/src/test/setup.ts`（测试挂载真实 i18n 实例）
  - `backend`：`LocalizationProviderTests`、`MessageUtilsTests`、`MenuI18nSeedArchitectureTests`（种子菜单键 ↔ 中英语言包双向校验）
- 待补：`menu-label.test.ts`（已由 `MenuI18nSeedArchitectureTests` 覆盖，无需单独维护）

---

## 8. 实施计划（按阶段，不含工期承诺）

### 阶段 0：基线与规范（先行）

- 确定词条命名规范、菜单键登记表、错误码规范；
- 引入 `fallbackLocale`；
- 修正 `Accept-Language` 格式与后端语言解析；
- 建立键一致性/中文扫描脚本（可先只告警）。

**实施状态：已完成**（`fallbackLocale: zh-CN`、前端 BCP-47、自定义 `LanguageHeaderRequestCultureProvider`、`MessageUtils` + `.resx`、键集合一致性测试；中文扫描按模块白名单待阶段 2 收尾）。

### 阶段 1：P0 缺陷修复（可见效果）

- 菜单渲染统一出口 + `i18nKey` 数据链路（实体/种子/DTO/前端）；
- 种子菜单补键、`menu.json` 补齐核心菜单；
- 静态路由 title 改 key；
- 字典标签前端覆盖（`DictTag`/`renderDict`/下拉）；
- 样板页面：部门管理、用户管理、角色管理。

**出口标准**：截图页面切英文后无中文残留；菜单/面包屑/页签/标题一致。

**实施状态：已完成**（`sys_menu.i18n_key` 全链路、核心/工作流/文档种子补键、admin 入口归一化、菜单组件接入 `$t`、静态路由 key、`DictTag`/搜索下拉词条覆盖、列/搜索集中翻译、部门/用户/角色样板页的表格与搜索区；表单弹窗文案随阶段 2 收尾）。

### 阶段 2：P1 全面覆盖

- `system` 其余页面 → `ai`/`document`/`tool`/`monitor` → `workflow` 收尾；
- 服务端资源包 + `MessageUtils` + 校验消息；
- 业务错误码迁移（认证/权限优先）；
- home 英文包；
- 门禁转强制。

**实施状态：前端已完成，服务端错误码为渐进项**。admin 全部视图（`system`/`monitor`/`tool`/`ai`/`document`/`workflow`/`_core`/`dashboard`）与 home 全部源码的中文硬编码已清零；`scripts/i18n-hardcode-whitelist.json` 白名单为空，门禁已强制。home 删除本地空转 `bizMessages`，改为与 admin 共用 `@mud/foundation` 语言包。服务端资源包与异常出口已在阶段 0/1 落地，业务异常按错误域随新增代码渐进迁移（禁止新增中文直写）。

### 阶段 3：P2 增强

- 字典后端多语（接口/导出/邮件）；
- 移动端覆盖；
- 语言偏好服务端同步；
- 翻译质量与术语表运营。

**实施状态：按 §0.5 决策延后**。本期只做用户级语言偏好与前端字典覆盖；移动端继续通过共享包（列/搜索/字典/语言包）自动受益，不做独立迁移。

---

## 9. 风险与应对

| 风险 | 等级 | 应对 |
| --- | --- | --- |
| 文案量大、翻译质量参差 | 高 | 建立术语表；按模块评审；先覆盖高频页面 |
| 动态列/搜索项改造引发回归 | 中 | 集中翻译（`withDefaultVxeGridOptions`/`SearchForm`）；样板页面先行；组件测试覆盖切换场景 |
| 存量库菜单键缺失 | 中 | 种子同步兜底；提供只读差异工具（参考 `tools/SeedDiff`） |
| 契约变更影响前端 | 中 | 新增字段可选；ContractTests 只允许新增 |
| 双语词条漂移 | 中 | 键一致性门禁 + PR 检查 |
| 服务端消息迁移范围失控 | 中 | 按错误域分批；新增代码强制词条 |
| 用户自定义菜单显示异常 | 低 | 无键回退中文；禁止把 key 当展示名 |
| 语言切换后缓存串语言（字典/翻译） | 中 | 缓存键加语言维度；切换时刷新前端字典缓存 |

---

## 10. 评审决策（原开放问题已关闭）

1. 菜单国际化：**新增 `i18n_key` 列**，`menu_name` 永远存中文展示名；不复用 `menu_name` 存 key。
2. 语言偏好：本期仅前端 `preferences.app.locale`（localStorage），不做服务端持久化与 `sys_user.lang`。
3. 字典多语：本期只做前端词条覆盖，数据库 `dictLabel` 作为兜底；不做后端字典多语表、不做导出/站内信多语。
4. 英文词条：研发随代码维护，统一放 `foundation` 语言包，按模块评审，不引入外部翻译平台。
5. 发布范围：本期只覆盖管理端（admin）；home/app 不跟随，但共享层改造后的能力对其可用。
6. 首次语言：固定 `zh-CN`，不跟随浏览器语言。

---

## 11. 附录

### 11.1 词条命名规范

| 命名空间 | 用途 | 示例 |
| --- | --- | --- |
| `menu.*` | 菜单/导航 | `menu.system.user` |
| `pages.<module>.<page>.*` | 页面文案 | `pages.system.dept.name` |
| `pages.common.*` | 跨页面公共文案 | `pages.common.add` |
| `dict.<type>.<value>` | 字典标签覆盖 | `dict.sys_normal_disable.0` |
| `validation.*` | 校验消息 | `validation.userName.required` |
| `auth.*` | 认证/登录消息 | `auth.password.notMatch` |
| `error.*` | 通用业务错误 | `error.dataScope.denied` |
| `ui.*` / `common.*` / `component.*` | 共享组件 | `ui.formRules.required` |

规则：

- 全小写、点分层、语义化，不使用中文作键；
- 占位符统一 `{0}` / `{name}`，中英文占位符集合一致；
- 同一含义只保留一个键，禁止复制；
- 删除词条前先全局搜索引用。

### 11.2 Java 与 .NET 能力对照

| 能力 | Java 原版 | 当前 .NET | 结论 |
| --- | --- | --- | --- |
| 语言协商 | `content-language` | `Accept-Language`（默认） | 需统一并兼容 |
| 消息资源 | 三份 properties 完整 | 无 `.resx`，`MessageUtils` 空转 | 需补资源并启用 |
| 校验国际化 | `ValidatorConfig` 注入 MessageSource | FluentValidation 中文直写 | 需词条化 |
| 响应字段翻译 | `@Translation` 批量处理器 | `[Translation]` + Filter + Provider | 已移植，保持 |
| 字典标签多语 | 无 | 无 | 本期前端覆盖，P2 后端多语 |
| 菜单多语 | 无（SQL 中文） | 无（种子中文） | 本期新增 `i18n_key` |
| UI 文案 | 前端独立仓库，未审查 | vue-i18n + foundation 语言包，覆盖不全 | 本期系统迁移 |

### 11.3 关键代码索引（当前项目）

- 前端 i18n 运行时：`frontend/packages/ui/src/locales/i18n.ts`
- 共享语言包：`frontend/packages/foundation/src/i18n/langs/{zh-CN,en-US}/`
- 菜单生成与渲染：`frontend/packages/shell/src/router/generate-menus.ts`、`frontend/packages/ui/src/ui/menu/sub-menu.vue`
- 请求语言头：`frontend/packages/core/src/runtime/http.ts`
- 表格默认配置：`frontend/packages/ui/src/ui/grid/index.ts`
- 字典标签：`frontend/packages/ui/src/ui/business/dict-tag/index.vue`、`frontend/admin/src/utils/render.tsx`
- 后端本地化：`backend/hosts/MudAdmin.Api/Pipeline/WebPipelineExtensions.cs`
- 语言协商 Provider：`backend/hosts/MudAdmin.Api/Pipeline/LanguageHeaderRequestCultureProvider.cs`
- 后端消息工具与资源：`backend/framework/MudAdmin.SharedKernel/Utils/MessageUtils.cs`、`backend/framework/MudAdmin.SharedKernel/I18n/Messages{,.en-US}.resx`
- 响应翻译：`backend/hosts/MudAdmin.Api/Serialization/TranslationResultFilter.cs`、`TranslationWalker.cs`
- 菜单呈现：`backend/framework/MudAdmin.Application/System/SysMenuPresentation.cs`
- 菜单种子与写入：`backend/framework/MudAdmin.Infrastructure/Install/InstallSeedData.cs`、`InstallSeedWriter.cs`

---

**评审记录**

| 角色 | 结论 | 关键意见 |
| --- | --- | --- |
| 产品经理 | 通过 | 问题真实；补齐自定义菜单兜底与首次语言决策 |
| 系统架构师 | 通过（修订） | 取消 `MenuRecordRaw.i18nKey`，改入口归一化；补 Content-Language 协商 |
| 高级程序员 | 通过（修订） | 列/搜索集中翻译，避免 80 份响应式重复；`MessageUtils` 落地或删除 |
| 质量保障 | 通过（修订） | 键一致性可自动化；中文扫描按模块白名单收口 |
