# MudAdmin.UnitTests

按「生产程序集 → 生产子目录」归档：测试所在位置与被测代码位置一一对应，新增用例时不需要重新讨论归属。

| 目录                | 覆盖能力                                                         | 对应生产代码                                            |
| ------------------- | ---------------------------------------------------------------- | ------------------------------------------------------- |
| `Ai/`               | 对话编排、模型与推理、记忆、检索、工具、技能治理、配额与用量     | `MudAdmin.AI/**`                                        |
| `Documents/`        | 文档抽取与 OCR、PDF、Excel 导出、文档生成                        | `MudAdmin.Documents/**`                                 |
| `SharedKernel/`     | 领域基元、Excel、安全、日志、序列化、单号模板、通用工具          | `MudAdmin.SharedKernel/**`                              |
| `Identity/`         | 登录策略、令牌、会话、社交登录                                   | `MudAdmin.Identity/**`                                  |
| `Persistence/`      | 工作单元与事务、出箱/入箱、数据权限、索引与映射、AOP 与 ID       | `MudAdmin.Persistence.FreeSql/**`                       |
| `Caching/`          | Redis 连接与重载、分布式缓存、限流、Pub/Sub                      | `MudAdmin.Caching.Redis/**`                             |
| `Platform/`         | 调度、健康检查与实例注册、外部集成、推送/短信、翻译              | `MudAdmin.Platform*`、`MudAdmin.Platform.Scheduling`    |
| `SystemManagement/` | 系统管理业务：RBAC、菜单、字典/参数、消息、日志、单号、OSS、监控 | `MudAdmin.Application/System`、`MudAdmin.Domain/System` |
| `Configuration/`    | 配置一致性校验与配置文件扩展                                     | `MudAdmin.Hosting` 配置                                 |
| `Install/`          | 安装向导、种子数据与启动同步                                     | `MudAdmin.Infrastructure/Install`                       |
| `Generation/`       | 代码生成                                                         | `MudAdmin.Application` 代码生成                         |
| `Testing/`          | 测试桩与共享基元，**不放用例**                                   | —                                                       |

## 约定

- 一文件一 `public` 测试类，文件名 = 类名；共享的假实现放 `Testing/`。
- 命名空间 = `MudAdmin.UnitTests.<目录路径>`，不得出现 `MudAdmin.UnitTests.System` —— 它会在所有测试文件里遮蔽全局 `System`，导致 `using System.*` 解析失败，因此系统管理用 `SystemManagement`。
- 用例名与断言文案保持中文；辅助类不写 `[Fact]`，靠 `Testing/` 目录与生产测试区分。
