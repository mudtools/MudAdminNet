# Excel 大文件路径决策（NPOI vs MiniExcel）

> **修订（2026-11-23）**：基础设施拆分已落地，文中"RuoYi.Infrastructure/xxx、类型位于 Infrastructure 目录"等路径为拆分前快照；现行程序集边界与类型归属以 [infrastructure-decomposition-plan.md](./infrastructure-decomposition-plan.md) 为准（Persistence.FreeSql / Caching.Redis / Documents / Identity / Ai / Platform / Infrastructure.Abstractions / 组合根）。

- 版本：v1.0（2026-11-19）
- 对应：`docs/dotnet10-migration-plan.md` §5.5 / §7.2（MiniExcel 备选）、里程碑 M0 WP 0.5（导出准则：内存实测决策落档）
- 现状：**主路径 NPOI 已落地；MiniExcel 仅入 CPM（`Directory.Packages.props` 1.47.1），尚未启用**

## 1. 当前实现

| 能力 | 实现 | 落点 |
|---|---|---|
| Attribute 映射层 | `[ExcelColumn]`/字典/日期/枚举/必填等特性 → 列模型 | `RuoYi.Documents/Excel/ExcelExporter.cs`、`Api.Contracts/Documents/Excel` |
| 导出 | NPOI `XSSFWorkbook`，表头样式 + 类型格式化 | 同上 |
| 导入 | NPOI 行遍历 + 表头定位 + 单元格类型归一 | 同上 |
| 流式（HTTP） | 导出结果以 `byte[]`/`FileContentResult` 返回 | `Api` 控制器 |

## 2. 决策规则（触发即切）

| 场景 | 阈值 | 动作 |
|---|---|---|
| 导出 | 单次行数 > **100,000** 或列数 × 行数 > 5,000,000 单元格 | 该导出端点改 MiniExcel 流式写（`IExcelExportService` 增加 stream 通道） |
| 导入 | 单文件行数 > **50,000** | 改 MiniExcel `QueryAsync` 逐行读取，配合分片校验 |
| 常驻内存 | 进程 RSS 增量 > 300MB 或触发 GC 频繁（Gen2 > 10/min） | 同上两条，优先导入侧 |

阈值依据：NPOI `XSSFWorkbook` 全量在内存构建，经验上 ~1M 单元格/300MB 量级；超过后收益不足以抵消 OOM 风险。

## 3. 未完成事项（阻塞项）

1. **缺目标环境内存基线**：M0 WP 0.5 要求"导出 10 万行 / 导入 5 万行"实测 RSS 与耗时，当前仓库无该报告；
2. **缺 `IExcelExportService` 的流式写入通道**：现导出返回 `byte[]`，切 MiniExcel 前需先落地 `Stream` 版本接口；
3. 启用前需要在 `RuoYi.Infrastructure.Excel` 增加 MiniExcel 分支（按行数阈值路由），并用源端 TestExcel 样本做字段级 diff。

## 4. 结论

- **当前不启用 MiniExcel**：现有业务导出（用户/角色/字典/日志/工作流分类）规模远低于阈值，NPOI 路径已验证可用；
- **启用条件明确**：满足 §2 任一阈值 → 先做流式接口，再接 MiniExcel，并以字段级 diff 回归；
- 该决策在 M0/M4 Gate 中记为"已决策、待实测复核"。
