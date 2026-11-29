# MudAdmin.Net 更新日志

> 当前版本 `1.0.0`：Java RuoYi-Vue-Plus 的 .NET 10 + Vue 3 全量重写版。文档见 [mudtools.cn](https://www.mudtools.cn/)。

## 后端能力（.NET 10）

### 架构基础

- `DDD + CQRS`：写侧 Command/Handler、读侧 Query 直出（FreeSql `ISelect` → DTO），Mediator 源生成器自动发现 Handler
- 严格分层并由架构门禁守护：`SharedKernel` / `Api.Contracts` / `Domain` / `Application` / `Infrastructure.Abstractions` 抽象 + 6 个适配器 + 组合根，依赖方向违规即测试失败
- 模块化纵向切片：`modules/MudAdmin.Modules.*` 只允许依赖契约与抽象程序集，宿主三处接线即可挂载；现有 Workflow、AI 知识库、Demo 三个模块
- 事务：唯一的 `ITransactionalCommand` 管道开关，聚合事件走发件箱/收件箱，跨节点至少一次投递 + 幂等消费
- 持久化：FreeSql 显式实体映射 + CodeFirst 自动同步表结构，支持多数据库方言与读写分离，更新一律乐观锁 CAS

### 系统管理与安全

- 用户、角色、岗位、部门、菜单、字典、参数、公告、文件存储：菜单/按钮/数据权限三级授权，写操作自动叠加数据权限
- JWT + Redis 会话双重校验，refresh 单次使用即轮换，BCrypt 兼容 Java 端存量哈希，支持第三方社交登录
- 接口加解密（RSA 交换 AES 密钥）、XSS 过滤、端点限流、防重复提交、clientid 校验、`[Sensitive]` 字段脱敏
- 操作日志、登录日志、在线用户、缓存治理；写操作与新业务 GET 均要求动作级 `[OperLog]`
- 多语言：`[Translation]` 在响应写出前批量回填字典/用户/部门/文件等 ID 类字段，带正负缓存与精确失效

### 调度、推送与集成

- Quartz 双宿主：Api 只做调度管理、JobWorker 只做执行；支持 RAMJobStore / AdoJobStore、RabbitMQ 跨实例广播、重试策略、MapReduce、实例注册表，调度日志自动落库并按保留期清理
- 站内消息 `SSE + Redis Pub/Sub` 跨节点推送：同标识重连幂等替换、多标签并存、心跳期复验会话，登出与强踢走撤销广播
- 文档能力统一入口：Excel 导入导出、Word、PDF
- 集成能力：MQTT 客户端、IP 归属地离线解析（xdb）、对象存储 OSS、邮件与短信

### 业务模块

- 工作流（warm-flow 移植）：分类、定义、流程设计器、办理/退回/拿回、加签减签、转办改派、跳转与复活、网关展开汇聚、子流程、事件等待与边界事件、超时提醒/自动审批、抄送、SpEL 命名 Bean、在线表单与表单规则、流程发起范围授权
- AI 助手：Microsoft Agent Framework + Microsoft.Extensions.AI + MCP（服务端与客户端双角色），覆盖模型、提示词、工具、会话、用量与知识库，支持多模态附件
- 代码生成 `/tool/gen`：模板产物直接落在模块范式上，拷入即可编译运行（含生成物编译冒烟门禁）

### 安装与运维

- 安装向导 `/install`：连接探测后写入安装配置并热加载，Api 无需重启即可生效
- 种子数据单一来源（C# 声明）：启动自动缺补，模块裁剪后停用其菜单而非删除，演示数据独立入口且永不自动复活
- 可观测：OpenTelemetry 指标与链路、Serilog 日志自动附加 TraceId，`/health` 存活探针与 `/health/ready` 就绪探针

## 前端能力（Vue 3）

### 三端一体

- pnpm workspace 三端：管理端 `@mud/admin-web`、业务工作台 `@mud/biz-web`、移动端 `@mud/mobile-app`（Vant + Capacitor，同一套代码产出 H5 与原生包）
- 共享包 `contracts` / `core` / `foundation` / `stores` / `styles` / `ui` / `shell` / `workflow` / `mobile-ui`，依赖边界由脚本门禁（移动端不得引入 PC 组件库）
- 统一请求实现（alova + axios 适配），令牌按 namespace 隔离，客户端加密与 SSE 推送共用同一通道

### 管理端

- 基于 Vben 5.7 单仓重构：移除 shadcn 等 headless 组件库，改用 antdv-next + Tailwind CSS v4，设计令牌由组件库派生
- 去掉二次封装层：原生表单与 vxe-table 表格替代 `useVbenForm` / `useVbenVxeGrid`，搜索表单同样原生实现
- 业务组件齐备：流程设计器、表单设计器（form-create）、图表、富文本、JSON 编辑器、图片裁剪、代码高亮
- 菜单与路由由后端菜单动态生成，配套标签页、锁屏、暗色主题、国际化与偏好设置

## 工程与性能

- 纯 Vite 构建，去掉 turbo 与大量冗余依赖：安装依赖耗时约为原来的一半，构建自测由 24s 降到 8s 内
- 首屏 gzip 资源约 1.2M：6M 带宽服务器首屏约 1.2s，3M 带宽约 2.2s
- 门禁齐全：后端 ArchTests / ContractTests / UnitTests / 模块测试 / 离线集成测试；前端 lint + typecheck + test:unit + 边界检查

## 说明

- 技术栈：后端 .NET 10、FreeSql、Mediator、Quartz.NET、Redis、SSE；前端 Vue 3、TypeScript、antdv-next、Tailwind CSS v4、alova
- 仓库地址：<https://gitee.com/mudtools/RuoYiPlusNet>；使用文档：<https://www.mudtools.cn/>
