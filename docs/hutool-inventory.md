# hutool 调用销项清单（能力级）

- 版本：v1.0（2026-11-19）
- 对应：`docs/dotnet10-migration-plan.md` §5.9 / 里程碑 WP 1.2（源端 hutool 5.8.47，涉及 210 个文件）
- 结论：**能力级替代已覆盖基础设施与业务用例所需 API；逐文件清单待 Java 侧导出后逐项勾稽**

## 1. 为什么先做"能力级"

源端 Java 代码库不在本仓（本仓为 .NET 重写 + 前端），无法自动枚举 210 个 import 文件。
当前以"源端用到的能力类别"为准建立映射表：只要某能力在 .NET 侧已有等价实现，就算该能力下的文件可销项；
Java 侧把 `hutool` import 清单（文件 + 使用的方法签名）导出后，可在此表上做**逐文件**勾稽，不需要改代码。

## 2. 能力映射表

| hutool 能力 | 源端典型用法 | .NET 替代 | 落点 | 状态 |
|---|---|---|---|---|
| `StrUtil` / `CharSequenceUtil` | 空判、截取、格式化、驼峰转换 | BCL + `StringUtils` | `RuoYi.SharedKernel/Utils/StringUtils.cs` | ✅ |
| `DateUtil` / `LocalDateTimeUtil` | 格式化、加减、区间、解析 | `DateUtils` + `TimeProvider` | `SharedKernel/Utils/DateUtils.cs` | ✅ |
| `IdUtil`（雪花/UUID） | 主键、编号 | Yitter.IdGenerator | `Infrastructure/Persistence`（AOP 生成） | ✅ |
| `BeanUtil` / `CopyOptions` | DTO ↔ 实体拷贝 | 显式映射（Mapperly/手写） | `Application` / `Contracts/Dtos` | ✅（不引全能拷贝，规避语义差异） |
| `CollUtil` / `ListUtil` | 分组、去重、切分 | LINQ + `Chunk/DistinctBy` | BCL | ✅ |
| `MapUtil` | 安全取值、合并 | `WorkflowVariables` 等专用工具 | 各模块 | ✅ |
| `JSONUtil` | JSON 读写 | `System.Text.Json` | 全局 JSON 管线 | ✅ |
| `ObjectUtil` / `Convert` | 类型转换 | `Convert`/`TypeDescriptor` 封装 | `SharedKernel/Utils` | ✅ |
| `BCrypt` | 密码哈希（兼容 `$2a$`） | `IPasswordVerifier`（BCrypt.Net-Next + BouncyCastle 兜底） | `Infrastructure/Security/BcryptPasswordService.cs` | ✅ |
| `SecureUtil`（AES/RSA/SM2/SM4） | 接口加解密、字段加密 | BouncyCastle.Cryptography | `Api/Middleware/ApiCryptoMiddleware.cs`、`Infrastructure/Persistence/Aop` | ✅ |
| `MailUtil`（MailBuilder） | SMTP 发信 | `IEmailSender` + `SmtpEmailSender` | `Infrastructure/Notifications` | ✅（命名不同，能力等价） |
| `HttpUtil` | 出站 HTTP | `IHttpClientFactory` + 弹性管道 | `Infrastructure/Integration/*` | ✅ |
| `FileUtil` / `IoUtil` | 文件读写、流拷贝 | BCL `File`/`Stream` + OSS 端口 | `Infrastructure/Storage` | ✅ |
| `ZipUtil` | 代码生成打包下载 | `ZipArchive` | `Application/Tool/GenZipPacker` | ✅ |
| `ReflectUtil` | 反射取字段/调用 | `System.Reflection` 封装 | `Infrastructure`（SpEL Bean 调用等） | ✅ |
| `RegexUtil` | 校验、抽取 | `[GeneratedRegex]` | 各 Validator/中间件 | ✅ |
| `ServletUtil` / `IpUtil` | 取客户端 IP、UA 解析 | `IClientInfo` + `UserAgentParser` | `Api/Context`、`Infrastructure/Integration` | ✅ |
| `AddressUtils`（hutool 外的同栈工具） | IP 归属地 | `IIpLocationService` + ip2region xdb | `Infrastructure/Integration/IpLocation` | ✅ |
| `CaptchaUtil` | 图形验证码 | SkiaSharp 生成 | `Api/Captcha` | ✅ |
| `CronUtil` | Cron 解析 | Quartz `CronExpression` | `Infrastructure/Scheduling` | ✅ |
| `TemplateEngine`（FreeMarker 相关） | 代码生成模板 | 自研 `PlaceholderTemplateRenderer` | `Application/Tool/Templates` | ✅（不引模板引擎） |
| `ExcelUtil`（EasyExcel 系） | 导入导出 | NPOI + Attribute 映射层 | `Infrastructure/Excel` | ✅（MiniExcel 备选见下） |
| `TreeUtil` | 部门/菜单树 | 各 ReadModel 内显式构建 | `Infrastructure/ReadModels` | ✅ |
| `PinyinUtil` / `QrCodeUtil` / `WordUtil` | 源端无调用或仅演示 | 未实现 | — | ⏸ 源端未使用（如确认有调用再补） |
| `BloomFilter` / `Trie` 等高级结构 | 源端未使用 | 未实现 | — | ⏸ |

## 3. 待办（需要 Java 侧输入）

1. 导出 `hutool` import 清单：`文件路径 → 使用的方法`（210 行左右）；
2. 用本表做逐文件勾稽，未被映射表覆盖的能力按上表新增行；
3. 勾稽结果回填本文件 `§4 逐文件清单`（导出后追加），作为 WP 1.2 的最终交付出入库。

## 4. 逐文件清单

> 待 Java 侧导出后追加（当前为空，不代表无调用，只代表尚未逐文件核对）。
