# Excel 导入导出缺陷修复与能力完善方案（excel-import-export-remediation-plan）

> **修订（2026-11-23）**：基础设施拆分已落地，文中"RuoYi.Infrastructure/xxx、类型位于 Infrastructure 目录"等路径为拆分前快照；现行程序集边界与类型归属以 [infrastructure-decomposition-plan.md](./infrastructure-decomposition-plan.md) 为准（Persistence.FreeSql / Caching.Redis / Documents / Identity / Ai / Platform / Infrastructure.Abstractions / 组合根）。
>
> **前端路径更新（2026-11-27）**：三端拆分后，管理端旧的 `src/utils/http` 请求实例已删除；现行导出链路为 `frontend/admin/src/api/helper.ts` → `frontend/packages/core/src/runtime/http.ts`，共享 query 序列化与导出配置位于 `frontend/packages/contracts/src/http/query.ts`。文中旧路径仅保留为历史决策背景。

- 版本：**v2.1（2026-11-21 复核补记版）**，在 v2.0 基础上修正文档偏差并补 3 处实现/测试缺口（见 §22）；v2.0 取代 v1.0，v1.0 的缺陷清单仍然成立，但**三条技术判断与两条边界被证伪**，见 §19「v1.0 勘误」。
- 适用范围：`backend/src/RuoYi.Infrastructure/Excel`、`backend/src/RuoYi.SharedKernel/Excel`、`backend/hosts/RuoYi.Api/Controllers`（10 个导出 + 1 个导入/模板入口）、`backend/modules/RuoYi.Modules.Workflow/Controllers`（分类/请假导出）、`frontend/admin` 导出请求层与 11 个导出调用点。
- 上位约定：`backend/AGENTS.md` 的分层 / CQRS / 时钟 / 门禁硬约束；冲突时以本文细则为准。
- 交付门槛：ArchTests / ContractTests / UnitTests / Modules.Demo.Tests / Modules.Workflow.Tests / 离线 IntegrationTests 六套全绿；前端 `lint` + `typecheck` + `test:unit`。
- Schema 变更：**无**。新增配置节 `Excel`（有默认值，缺省即启用，不改变既有行为语义）。
- 运行前提：本仓库**尚未发布，无存量数据兼容义务**，允许一步到位的破坏性重构（端口签名可改、行为可改）。

---

## 1. 复核（四视角）

> 复核方式：逐项对照当前代码（`ExcelExporter`/`ExcelImporter`/`ExcelColumnMap`/`ExcelValueFormatter`/`DictService`/12 个导出端点/前端 `commonExport` + `http/index.ts`），并对 alova 传参链路做了实测探针（详见 §19）。

### 1.1 产品经理视角

| 项 | 结论 |
|---|---|
| 问题是否真实 | **E1/E2/E3/E4/E5/E10 全部实测成立**；E6/E7/E8/E9/E12 成立；E11 前半（sheetName 未净化）成立，后半（`Order` 漏标）为**潜在**风险——当前 122 处 `[ExcelColumn]` 全部显式声明了 `Order > 0`，无实际缺陷 |
| 是否必要 | **E1（导出裸数字）、E2（筛选全丢）、E3（空白行产生脏数据）是"功能不可用/结果错误"级，必修**；E4/E7（错误不可读、可能 500）属于"用户看到的东西不对"，必修；E5/E6 提升正确性与性能；E8/E9 是资源保护，按运维口径下调为 P2；E10 只是文件名时间戳错 8 小时（前端本地命名，用户几乎感知不到），**降为 P3** |
| 业务链条完整性 | **不完整，v1.0 有 3 处断点**：① 导入失败语义分裂（v1.0 让必填/格式错误"整单抛异常"，而现有 `ExcelImportResult` 是"逐行汇总"，同一份文件会出现两种报错形态，且 5000 行文件用户要逐行试错）；② 体积闸门放错位置（`XxxController.ImportData` 先 `CopyToAsync` 全量进内存，再交给 importer 判体积，内存早被撑爆）；③ 前端 alova 全局 `timeout: 10_000`，导出 5 万行必然超时，而 v1.0 还计划把上限提到 50000——**修完筛选反而更容易超时** |
| 是否最优 | 大部分是。**非最优并已修正**：WP-3 改为"行级错误收集"而非整单抛出；WP-8 保留端口方案但取消 `ExcelFileResults` 的双层转发；WP-9 的 `Order` 治理从"仅测试门禁"改为"映射层容错 + 测试门禁"双层 |

**新增缺陷 E13（v1.0 漏检，必须修）**：雪花主键（`long`，19 位，如 `OperId`/`UserId`/`NoticeId`）被 `WriteCell` 写成数值单元格，Excel 只有 15 位有效数字精度，导出后显示 `1.7614E+18` 且尾数被抹平。当前 9 个导出 VO 的 ID 列、`SysOperLogExportVo.CostTime` 全部受影响，属于"导出数据不可用"（用户拿导出的 ID 去对账会对不上）。

### 1.2 系统架构师视角

| 项 | 结论 |
|---|---|
| 前后端链条 | WP-2 的链路是通的，但 v1.0 的解释**错误**：alova 自己并不负责序列化（其 `buildCompletedURL` 是无编码的 `k=v` 拼接，数组会变成 `ids=1,2`），真正生效的是 `@alova/adapter-axios` 忽略 `elements.url`、把 `method.url` + `config` 直接交给 axios，由 axios 用 `config.paramsSerializer` 拼 query。**结论：方案可用，但属于"依赖适配器实现细节"的隐式契约**，必须用请求层测试锁定（§13） |
| 架构设计合理性 | WP-8 把命名端口放 `Api.Contracts/Excel` 是唯一正确选址（Workflow 模块控制器不能引用 `RuoYi.Api`，而它能引用 Contracts）；WP-7 的 `ExcelOptions` 放 `SharedKernel/Options` 与 `DisplayOptions` 同级，符合既有范式 |
| 与现有架构冲突 | 无硬冲突，但有 3 处需要显式处理：① `ExcelImporter` 现为 Singleton，注入 `IOptions<ExcelOptions>` 后仍 Singleton（options 单例安全，不得注入 Scoped）；② `IExcelImporter.Import` 签名变更只影响 1 个使用者（`ImportSysUserCommandHandler`），成本可接受；③ 宿主**完全没有**上传体积上限（Kestrel 默认 30MB / `FormOptions.MultipartBodyLengthLimit` 默认 128MB），闸门必须分两层落地 |
| v1.0 遗漏 | ① 前端导出超时；② 宿主机上传限制；③ `DiSmokeTests` 未覆盖 Excel 相关服务，新增端口后需要补解析断言；④ 集成测试被误标为"离线"（实际需 Redis + SQLite 宿主） |

### 1.3 高级程序员视角（重复与冗余）

