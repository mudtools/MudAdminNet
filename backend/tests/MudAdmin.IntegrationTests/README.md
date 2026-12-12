# MudAdmin.IntegrationTests

按被测管线/组件归档。全部用例都带 `[Trait("Category", ...)]`：`Component`（离线，Fast 门禁执行）、`E2E`、`Performance`。

| 目录 | 覆盖能力 | 分类 |
| --- | --- | --- |
| `Web/` | MVC 管道与中间件：接口加密、客户端校验、当前用户作用域、转发头、JSON/时间管线、防重提交、本地化、可观测、操作日志、管道性能 | Component + Performance |
| `Sse/` | SSE 推送、连接生命周期、会话并发 | Component |
| `Sensitive/` | 敏感词管线、改写、规则缓存、AI 内容脱敏、端到端与性能 | Component + E2E + Performance |
| `Auth/` | 认证装配、权限过滤器、登录欢迎、验证码 | Component |
| `Workers/` | 容器冒烟与宿主装配（Api / Job / Ai / 合并执行端） | Component |
| `Ai/` | 工具目录、技能包目录 | Component |
| `Workflow/` | 工作流端到端 | E2E |
| `Translation/` | 翻译结果过滤、回填、遍历 | Component |
| `Business/` | 单号并发、Excel 导出端点、OSS 端点 | E2E（单号并发另有 Component） |
| `Messaging/` | RabbitMQ 广播 | E2E |
| `Transactions/` | 事务作用域 | E2E |
| `Testing/` | 共享 E2E 宿主工厂，**不放用例** | — |

## 约定

- 每个测试类必须带 `[Trait("Category", ...)]`，否则 `MudAdmin.ArchTests.TestSuiteManifestArchitectureTests` 会红。
- 命名空间 = `MudAdmin.IntegrationTests.<目录>`；不要用 `System` 作目录名（会遮蔽全局 `System`）。
- `xunit.runner.json` 关闭集合并行（FreeSql 实体映射是进程级静态快照），不要改。
