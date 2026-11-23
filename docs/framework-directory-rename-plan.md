# framework 目录改名方案

## 目标与决策

- `backend/src` 更名为 `backend/framework`。
- 命名依据：该目录同时容纳 5 个核心层程序集（SharedKernel / Api.Contracts / Domain / Application / Infrastructure.Abstractions）、6 个适配器（Persistence.FreeSql / Caching.Redis / Documents / Identity / Ai / Platform）与 1 个组合根（Infrastructure），不是纯"核心层"；`framework` 表达"宿主之下、模块共用的框架与适配器程序集"，与 `modules/`、`hosts/`、`workers/` 的角色化顶层目录对齐。
- 非目标：本次不拆分 `adapters/` 与 `core/` 二级目录；`docs/` 下历史方案文档中的 `backend/src` 路径冻结不改（历史记录，文内路径按当时状态理解）。

## 改动清单

| 面 | 内容 |
| --- | --- |
| 目录 | `git mv backend/src backend/framework` |
| 解决方案 | `backend/RuoYi.Net.slnx`：目录名 `/src/` → `/framework/`，12 条 Project Path |
| 项目引用 | 13 个 csproj 共 39 条 `..\..\src\` → `..\..\framework\`（hosts 1 / modules 2 / workers 1 / tests 5 / tools 4；src 内部相对引用不受影响） |
| 架构门禁 | `ConfigConsumptionArchitectureTests`、`DateTimeArchitectureTests`、`IdentifierNamingArchitectureTests`、`SchedulingConfigArchitectureTests` 中硬编码的 `src` 路径字面量 |
| 代码生成 | `GenTemplates.ProjectModel` 生成的模块 csproj 中 3 条 `../../src/` 引用 |
| 脚本 | `publish.bat` 的 api 发布路径：原指向已迁走的 `src\RuoYi.Api`（b447b21 起脚本即失效），一并修正到 `hosts\RuoYi.Api` |
| 文档 | `backend/README.md` 目录树、`backend/AGENTS.md` 解决方案结构、根 `AGENTS.md` 中对 `src/` 的措辞 |
| 新增守卫 | `ArchTests.DirectoryLayoutArchitectureTests`（见下） |

## 目录布局守卫规则

1. `backend/framework` 存在，且 `backend/src` 不存在。
2. `backend` 下所有 `*.csproj` / `*.slnx` / `*.props` 不得再出现 `src/RuoYi.*` 或 `src\RuoYi.*` 形式的项目路径。
3. `GenTemplates.ProjectModel` 不得再生成 `../../src/` 形式的引用（防止改名后新生成模块再次引入旧路径）。

## 验收要求

- `dotnet build RuoYi.Net.slnx` 0 error。
- ArchTests / ContractTests / UnitTests / Modules.Demo.Tests / Modules.Workflow.Tests / 离线 IntegrationTests 全绿。
- 模板有改动，必须跑 `tools/GenCompileSmoke` 验证生成产物可编译。