| 项 | 结论 |
|---|---|
| 既有重复 | `Api/Excel/ExcelFileResults.TimestampedName` 是对 `ExcelFileNames.TimestampedName` 的**纯转发**（无任何附加值）→ 删除；`commonExport` 与 `http/index.ts` 各写一套序列化意图 → 抽到 `utils/http/query.ts`（v1.0 判断正确） |
| 会否产生冗余 | WP-4 的 `ExcelDateFormat`、WP-8 的 `ExcelExportNaming` 都是新职责，无既有实现，不冗余；WP-5 复用 `IDictService.GetAllDictAsync`（`Api.Contracts/Dictionaries/IDictService.cs:37`）而非另建字典读取，正确；WP-9 若同时保留 `ExcelImporter.MaxRows` 常量与新配置项就是**双事实源**，v2.0 明确要求删常量 |
| 额外发现的死代码 | ① `frontend/admin/src/views/demo/demo/api/index.ts` 的 `demoExport` 指向 `/demo/demo/export`，后端**不存在**该端点（Demo 模块无 export）；② `SysNoticeController.Export` 与 `FlowCategoryController.Export` 有后端端点但前端无调用方（保留但需在文档登记，避免"修了没人用"的误解）；③ `views/system/dict/type/index-refactor.vue` 与 `index.vue` 重复承载导出入口（不在本方案范围，另行治理） |

### 1.4 测试方案视角

v1.0 的用例矩阵（§13 表）方向正确，但有 4 个缺口，v2.0 已补：

1. **只测序列化函数不测请求链路**：`serializeQueryParams` 输出正确 ≠ 导出请求真的带上 query。补一条经 `@alova/adapter-axios` + 假 axios 的请求层用例（断言最终 URL）。
2. **集成测试归类错误**：`POST /system/user/export` 要过认证/权限/DB，只能用 `WorkflowE2EHostFactory`（SQLite + 本机 Redis），**必须标 `[Trait("Category","RequiresRedis")]` 且不得加入 `gate.ps1` 的离线子集**。
3. **缺配置与装配守护**：`ExcelOptions` 绑定、`IExcelExportNaming` 解析需进 `DiSmokeTests`/单测。
4. **缺截断类用例**：`ExcelImportResult.Analysis` 的 50 条上限需要断言，否则失败明细爆炸无人守护。

---

## 2. 目标

1. **导出正确**：字典/`readConverterExp` 标签对**任意属性类型**生效；`DateFormat` 真正决定单元格格式；19 位长整型不丢精度；文件名时间戳与 `Display:TimeZone` 一致。
2. **导出筛选可信**：前端选择的筛选条件真正作用于导出结果（当前 12 个端点全部按"无筛选"全量导出）。
3. **导入健壮**：空白/格式残留行不产生脏数据；`Required` 逐行校验；行级错误带行号列名并**批量汇总**（不再"第一条错就中断"），不出现未捕获的 500。
4. **资源可控**：上传体积在**进入内存前**拦住，导入/导出各有行数上限，超限给出中文可操作提示而非 OOM；导出请求不再被 10 秒全局超时打断。
5. **能力可测**：映射、字典、时区、格式、边界、绑定、精度全部有直接单元/集成测试守护，禁止再依赖"导入闭环反查"式间接断言。

## 3. 不变量（本次固化的规则）

| # | 不变量 |
|---|---|
| I1 | 一列是否"输出标签"由特性声明决定（`DictType`/`ReadConverterExp` 存在即文本输出），与属性 CLR 类型无关 |
| I2 | 导出的时刻型 `DateTime` 一律 `UtcAop` 读侧标 `Utc` → 按 `Display:TimeZone` 还原 → 原生日期单元格 + 该列 `DateFormat` 样式；`[CalendarDate]` 不换算；`DateFormat` 落在受支持子集外时退化为文本输出（不产生错误格式） |
| I3 | 导出筛选只有一条路径：**HTTP query**（与列表页 `params[beginTime]` 命名一致），后端控制器只用 `[FromQuery]`，前端统一把筛选对象放 `params` |
| I4 | 导入行纳入条件 = 至少一个映射列有非空白值；整行空白**静默跳过**（先判空、后校验必填） |
| I5 | 行级问题（必填为空、格式错误、类型不支持）**不中断整份文件**：计入 `ExcelReadResult.Errors`（含行号列名）并跳过该行；只有"文件级"问题（缺工作表/缺表头/缺必填列/超限/流损坏）才整体失败；任何路径都不得让 `ArgumentException`/`OverflowException` 逃逸成 500 |
| I6 | 上传体积 ≤ `Excel:MaxImportBytes`（默认 10MB，**在 `IFormFile` 读入内存前**判断）；导入数据行 ≤ `Excel:MaxImportRows`（默认 5000）；单次导出 ≤ `Excel:MaxExportRows`（默认 50000） |
| I7 | 文件名时间戳取展示时区，时钟统一经 `TimeProvider`；`ExcelFileNames` 只提供纯函数，禁止内部取时钟 |
| I8 | `long`/`ulong` 绝对值 > 2^53-1（Excel 有效数字上限）一律写文本，避免主键精度丢失 |

## 4. 处置总表

| 编号 | 缺陷（复核结论） | 最终规则 | 阶段 | 工作包 |
|---|---|---|---|---|
| E1 | 数值/布尔列声明 `ReadConverterExp`/`DictType` 仍输出数字（`WriteCell` 丢弃 `text`；`SysOperLogExportVo.BusinessType`/`Status` 为 `int`，实测输出裸数字） | I1 | P0 | WP-1 |
| E2 | 导出筛选失效：后端 `[FromQuery]`，前端 `commonExport` 放 form body（12 个端点全部无视筛选） | I3 | P0 | WP-2 |
| E3 | 空白行被当作数据行（字符串属性列 `null` 也被计入 `hasValue`，全空行进入结果集） | I4 | P0 | WP-3 |
| E4 | `Required` 只校验"列缺失"，不校验"行值为空"，与特性文档不符 | I5 | P0 | WP-3 |
| E5 | `DateFormat` 对导出无效（样式硬编码 `yyyy-mm-dd hh:mm:ss`），`TestLeave` 两列实为装饰 | I2 | P1 | WP-4 |
| E6 | 字典每单元格一次 Redis 往返 + 每单元格全量 `ToDictionary`；`sys_dict_data(dict_type,dict_value)` 无唯一索引，重复值会让整次导出 500 | 每 `DictType` 每次导出解析一次 | P1 | WP-5 |
| E7 | 非基础类型（`enum`/`Guid`/`DateOnly`）`SetValue` 抛未捕获 `ArgumentException`；`OverflowException` 漏网 | I5 | P0 | WP-6 |
| E8 | 行数校验在整本 workbook 载入后执行；`lastRow - 1 > MaxRows` off-by-one 允许 5001 行；无上传体积上限（zip 放大） | I6 | P2 | WP-7 |
| E9 | 导出无行数上限，`XSSFWorkbook` 全内存 + `byte[]` 全量返回 | I6 | P2 | WP-7 |
| E10 | 文件名时间戳取 `DateTime.UtcNow`（比展示时区早 8 小时）；Workflow 两处重复手写 `FileContentResult` | I7 | P3 | WP-8 |
| E11 | `sheetName` 未净化（NPOI 对 `\ / ? * [ ] :` 直接抛异常）；`raw.ToString()` 未指定 InvariantCulture；`Order` 漏标会排到最前 | 输入净化 + 声明容错 | P3 | WP-9 |
| E12 | 导入公式单元格回落到 `cell.ToString()`（HSSF 会返回公式文本） | 按 `CachedFormulaResultType` 读取 | P3 | WP-9 |
| **E13** | **雪花主键 `long` 写数值单元格，Excel 15 位精度截断，导出 ID 与库中不一致** | **I8** | **P0** | **WP-1** |
| E14 | 前端 alova 全局 `timeout: 10_000`，大数据量导出必超时（修好筛选后更容易触发） | 导出单独放宽超时 | P0 | WP-2 |

## 5. WP-1 导出标签化与长整型精度（E1/E13，P0）

**落点**：`backend/src/RuoYi.Infrastructure/Excel/ExcelExporter.cs`

1. 逐列计算"是否文本输出"：`forceText = DictType is not null || ReadConverterExp is not null`。
2. `WriteCell(cell, raw, text, style, forceText)` 判定顺序（顺序即规则）：
   ```
   raw is null                        → 空串单元格
   raw is DateTime dt && style != null→ SetCellValue(dt) + 列样式（天然优先于 forceText）
   forceText                          → SetCellValue(text)
   raw is long l && |l| > 2^53-1      → SetCellValue(text)   // E13：主键写文本
   raw 为数值类型                      → SetCellValue(Convert.ToDouble(raw))
   raw is bool                        → SetCellValue(bool)
   其余                                → SetCellValue(text)
   ```
3. 未命中字典时回退顺序不变（`readConverterExp` → 原值），数值列此时输出文本 `"0"`：刻意取舍，避免"已声明字典"的列里混出数字。
4. `text` 生成改 `Convert.ToString(raw, CultureInfo.InvariantCulture)`（E11 前置修复，消除区域性小数点/千分位）。

## 6. WP-2 导出筛选通道统一与超时（E2/E14，P0）

**决策**：改**前端**，后端 OpenAPI 与控制器签名不动（12 个端点零改动、契约基线零 diff）。

**链路事实（实测）**：`alovaInstance.post(url, {}, { params, paramsSerializer })` → alova 把 `method.url` 与 `config`（含 `params`/`paramsSerializer`）交给 `@alova/adapter-axios` → adapter **忽略** alova 自建的 URL，axios 按 `paramsSerializer` 拼 query。因此必须**在调用点显式传 `paramsSerializer`**（`index.ts` 的自动注入只覆盖 GET/DELETE）。

**落点**：`frontend/admin/src/api/helper.ts`、`frontend/packages/contracts/src/http/query.ts`、`frontend/packages/core/src/runtime/http.ts`

1. 共享序列化器：
   ```ts
   // packages/contracts/src/http/query.ts
   export const serializeQueryParams = (params: Record<string, any>) =>
     stringify(params, { arrayFormat: 'repeat' });
   ```
   `runtime/http.ts` 的 `config.paramsSerializer` 与导出复用同一函数，杜绝两套序列化。
2. `commonExport` 改 query 传参、保留 POST 语义，并放宽超时：
   ```ts
   export function commonExport(url: string, data: Record<string, any>) {
     return alovaInstance.post<Blob>(url, {}, {
       params: data,
       paramsSerializer: serializeQueryParams,
       timeout: 60_000,          // E14：全局 10s 不足以完成万行导出
       isTransformResponse: false,
       responseType: 'blob',
     });
   }
   ```
3. 形状对齐：`params[beginTime]`/`params[endTime]`（各列表页 `getValues()` 已产出 `{ params: { beginTime, endTime } }` 嵌套形状），数组按 `repeat` 展开，与列表页完全一致。
4. 影响面：后端 12 个导出端点对应的前端封装共用同一 helper，单点修复——system 7（用户/角色/岗位/字典类型/字典数据/参数/客户端）+ monitor 2（操作日志/登录日志）+ workflow leave 1；demo 1 已作为死代码删除，故实际保留 10 个封装。其中**角色/参数两页原先只封了 api、没有导出按钮**（权限码 `system:role:export`/`system:config:export` 已在种子数据中），v2.1 已补齐页面入口。`SysNoticeController`/`FlowCategoryController` 的后端端点当前无前端调用方，同样受益于统一规则。
5. 删除 `frontend/admin/src/views/demo/demo/api/index.ts` 的 `demoExport`（后端无该端点，死代码）。
6. 不做：不支持 form body 双绑（避免第二事实源）。

## 7. WP-3 导入行判定、必填校验与行级错误收集（E3/E4/E7，P0）

**决策变更（相对 v1.0）**：行级问题**不再整单抛出**，改为收集后与业务失败合并汇报。依据：全仓库只有 1 个导入使用者（`ImportSysUserCommandHandler`），而现有 `ExcelImportResult` 本来就是"逐行汇总"模型，`Controller` 在 `HasFailure` 时统一 `ServiceException(result.Analysis)`；若解析层改成"首错中断"，同一份文件会出现两套报错形态，且 5000 行文件用户需逐行试错。

**端口变更**（`Api.Contracts/Excel/IExcelImporter.cs`）：

```csharp
public interface IExcelImporter
{
    /// <summary>读取首个工作表：文件级问题抛 ServiceException，行级问题进 Errors 并跳过该行</summary>
    ExcelReadResult<T> Import<T>(Stream stream, CancellationToken ct = default) where T : new();
}
```

新增 `SharedKernel/Excel/ExcelReadResult.cs`：`ExcelRowError(int RowNumber, string? Column, string Message)` + `ExcelReadResult<T>(Rows, Errors)`。

**`ExcelImporter` 行为**：

```csharp
var cells = mapping.Select(m => (m.Column, m.Index, Text: ReadCellText(row.GetCell(m.Index)))).ToList();
if (cells.All(c => string.IsNullOrWhiteSpace(c.Text))) continue;   // I4：先判空，整行空白静默跳过

var entity = new T();
var rowErrors = new List<ExcelRowError>();
foreach (var (column, _, text) in cells)
{
    if (string.IsNullOrWhiteSpace(text))
    {
        if (column.Attribute.Required)
            rowErrors.Add(new(rownum, column.Attribute.Name, "为必填列，不能为空"));
        continue;                                                  // 空串不再写入 string 属性（保持 null）
    }
    if (!TryConvert(text, column, out var value, out var error))
    {
        rowErrors.Add(new(rownum, column.Attribute.Name, error));
        continue;
    }
    column.Property.SetValue(entity, value);
}
if (rowErrors.Count > 0) { result.Errors.AddRange(rowErrors); continue; }  // 该行不入结果集
result.Rows.Add(entity);
```

- 语义变化（登记）：`string` 列空白单元格由 `""` 变为 `null`（"未提供"），与 `int?`/`DateTime?` 一致。核对结论：`SysUserImportVo` 全部可空，`ImportSysUserCommandHandler` 已用 `IsNullOrWhiteSpace` 兜底，`DbColumn` 未配置 `IsNullable(false)` 于这些列 → 安全。
- 必填校验只对**参与映射的列**生效（表头缺失仍按文件级错误抛"缺少必填列"）。
- 用例层（`ImportSysUserCommandHandler`）：`Total = Rows.Count + Errors.Count`，`Errors` 逐条转 `FailureMessages`（行号+列名+原因），`Rows` 照常走业务校验。

## 8. WP-4 日期格式贯通（E5，P1）

**落点**：`ExcelExporter.cs`、新增 `Infrastructure/Excel/ExcelDateFormat.cs`（internal 纯件）

1. `ExcelDateFormat.ToExcelFormat(string netFormat)`：只接受受支持子集（`yyyy`/`yy`/`MM`/`dd`/`HH`/`mm`/`ss` + 分隔符 `- / : . 空格 年月日时分秒`），映射到 Excel（`HH`→`hh`，其余同名，Excel 侧按上下文区分月/分）；遇到子集外 token（`fff`、`'`/`"` 转义、ISO 的 `T`、`tt`、`zzz`、`K` 等）返回 `null`，调用方据此把该列退化为文本输出（I2）。`fff` 不在子集内：Excel 无该格式码（毫秒需写 `hh:mm:ss.000`），写进去只会原样显示 `fff` 文本，故宁可退化。
2. 样式按格式串缓存：`Dictionary<string, ICellStyle> dateStyles`，同一导出内每格式只建一次；默认 `yyyy-MM-dd HH:mm:ss`。
3. `WriteCell` 的 `DateTime` 分支接收"本列样式"，列宽仍按 `text` 计算。
4. `[CalendarDate]` 不参与时区换算（现状保留）；但 `text` 生成改用 `CultureInfo.InvariantCulture`。

## 9. WP-5 字典批量解析（E6，P1）

**落点**：`ExcelExporter.cs`

1. 导出前按列收集 `DictType` 去重，逐个 `await dictService.GetAllDictAsync(dictType, ct)`（契约已有：`Api.Contracts/Dictionaries/IDictService.cs:37`），结果放 `Dictionary<string, IReadOnlyDictionary<string,string>>`。
2. `ResolveTextAsync` 改为查表（`TryGetValue`），不再逐单元格 `GetDictLabelAsync`；未命中回退顺序不变（`readConverterExp` → 原值）。
3. 收益：把 `行数 × 字典列数` 次 Redis GET + 逐单元格全量建表降为 `字典类型数` 次；同时绕开 `DictService.GetDictLabelAsync` 的重复键崩溃面。
4. 兜底：字典表极大（> 1 万条）时全量装载的内存代价需评估——若出现，另立"分页标签查询端口"，本期不预置。

## 10. WP-6 导入类型转换安全化（E7，P0，与 WP-3 同文件）

**落点**：`ExcelImporter.ConvertValue`（改为 `TryConvert`）

1. 显式支持矩阵：`string`、`int/long/short/byte/uint/ulong/ushort/sbyte`、`decimal/double/float`、`bool`、`DateTime`、`DateOnly`、`TimeOnly`、`TimeSpan`、`Guid`、`enum`（按名称忽略大小写，其次按数值）；`Nullable<T>` 走底层类型。
2. 收口：解析失败 → 返回 `false` + 中文原因（`"数据格式不正确：xxx"`），由 WP-3 汇总为行级错误；捕获 `FormatException / OverflowException / ArgumentException / InvalidCastException`。
3. `SetValue` 单独 `try/catch`（`ArgumentException` → 行级错误"值与列类型不匹配"），不再让绑定异常逃逸成 500。
4. 未识别类型（自定义结构体等）→ 行级错误"该类型未支持"，**不再**静默 `SetValue`。
5. `bool` 语义保留现状（`1/true/是`），但解析失败时明确报错而非静默 `false`。

## 11. WP-7 体积与行数闸门（E8/E9，P2）

**落点**：`SharedKernel/Options/ExcelOptions.cs`（新增，纯 BCL）、`InfrastructureExtensions.cs`、`ExcelImporter.cs`、`ExcelExporter.cs`、`SysUserController.cs`

```csharp
public sealed class ExcelOptions
{
    public const string SectionName = "Excel";
    public int MaxImportRows { get; set; } = 5000;
    public long MaxImportBytes { get; set; } = 10 * 1024 * 1024;
    public int MaxExportRows { get; set; } = 50_000;
    /// <summary>面向用户展示的体积上限文案（控制器与导入器共用，避免两处各写一遍）</summary>
    public string MaxImportBytesText => $"{MaxImportBytes / 1024d / 1024d:0.#}MB";
}
```

1. 装配：`InfrastructureExtensions` 在 `DisplayOptions`（`InfrastructureExtensions.cs:51`）旁 `services.Configure<ExcelOptions>(configuration.GetSection(ExcelOptions.SectionName))`；`ExcelImporter` 构造加 `IOptions<ExcelOptions>`（**仍 Singleton**），`ExcelExporter` 同理（仍 Scoped，因依赖 Scoped `IDictService`）。
2. 导入侧（两层）：
   - **第一层在控制器**：`SysUserController.ImportData` 在 `CopyToAsync` **之前** `if (file.Length > options.MaxImportBytes) throw new ServiceException($"导入文件不能超过 {options.MaxImportBytesText}")`——v1.0 放在 importer 里已经太晚，内存早已被占。
   - **第二层在 importer**：`stream.CanSeek && stream.Length > MaxImportBytes` 再挡一次（防非 HTTP 调用方）。
   - 行数：`WorkbookFactory.Create` 之后、行循环之前 `if (lastRow > MaxImportRows)`（`lastRow` 为 0 基最大行号，数据行数即 `lastRow`，修掉 `lastRow - 1` 的 off-by-one；边界值 `== MaxRows` 允许）。
3. 导出侧：`rows.Count > MaxExportRows` → `ServiceException($"本次导出 {rows.Count} 行，超过单次上限 {MaxExportRows} 行，请缩小筛选范围后重试")`。
4. 两层阈值的关系：100,000 行是"切流式"阈值（触发换 Stream/SXSSF 通道），本方案 50,000 是"保护闸门"；配置可上调，调到 10 万以上前必须先落地流式通道。
5. 不做宿主级 `MultipartBodyLengthLimit` 全局收紧：会误伤头像/OSS 上传，逐端点判断更精确。

## 12. WP-8 文件名时区与命名端口（E10，P3）

**落点**：`SharedKernel/Excel/ExcelFileNames.cs`、新增 `Api.Contracts/Excel/IExcelExportNaming.cs`、新增 `Infrastructure/Excel/ExcelExportNaming.cs`、`InfrastructureExtensions.cs`、12 个控制器

1. `ExcelFileNames` 改纯函数，删除取时钟的方法（由 I7 约束）：
   ```csharp
   public static string Timestamped(string baseName, DateTimeOffset displayNow)
       => $"{baseName}_{displayNow:yyyyMMddHHmmss}";
   ```
2. 新增端口（模块控制器已能引用 `Api.Contracts.Excel`）：
   ```csharp
   public interface IExcelExportNaming
   {
       /// <summary>带时间戳的导出文件名（不含扩展名），时间取 Display:TimeZone</summary>
       string Timestamped(string baseName);
   }
   ```
3. 实现（Scoped）：注入 `TimeProvider` + `IOptions<DisplayOptions>`，`TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), zone)` 后调纯函数；非法时区由 `DisplayOptions.Resolve()` 回退 UTC。
4. 接线：`services.AddScoped<IExcelExportNaming, ExcelExportNaming>()`；10 个系统/监控控制器 + `FlowCategory`/`TestLeave` 注入该端口替换 `ExcelFileNames.TimestampedName`。
5. **统一下载出口（去重）**：新增 `Api.Contracts/Excel/ExcelFile.cs`（`record ExcelFile(byte[] Content, string FileNameWithoutExtension)`，自带 MIME 常量与 `.xlsx` 后缀），12 个控制器统一写：
   ```csharp
   var file = new ExcelFile(content, exportNaming.Timestamped("操作日志"));
   return File(file.Content, ExcelFile.ContentType, file.FileName);
   ```
   由此 **删除 `Api/Excel/ExcelFileResults.cs`**（其 `Xlsx` 与 `TimestampedName` 都成了纯转发），Workflow 模块的两处手写 `FileContentResult` 也一并消失——模块控制器不能引用 `RuoYi.Api`，所以承载件必须放 Contracts。
6. 前端不依赖响应头：`useBlobExport` 用本地 `buildExportFileName` 命名（现有行为保留，避免 CORS 暴露 `Content-Disposition` 的额外配置）；服务端文件名用于直接访问/网关调试。

## 13. WP-9 杂项加固（E11/E12，P3）

1. `SharedKernel/Excel/ExcelSheetNames.Sanitize(name)`：替换 Excel 禁止字符 `\ / ? * [ ] :`（→ `_`）、`Trim`、截断 31 字符、空则 `Sheet1`；`ExcelExporter` 统一走该函数。
2. `ResolveTextAsync` 的 `raw.ToString()` 改 `Convert.ToString(raw, CultureInfo.InvariantCulture)`（WP-1 已含）。
3. 公式单元格：`ReadCellText` 的 `CellType.Formula` 分支按 `CachedFormulaResultType` 取 `StringCellValue`/`NumericCellValue`/`BooleanCellValue`/空，不再落到 `cell.ToString()`。
4. `Order` 治理双层：
   - `ExcelColumnMap` 排序改为 `OrderBy(Order == 0 ? int.MaxValue : Order)`，未声明 `Order` 的列**排最后**（v1.0 只加测试，漏标仍在运行期排到最前，属"门禁挡得住、代码没兜住"）；
   - 新增 `UnitTests/ExcelColumnDeclarationTests.cs` 反射扫描 Contracts + Workflow 程序集：每个 `[ExcelColumn]` 必须 `Order > 0`、同类型内 `Order` 与 `Name` 唯一、`Name` 非空。
5. `DictService` 重复键加固：`GetDictLabelAsync`/`GetDictValueAsync` 的 `ToDictionary` 改 indexer 覆盖写（对齐源端 `LinkedHashMap.put` 语义），消除 `sys_dict_data` 重复 `dict_value` 导致的整次导出 500。
6. `ExcelImportResult.Analysis` 失败明细限 50 条 + `…（共 N 条）` 摘要。

## 14. 测试方案

### 14.1 新增/扩展用例

| 层 | 用例 | 覆盖 |
|---|---|---|
| UnitTests `ExcelExporterTests` | `int+ReadConverterExp` 输出文本、`int+DictType` 输出标签、`bool+ReadConverterExp`、空值单元格、列顺序与表头文案、冻结/筛选/列宽不回归 | E1 |
| 同上 | **19 位雪花 ID 写为文本且可读回原值**、`int` 仍为数值 | E13 |
| 同上 | 字典命中/未命中、`GetAllDictAsync` 调用次数 == 去重类型数、多列共享同字典 | E6 |
| 同上 | `DateFormat` 三形态（默认/仅日期/子集外退化文本）+ `DataFormat` 断言 | E5 |
| 同上 | 时区换算（`Asia/Shanghai` vs UTC）、`[CalendarDate]` 不换算 | I2 |
| 同上 | 导出超行上限文案、`sheetName` 净化（`a/b:c*` → `a_b_c_`） | E9/E11 |
| UnitTests `ExcelImporterTests` | 空白行/空格行跳过、必填列为空 → `Errors` 含行号列名、`0`/`false` 不算空、缺列报错（文件级）、行数超限、流长度超限、**非 Excel/损坏文件 → 业务异常（不 500）**、公式单元格（**XSSF 与 HSSF 两条路径**）、枚举名/枚举数值/Guid/DateOnly/溢出/非法值、**`uint`/`ulong`/`ushort`/`sbyte` 矩阵** | E3/E4/E7/E8/E12 |
| UnitTests `ExcelImportResultTests` | `Analysis` 失败/成功明细 50 条上限 + `…（共 N 条）` 折叠摘要 + `HasFailure` 语义 | E8 截断（§13.6） |
| UnitTests `ExcelValueFormatterTests` | `readConverterExp` 解析边界（空串、`a=b=c`、首尾空白、脏项跳过）、双向映射 | E1 |
| UnitTests `ExcelColumnDeclarationTests` | `Order`/`Name` 声明规范（Contracts + Workflow 程序集） | E11 |
| UnitTests `ExcelExportNamingTests` | `FakeTimeProvider` + `Display:TimeZone=Asia/Shanghai` 与 UTC 相差 8 小时、非法时区回退 UTC、纯函数单测 | E10 |
| UnitTests `ExcelOptionsTests` | 默认值、`MaxImportBytesText`、配置节绑定 | I6 |
| UnitTests `SysUserImportCommandHandlerTests` | 回归既有 4 例 + 新增"Excel 行级错误进入 FailureMessages" | I5 |
| ~~UnitTests 控制器直调~~ → IntegrationTests | **不在 UnitTests 做控制器直调**：`RuoYi.UnitTests` 不引用 `RuoYi.Api`（宿主程序集），为一条断言拉入宿主引用不划算。改为由 `ExcelExportEndpointTests` 走真实请求管道断言 query 绑定（见下一行），覆盖强度更高 | E2/E8 |
| Modules.Workflow.Tests `WorkflowExcelExportTests` | `TestLeaveVo` 导出：`[CalendarDate]` 列不倒时区、字典列出标签 | E5/E6 |
| IntegrationTests `ExcelExportEndpointTests`（`[Trait("Category","RequiresRedis")]`，**不进离线子集**） | `POST /system/user/export?userName=xxx` 返回 `application/vnd...sheet`；`Content-Disposition` 含 `.xlsx`；未匹配关键字对应 0 数据行、精确命中对应 1 数据行（SQLite 预置两条记录，直接证明筛选经 query 生效）；`POST /system/user/importTemplate` 同样为 xlsx 附件 | E2/E10 |
| 前端 vitest `utils/http/__tests__/query.test.ts` | 嵌套 `params[beginTime]` 编码为 `params%5BbeginTime%5D`、数组 `repeat` 展开 | E2 |
| 前端 vitest `api/__tests__/helper.test.ts` | `commonExport` 以 `params`（非 body）传参、带 `paramsSerializer`、`timeout` 已放宽 | E2/E14 |
| 前端 vitest `utils/http/__tests__/export-request.test.ts` | 经真实 alova + `@alova/adapter-axios` + 假 axios，用 axios 的 URL 构建规则（`getUri`）断言**最终 URL** 含 `params%5BbeginTime%5D` 与数组重复键 | E2 |
| DiSmokeTests 扩展 | `IExcelExporter`/`IExcelImporter`/`IExcelExportNaming` 可解析 | 装配 |

### 14.2 门禁命令

```powershell
cd backend
dotnet build RuoYi.Net.slnx
dotnet test tests/RuoYi.ArchTests
dotnet test tests/RuoYi.ContractTests
dotnet test tests/RuoYi.UnitTests
dotnet test tests/RuoYi.Modules.Demo.Tests
dotnet test tests/RuoYi.Modules.Workflow.Tests
dotnet test tests/RuoYi.IntegrationTests --filter "Category!=RequiresRedis"
# 有本机 Redis 时补跑（Export 端到端）：
dotnet test tests/RuoYi.IntegrationTests --filter "FullyQualifiedName~ExcelExportEndpointTests"
# 前端
pnpm lint; pnpm typecheck; pnpm test:unit
```

> ContractTests：本方案不改路由/参数 schema（WP-2 改前端、WP-8 只改构造签名），预期零基线 diff；若实现期误改控制器签名，必须 `./tools/contract-gate.ps1 -UpdateBaseline` 并逐行审查 diff 后再提交。
> 若把 `ExcelExportEndpointTests` 纳入常规离线子集，必须同时改 `backend/tools/gate.ps1` 的 `$offlineFilter`，并在无 Redis 环境用 `--filter "Category!=RequiresRedis"`；否则门禁会在无 Redis 机器上红。
> `pnpm lint` 存在**与本方案无关的既有报错**（`utils/helpers/tree.ts` 非空断言、多处 `perfectionist/sort-imports`），验收口径是"本次触碰的文件零新增 lint 问题"（`pnpm exec eslint <改动文件>` 全绿）；既有债务另行清理，不扩大本次 diff。

## 15. 批次与工作量

| 批次 | 内容 | 出口 | 预估 |
|---|---|---|---|
| B1（正确性） | WP-1（含 E13）、WP-2（含 E14）、WP-3（含 E7 行级错误）、WP-6 + 对应测试 | 裸数字/精度/筛选/空白行/导入报错五类问题闭环 | 2 人日 |
| B2（能力） | WP-4、WP-5 + 测试 | 日期格式与字典性能/健壮性闭环 | 1 人日 |
| B3（防护） | WP-7、WP-8 + 测试 | 体积/行数闸门、文件名一致性 | 1.5 人日 |
| B4（收口） | WP-9、测试补漏、`demoExport` 清理、文档回填 | 六套门禁 + 前端三门禁全绿 | 1 人日 |

依赖关系：WP-5 在 WP-1 之后（同一处 `ResolveTextAsync`）；WP-4 与 WP-5 可并行；WP-7 的 `ExcelOptions` 需先落地再改 `ExcelImporter/Exporter` 构造；WP-3 与 WP-6 同一文件同一提交。

## 16. 风险与对策

| 风险 | 影响 | 对策 |
|---|---|---|
| WP-2 依赖 "alova 不拼 URL、axios 拼 query" 的实现细节 | 升级 alova/adapter 后导出可能再次丢筛选 | 单点改 `commonExport` + 请求层测试锁定最终 URL；逐模块冒烟（用户/角色/岗位/字典/参数/客户端/操作日志/登录日志/请假） |
| WP-3 把 `string` 空串改为 `null` | 依赖 `""` 的展示逻辑 | 已核对 `SysUserImport` 全链路用 `IsNullOrWhiteSpace`；DB 列均可空，CodeFirst 无需调整 |
| WP-3 改为行级收集 | 坏行被"跳过"，若调用方忽略 `Errors` 会静默丢数据 | 控制器在 `HasFailure` 时统一抛 `ServiceException(Analysis)`，不返回"部分成功"；`Total` 含错误行 |
| WP-5 一次性装载字典 | 超大字典内存占用 | 单类型装载常识性可控（< 1 万条）；再扩展另立"分标签查询端口" |
| WP-7 默认上限改变既有预期 | 大导出被拒 | 上限走配置节 `Excel:MaxExportRows`；文案明确"缩小筛选范围"；切流式前不得调到 10 万以上 |
| WP-8 控制器构造签名变化 | DI 解析失败/测试构造报错 | `DiSmokeTests` 补解析断言；12 处机械替换同一提交完成 |
| 日期格式 token 映射不全 | 自定义格式列显示异常 | 子集外退化为文本输出（明确、可预期），不静默错格式 |

## 17. 不做清单（明确边界）

1. **不切 MiniExcel、不新增流式导出通道**：沿用 NPOI；单次超过 10 万行再立项（先做 `Stream` 通道）。
2. **不做 `DictType` 的通用导入反查**：`DictType` 语义保持"仅导出"；导入字典反查仍由用例层（`SysUserImport.ResolveDictValueAsync`）负责。
3. **不改导出为 GET**：保留 POST（与源端、网关分流、操作日志业务类型推导一致）。
4. **不支持多 sheet / 模板样式 / 合并单元格 / 图片**：现有入口无诉求。
5. **不把前端文件名切到服务端下发**：保留本地命名，避免 CORS 暴露头的额外配置面。
6. **不做"部分成功"响应**：导入要么全成功、要么带失败明细的整体失败（与源端语义一致）。
7. **不收紧宿主全局 `MultipartBodyLengthLimit`**：避免误伤头像/OSS 上传。

## 18. 验收标准

- [ ] 操作日志导出「操作类型/状态」为中文标签；任一声明 `DictType`/`ReadConverterExp` 的列不再输出裸数字。
- [ ] 导出的 19 位主键（如日志序号/用户序号）为可完整复制的文本，与库中值逐位一致，不出现科学计数法。
- [ ] 在列表页设置任一筛选（关键字/状态/时间区间）后导出，结果与列表条数一致；导出请求不再因 10 秒超时中断。
- [ ] 下载模板后删除数据行（保留空行）再上传，只处理有效行；必填列为空时报文含行号与列名，且**一次列出全部问题行**。
- [ ] 自定义 `DateFormat` 的列在 Excel 中按该格式显示；`[CalendarDate]` 列不倒时区。
- [ ] 5000 行 × 2 字典列的导出，字典读取调用次数为 2（非 10000）。
- [ ] 超过 `MaxImportRows`/`MaxImportBytes`/`MaxExportRows` 时返回中文业务错误而非 500/OOM；超大文件在拷贝进内存前即被拒绝。
- [ ] 导出文件名时间戳与 `Display:TimeZone` 一致（与页面时间一致，误差 < 1 分钟）。
- [ ] 新增测试全部绿；六套后端门禁 + 前端三门禁全绿。

## 19. v1.0 勘误（复核发现，务必按 v2.0 执行）

| # | v1.0 的说法 | 复核结论 | v2.0 处置 |
|---|---|---|---|
| 1 | "alova 会自己序列化 params，`paramsSerializer` 可用于 POST" | **错**。alova `buildCompletedURL` 是无编码 `k=v` 拼接（数组变 `ids=1,2`，嵌套对象变 `[object Object]`）；真正生效的是 `@alova/adapter-axios` 丢弃 alova 的 URL、改由 axios 用 `paramsSerializer` 拼 query。若不显式传 `paramsSerializer`，POST 导出会得到**未编码**的 query（空格、中文、嵌套全坏） | WP-2 明确"调用点必须显式传 `paramsSerializer`"，并加请求层测试 |
| 2 | "12 个导出端点零改动 / 11 个调用点（system 8 + monitor 2 + leave + demo）" | 端点 12 个成立；前端封装实为 11 个 = system **7** + monitor 2 + leave 1 + demo 1。`SysNotice`/`FlowCategory` 端点无前端调用方；`demo/demo/export` 前端有调用但**后端端点不存在**；另：system 7 中**角色/参数两页 v2.0 只有 api 封装、没有导出按钮**（v2.1 补入口） | §6 修正计数；删除死代码 `demoExport`；v2.1 补角色/参数导出入口 |
| 3 | WP-3 "`Required` 为空直接抛 `ServiceException`" | 与既有 `ExcelImportResult` 的逐行汇总模型冲突，同一文件出现两套报错形态；5000 行需逐行试错 | 改为 `ExcelReadResult.Errors` 行级收集（§7），端口签名同步变更 |
| 4 | WP-7 "`ExcelImporter` 在 `WorkbookFactory.Create` 之前判 `stream.Length`" | 位置太晚：`SysUserController.ImportData` 已把整份文件 `CopyToAsync` 进 `MemoryStream` 并 `ToArray()`，内存早已被占 | 控制器在拷贝前用 `IFormFile.Length` 判（§11），importer 保留第二层 |
| 5 | WP-9 "`Order` 用测试门禁兜住" | 当前 122 处声明全部 `Order > 0`，无实际缺陷；只加测试等于"门禁挡得住、代码没兜住" | 映射层容错（未声明排最后）+ 测试门禁双层（§13） |
| 6 | 集成测试归入"离线" | `POST /system/user/export` 需认证+权限+DB，只能用 `WorkflowE2EHostFactory`（SQLite + 本机 Redis），非离线 | 标 `[Trait("Category","RequiresRedis")]`，不进 `gate.ps1` 离线子集（§14.2） |
| 7 | 未提及导出超时 | 前端 `createAlova({ timeout: 10_000 })`，修好筛选后大数据量导出必超时 | 新增 E14，`commonExport` 单独放宽到 60s |
| 8 | 未提及长整型精度 | 雪花主键 `long` 写数值单元格被 Excel 截断到 15 位有效数字，导出 ID 与库不一致 | 新增 E13/I8（WP-1） |
| 9 | E10 定为 P2 | 前端用本地 `buildExportFileName`，服务端文件名几乎不被用户感知 | 降为 P3，排在最后 |

## 20. 附录：代码改动清单

| 文件 | 变更 |
|---|---|
| `backend/src/RuoYi.SharedKernel/Excel/ExcelFileNames.cs` | 时间戳改纯函数（入参 `DateTimeOffset`），删除取时钟方法 |
| `backend/src/RuoYi.SharedKernel/Excel/ExcelSheetNames.cs` | 新增（sheet 名净化） |
| `backend/src/RuoYi.SharedKernel/Excel/ExcelReadResult.cs` | 新增（`ExcelRowError` + `ExcelReadResult<T>`） |
| `backend/src/RuoYi.SharedKernel/Options/ExcelOptions.cs` | 新增（行数/体积上限 + 展示文案） |
| `backend/src/RuoYi.Api.Contracts/Excel/IExcelExportNaming.cs` | 新增端口 |
| `backend/src/RuoYi.Api.Contracts/Excel/IExcelImporter.cs` | 返回值改 `ExcelReadResult<T>`、加 `CancellationToken` |
| `backend/src/RuoYi.Infrastructure/Excel/ExcelColumnMap.cs` | 未声明 `Order` 排最后；`Name` 空/重复防护 |
| `backend/src/RuoYi.Infrastructure/Excel/ExcelExporter.cs` | 标签化输出、长整型文本、字典批量、日期样式、行数闸门、sheet 净化、InvariantCulture |
| `backend/src/RuoYi.Infrastructure/Excel/ExcelImporter.cs` | 行判定、必填、类型矩阵、行级错误、体积/行数闸门、公式读取 |
| `backend/src/RuoYi.Infrastructure/Excel/ExcelDateFormat.cs` | 新增（.NET → Excel 格式 token 映射） |
| `backend/src/RuoYi.Infrastructure/Excel/ExcelExportNaming.cs` | 新增（展示时区文件名，注入 `TimeProvider`） |
| `backend/src/RuoYi.Infrastructure/InfrastructureExtensions.cs` | 注册 `ExcelOptions`、`IExcelExportNaming` |
| `backend/src/RuoYi.Infrastructure/Dictionaries/DictService.cs` | `ToDictionary` → indexer 覆盖（独立提交） |
| `backend/src/RuoYi.Api.Contracts/Excel/ExcelFile.cs` | 新增（导出文件载荷：MIME + 文件名后缀，跨宿主/模块共用） |
| `backend/hosts/RuoYi.Api/Excel/ExcelFileResults.cs` | **删除**（由 `ExcelFile` + `ControllerBase.File` 取代，原类只剩纯转发） |
| `backend/hosts/RuoYi.Api/Controllers/**`（10 个）、`modules/RuoYi.Modules.Workflow/Controllers/{FlowCategory,TestLeave}Controller.cs` | 注入 `IExcelExportNaming`，统一 `ExcelFile` + `File(...)` 下载出口 |
| `backend/hosts/RuoYi.Api/Controllers/System/SysUserController.cs` | 导入体积在拷贝前拦截（`IOptions<ExcelOptions>`） |
| `backend/src/RuoYi.Application/System/SysUserImport.cs` | 合并 `ExcelReadResult.Errors` 到 `FailureMessages` |
| `frontend/packages/contracts/src/http/query.ts` | 共享 query 序列化器与导出请求配置 |
| `frontend/packages/core/src/runtime/http.ts` | GET/DELETE 复用共享序列化器 |
| `frontend/admin/src/api/helper.ts` | `commonExport` 改 query 传参 + 放宽超时 |
| `frontend/admin/src/views/demo/demo/api/index.ts` | 删除不存在的 `demoExport` |
| `backend/tests/RuoYi.UnitTests/Excel*.cs` | 按 §14.1 拆分与新增 |
| `backend/tests/RuoYi.Modules.Workflow.Tests/WorkflowExcelExportTests.cs` | 新增 |
| `backend/tests/RuoYi.IntegrationTests/ExcelExportEndpointTests.cs` | 新增（`RequiresRedis`） |
| `backend/tests/RuoYi.IntegrationTests/DiSmokeTests.cs` | 补 Excel 三段服务解析断言 |
| `backend/tests/RuoYi.UnitTests/ExcelTestSupport.cs` | 新增（导出器/导入器夹具、工作簿读回与 XML 断言工具） |
| `backend/tests/RuoYi.UnitTests/ExcelImportResultTests.cs` | 新增（`Analysis` 50 条截断与折叠摘要） |
| `frontend/admin/src/**/__tests__/*.test.ts` | 新增 query 序列化、`commonExport` 入参、请求层最终 URL 三组用例 |

## 21. 实施记录（v2.0 落地，2026-11-21）

| 批次 | 状态 | 落地要点 |
|---|---|---|
| B1 正确性 | ✅ | WP-1 标签化 + E13 长整型文本；WP-3 先判空后校验、`ExcelReadResult.Errors` 行级收集（含 E7 类型矩阵）；WP-2/E14 前端 query 传参 + 60s 超时；`SysUserImport` 合并行级错误 |
| B2 能力 | ✅ | WP-4 `ExcelDateFormat` 子集映射 + 每格式一样式；WP-5 每 `DictType` 一次 `GetAllDictAsync` |
| B3 防护 | ✅ | WP-7 `ExcelOptions` + 控制器拷贝前体积拦截 + importer 二次拦截 + `lastRow` off-by-one 修正；WP-8 `IExcelExportNaming` + `ExcelFile` 统一下载出口（`ExcelFileResults` 删除） |
| B4 收口 | ✅ | WP-9 sheet 净化 / InvariantCulture / 公式缓存读 / `Order` 容错 + 声明门禁 / `DictService` indexer 覆盖 / `Analysis` 50 条截断；`demoExport` 死代码删除 |
| 前端 | ✅ | `utils/http/query.ts` 共享序列化器 + `buildExportRequestConfig`（生产与测试共用同一份配置）；`commonExport` 改 query；新增 3 个 vitest 文件（10 例，含请求层最终 URL 断言） |

门禁实测（本机，Redis 可用）：

| 套件 | 结果 |
|---|---|
| `dotnet build RuoYi.Net.slnx` | 0 error（warning 均为既有） |
| ArchTests | 39 通过 |
| ContractTests | 36 通过（零基线 diff） |
| UnitTests | 640 通过（含新增 Excel 6 个文件：Exporter/Importer/ValueFormatter/ColumnDeclaration/ExportNaming/Options + ImportResult，另有 `ExcelTestSupport` 夹具） |
| Modules.Demo.Tests | 22 通过 |
| Modules.Workflow.Tests | 306 通过（含新增 `WorkflowExcelExportTests`） |
| IntegrationTests 离线子集（`tools/gate.ps1` 的 `$offlineFilter`，17 个类） | 163 通过 |
| IntegrationTests `ExcelExportEndpointTests` | 2 通过（Redis 可用，筛选确实生效） |
| 前端 `typecheck` | 通过 |
| 前端 `vitest run` | 47 个文件 / 323 例全通过 |
| 前端 `eslint <改动文件>` | 通过（仓库既有 lint 债务不在本次范围） |

---

## 22. v2.1 复核补记（2026-11-21）

逐条核对 v2.0 的落地结果（代码 / 测试 / 文档三方对账）后发现并修复以下问题：

| # | 类型 | 问题 | 处置 |
|---|---|---|---|
| 1 | **实现缺陷** | `ExcelImporter` 直接 `WorkbookFactory.Create(stream)`：用户上传图片/文本改后缀、或 xlsx 损坏时，NPOI 抛 `IOException`/`POIXMLException` 等未捕获异常，最终 500。方案 I5 明确"流损坏"属文件级问题，必须整体失败。 | 新增 `CreateWorkbook` 收口，统一转 `ServiceException("导入文件无法解析…")`（`OOM`/取消不吞）；补单测 |
| 2 | **实现缺陷** | `TryConvert` 类型矩阵缺 `uint`/`ulong`/`ushort`/`sbyte`，与 §10.1 显式支持列表不符；这些列导入会落到"该类型未支持导入转换"。 | 补齐四种类型 + 参数化单测 |
| 3 | **功能缺口** | 前端 `roleExport`/`configExport` 只有 api 封装、页面无导出按钮（权限码 `system:role:export`/`system:config:export` 已在种子数据中），与 §6.4/§19.2 声称的"system 7 处调用点"不符——后端能力有、前端链条断。 | `views/system/role/role.vue`、`views/system/config/index.vue` 补导出入口（筛选与列表同形状，走 `commonExport`） |
| 4 | **测试缺口** | §1.4 缺口 4 声称 v2.0 已补 `ExcelImportResult.Analysis` 50 条截断用例，实际无任何用例。 | 新增 `UnitTests/ExcelImportResultTests.cs`（4 例） |
| 5 | **测试缺口** | §14.1 要求公式单元格覆盖"HSSF 路径"（HSSF 的 `ToString()` 返回公式文本，是 E12 的真实触发场景），实际只有 XSSF。 | `ExcelImporterTests` 补 HSSF 用例 |
| 6 | **测试缺口** | §1.4 缺口 1 要求"经 `@alova/adapter-axios` + 假 axios 断言最终 URL"，v2.0 只断言了 `commonExport` 的入参，无法发现适配器行为变化。 | 抽出 `buildExportRequestConfig`（生产/测试共用）+ 新增 `utils/http/__tests__/export-request.test.ts`（3 例，断开筛选即红） |
| 7 | **文档偏差** | §8.1 声称 `fff` 属受支持子集（实现与测试均为"退化文本"）；§6.4/§19.2 调用点计数；§21 门禁数字（UnitTests 630、前端 51 文件）。 | 本文已按实测修正 |
| 8 | **文档未同步** | `docs/module-refactor-plan.md` 仍写 `ExcelFileResults` 留在 Api、`TimestampedName` 下沉；`docs/datetime-utc-remediation-plan.md` 仍写"DateFormat 固定 yyyy-MM-dd HH:mm:ss""导出文件名用 UTC"。 | 两份文档按本方案的 `ExcelFile` + `IExcelExportNaming` + 展示时区规则改写 |

> 遗留（不在本次范围，已在 §1.3 登记）：`views/system/dict/type/index-refactor.vue` 为未路由的重复页面且导出不带筛选；`SysNoticeController`/`FlowCategoryController` 导出端点暂无前端调用方。

---

---

## 23. v3.0 导出接入补齐（2026-11-24）

按"组件已具备 Excel/PDF 能力、页面未全部接入"的实际差距，逐场景补齐；仍不新增导出引擎，全部复用 `IExcelExporter / IPdfExporter / IExportNaming` + 前端 `commonExport`。

| 场景 | 改动 |
|---|---|
| 通知公告 | 前端补 `noticeExport` / `noticeExportPdf` 与工具栏入口（后端端点与 `system:notice:export` 种子原已就绪） |
| 流程分类 | 前端补 `categoryExport` 与工具栏入口（`workflow:category:export` 原已就绪） |
| 调度日志 | 新增 `SysJobLogExportVo`、`GetSysJobLogExportQuery` + Handler、`POST /monitor/jobLog/export`、种子按钮 `monitor:jobLog:export`、前端入口；筛选/时间区间与列表一致 |
| Demo 测试单表 | 前端 api 由错误的 `/demo/demo/*` 对齐后端 `/demo/testDemo`；新增 `TestDemoExportVo`、导出 Query/Handler、`export`/`exportPdf` 端点与页面入口 |
| 角色 / 岗位 / 公告 / 单据规则 | 新增 `exportPdf` 端点（复用各自 `:export` 权限与导出 Query），前端入口同步 |
| 前端治理 | 新增 `ExportButton` 组件（api / 文件名 / 权限码 / 筛选参数），替换 13 处手写按钮；`useBlobExport` 改为优先读取响应头 `Content-Disposition`（RFC 5987）文件名，后端不可用时回退本地时间戳 |

补充说明：

- 保留 `useBlobExport` 直用：`role.vue`、`views/system/dict/data/index.vue`、`views/system/dict/type/index.vue` 的导出入口在"更多"下拉菜单中，需要 menu item 级 loading/禁用态，不适合按钮组件。
- `views/system/dict/type/index-refactor.vue` 仍是未路由的重复页面（§22 遗留），本次未治理。
- 操作日志（18 列含长文本）与调度日志（异常堆栈）不提供 PDF：A4 横向可读性差，且 `Pdf:MaxExportRows` 默认 5000（MigraDoc 全量内存渲染）。
- 导出请求改为返回原生响应以读取文件名；失败时后端返回的 JSON 错误体仍由响应拦截器解析并抛业务异常，不会把错误 JSON 当文件下载。
