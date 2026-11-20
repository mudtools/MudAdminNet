# hutool 逐文件销项清单（M1 WP1.2）

- 版本：v2.0（2026-11-20，按本地 Java 源端自动生成，替代 v1.0 能力级清单）
- 对应：`docs/dotnet10-migration-plan.md` §5.9 / 里程碑 WP 1.2（源端 hutool 5.8.47）
- Java 源端：`D:\Repos\RuoYi\RuoYi-Vue-Plus`（6.1.0 分支）
- 生成器：`backend/tools/hutool-inventory.ps1`（`-Update` 重写本文件生成块；`-Check` 校验是否与源端同步，可入 CI）

## 1. 结论

- 方案口径的"210 个文件"已对账：Java 全量（含 `src/test`）**210** 个文件引用 hutool，其中**主源码 193 个**
  （`src/test` 17 个不参与迁移）；主源码共 **386 处 import / 74 个 hutool 类**。
- 74 个类**全部**有 .NET 直接等价实现或等价替代，**无缺口**；语义差异集中在 §3 列出的 4 处，均已在对应落点固化用例。
- 引用最集中的是 `ObjectUtil`(73 文件)、`CollUtil`(60)、`Convert`(49)、`StrUtil`(15)、`BeanUtil`(14)，
  在 .NET 侧分别由 BCL 空判/LINQ/显式映射/`StringUtils`/Mapperly 承担，不存在"缺一个工具类导致整模块不可迁"的长尾。

## 2. 生成清单（按 Java 主源码自动统计）

<!-- HUTOOL-INVENTORY:BEGIN（由 backend/tools/hutool-inventory.ps1 生成，勿手工编辑） -->

### 扫描结果

源端主源码（排除 `src/test`）：**193** 个文件引用 hutool，**386** 处 import，**74** 个不同的 hutool 类。

### 能力映射（按引用文件数降序）

| hutool 类 | 文件数 | .NET 替代/落点 | 状态 |
|---|---:|---|---|
| `cn.hutool.core.util.ObjectUtil` | 73 | is null / Equals / ?? 运算符（BCL） | 已覆盖 |
| `cn.hutool.core.collection.CollUtil` | 60 | LINQ（Where/Select/Chunk/DistinctBy） | 已覆盖 |
| `cn.hutool.core.convert.Convert` | 49 | Convert.ChangeType / IParsable / 显式映射 | 等价替代 |
| `cn.hutool.core.util.StrUtil` | 15 | SharedKernel/Utils/StringUtils | 已覆盖 |
| `cn.hutool.core.bean.BeanUtil` | 14 | Mapperly / 手写显式映射（不引全能拷贝） | 等价替代 |
| `cn.hutool.core.lang.tree.Tree` | 14 | ReadModels 显式树构建 | 已覆盖 |
| `cn.hutool.core.map.MapUtil` | 11 | Dictionary / GetValueOrDefault | 已覆盖 |
| `cn.hutool.core.util.ArrayUtil` | 11 | 数组 API / LINQ / Array.Empty | 已覆盖 |
| `cn.hutool.core.io.IoUtil` | 10 | Stream / File / CopyToAsync（BCL） | 已覆盖 |
| `cn.hutool.http.HttpStatus` | 8 | SharedKernel/Domain/HttpStatus | 已覆盖 |
| `cn.hutool.core.lang.Dict` | 7 | Dictionary<string,object?> / JsonObject | 已覆盖 |
| `cn.hutool.core.util.RandomUtil` | 6 | RandomNumberGenerator / Random.Shared | 已覆盖 |
| `cn.hutool.crypto.digest.BCrypt` | 5 | Infrastructure/Security/BcryptPasswordService（BCrypt.Net-Next） | 已覆盖 |
| `cn.hutool.core.annotation.AnnotationUtil` | 5 | System.Reflection 特性读取 | 已覆盖 |
| `cn.hutool.core.thread.ThreadUtil` | 4 | Task / PeriodicTimer / ThreadPool | 已覆盖 |
| `cn.hutool.http.HtmlUtil` | 4 | WebUtility.HtmlEncode + XssMiddleware | 等价替代 |
| `cn.hutool.core.util.IdUtil` | 4 | SnowflakeId / Guid（Infrastructure/Persistence） | 已覆盖 |
| `cn.hutool.core.date.DateUtil` | 4 | SharedKernel/Utils/DateUtils + TimeProvider | 已覆盖 |
| `cn.hutool.core.util.ReUtil` | 3 | [GeneratedRegex] / Regex | 已覆盖 |
| `cn.hutool.http.useragent.UserAgent` | 3 | Api/Context/HttpClientInfoAccessor（简化规则） | 等价替代 |
| `cn.hutool.core.date.DateTime` | 3 | DateTime / DateTimeOffset | 已覆盖 |
| `cn.hutool.crypto.SecureUtil` | 3 | BouncyCastle（ApiCryptoMiddleware / 字段加密 AOP） | 已覆盖 |
| `cn.hutool.extra.mail.MailAccount` | 3 | SharedKernel/Options/MailOptions | 已覆盖 |
| `cn.hutool.extra.spring.SpringUtil` | 3 | 构造注入 / IServiceProvider | 等价替代 |
| `cn.hutool.core.util.ReflectUtil` | 3 | System.Reflection | 已覆盖 |
| `cn.hutool.http.useragent.UserAgentUtil` | 3 | Api/Context/HttpClientInfoAccessor（简化规则） | 等价替代 |
| `cn.hutool.core.util.DesensitizedUtil` | 2 | [Sensitive] + Serialization/SensitiveMasker | 已覆盖 |
| `cn.hutool.core.util.ClassLoaderUtil` | 2 | Assembly / AppContext.BaseDirectory | 已覆盖 |
| `cn.hutool.core.net.NetUtil` | 2 | IPAddress / Dns（BCL） | 已覆盖 |
| `cn.hutool.extra.template.TemplateEngine` | 2 | Application/Tool/Templates/PlaceholderTemplateRenderer | 等价替代 |
| `cn.hutool.core.lang.Validator` | 2 | FluentValidation | 已覆盖 |
| `cn.hutool.core.lang.PatternPool` | 2 | [GeneratedRegex] | 已覆盖 |
| `cn.hutool.captcha.generator.CodeGenerator` | 2 | Api/Captcha/CaptchaCodeGenerator（SkiaSharp） | 已覆盖 |
| `cn.hutool.core.exceptions.UtilException` | 2 | ServiceException / ArgumentException | 等价替代 |
| `cn.hutool.captcha.generator.RandomGenerator` | 2 | Api/Captcha/CaptchaCodeGenerator | 已覆盖 |
| `cn.hutool.core.lang.Assert` | 2 | ArgumentException / FluentValidation | 等价替代 |
| `cn.hutool.core.lang.tree.parser.NodeParser` | 1 | ReadModels 显式树构建 | 已覆盖 |
| `cn.hutool.crypto.asymmetric.RSA` | 1 | BouncyCastle（ApiCryptoMiddleware） | 已覆盖 |
| `cn.hutool.crypto.asymmetric.SM2` | 1 | BouncyCastle（EncryptorManager） | 已覆盖 |
| `cn.hutool.core.date.BetweenFormatter` | 1 | WorkflowDuration / DateUtils | 已覆盖 |
| `cn.hutool.core.collection.ListUtil` | 1 | LINQ | 已覆盖 |
| `cn.hutool.crypto.SmUtil` | 1 | BouncyCastle（SM2/SM4） | 已覆盖 |
| `cn.hutool.extra.mail.JakartaMail` | 1 | Infrastructure/Notifications/SmtpEmailSender | 已覆盖 |
| `cn.hutool.core.codec.Base64` | 1 | Convert.ToBase64String / FromBase64String | 已覆盖 |
| `cn.hutool.extra.servlet.JakartaServletUtil` | 1 | HttpContext / IClientInfo | 已覆盖 |
| `cn.hutool.crypto.asymmetric.KeyType` | 1 | BouncyCastle 密钥类型 | 已覆盖 |
| `cn.hutool.extra.template.engine.freemarker.FreemarkerEngine` | 1 | PlaceholderTemplateRenderer（零模板引擎） | 等价替代 |
| `cn.hutool.extra.template.Template` | 1 | PlaceholderTemplateRenderer | 等价替代 |
| `cn.hutool.extra.template.TemplateConfig` | 1 | PlaceholderTemplateRenderer | 等价替代 |
| `cn.hutool.extra.template.TemplateUtil` | 1 | PlaceholderTemplateRenderer | 等价替代 |
| `cn.hutool.captcha.generator.MathGenerator` | 1 | Api/Captcha/CaptchaCodeGenerator（math） | 已覆盖 |
| `cn.hutool.core.collection.CollectionUtil` | 1 | LINQ | 已覆盖 |
| `cn.hutool.core.util.ZipUtil` | 1 | System.IO.Compression.ZipArchive（GenZipPacker） | 已覆盖 |
| `cn.hutool.core.date.DateUnit` | 1 | TimeSpan | 已覆盖 |
| `cn.hutool.core.lang.RegexPool` | 1 | [GeneratedRegex] | 已覆盖 |
| `cn.hutool.core.lang.tree.TreeNodeConfig` | 1 | ReadModels 显式树构建 | 已覆盖 |
| `cn.hutool.core.lang.tree.TreeUtil` | 1 | ReadModels 显式树构建 | 已覆盖 |
| `cn.hutool.core.lang.TypeReference` | 1 | 泛型 / JsonSerializer.Deserialize<T> | 已覆盖 |
| `cn.hutool.core.lang.Pair` | 1 | (T1, T2) 元组 | 已覆盖 |
| `cn.hutool.core.lang.Opt` | 1 | 可空引用类型 / ?. / ?? | 已覆盖 |
| `cn.hutool.core.text.StrFormatter` | 1 | 字符串插值 / string.Format | 已覆盖 |
| `cn.hutool.core.io.resource.ResourceUtil` | 1 | 嵌入资源 / File（BCL） | 已覆盖 |
| `cn.hutool.core.io.resource.ClassPathResource` | 1 | 嵌入资源 / File（BCL） | 已覆盖 |
| `cn.hutool.core.util.BooleanUtil` | 1 | bool.TryParse | 已覆盖 |
| `cn.hutool.core.util.CharsetUtil` | 1 | System.Text.Encoding | 已覆盖 |
| `cn.hutool.core.io.FileUtil` | 1 | File / Directory（BCL） | 已覆盖 |
| `cn.hutool.core.img.ImgUtil` | 1 | SkiaSharp（验证码渲染） | 等价替代 |
| `cn.hutool.core.util.EnumUtil` | 1 | Enum.Parse / ToString | 已覆盖 |
| `cn.hutool.core.img.GraphicsUtil` | 1 | SkiaSharp（验证码渲染） | 等价替代 |
| `cn.hutool.core.util.NumberUtil` | 1 | decimal / Math.Round（BCL） | 已覆盖 |
| `cn.hutool.core.exceptions.ValidateException` | 1 | FluentValidation / ServiceException | 已覆盖 |
| `cn.hutool.core.date.LocalDateTimeUtil` | 1 | DateUtils / TimeProvider | 已覆盖 |
| `cn.hutool.core.date.DatePattern` | 1 | 常量格式（yyyy-MM-dd HH:mm:ss） | 已覆盖 |
| `cn.hutool.captcha.AbstractCaptcha` | 1 | Api/Captcha（SkiaSharp） | 已覆盖 |

### 逐文件清单

| # | Java 文件 | hutool 类 |
|---:|---|---|
| 1 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-admin\src\main\java\org\dromara\web\controller\AuthController.java` | cn.hutool.core.util.ObjectUtil |
| 2 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-admin\src\main\java\org\dromara\web\controller\CaptchaController.java` | cn.hutool.captcha.generator.CodeGenerator, cn.hutool.captcha.generator.MathGenerator, cn.hutool.captcha.generator.RandomGenerator, cn.hutool.core.util.IdUtil, cn.hutool.core.util.RandomUtil |
| 3 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-admin\src\main\java\org\dromara\web\listener\UserLoginSuccessListener.java` | cn.hutool.http.useragent.UserAgent, cn.hutool.http.useragent.UserAgentUtil |
| 4 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-admin\src\main\java\org\dromara\web\service\IAuthStrategy.java` | cn.hutool.core.util.ObjectUtil |
| 5 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-admin\src\main\java\org\dromara\web\service\impl\EmailAuthStrategy.java` | cn.hutool.core.util.ObjectUtil |
| 6 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-admin\src\main\java\org\dromara\web\service\impl\PasswordAuthStrategy.java` | cn.hutool.core.util.ObjectUtil, cn.hutool.crypto.digest.BCrypt |
| 7 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-admin\src\main\java\org\dromara\web\service\impl\SmsAuthStrategy.java` | cn.hutool.core.util.ObjectUtil |
| 8 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-admin\src\main\java\org\dromara\web\service\impl\SocialAuthStrategy.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.util.ObjectUtil |
| 9 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-admin\src\main\java\org\dromara\web\service\impl\XcxAuthStrategy.java` | cn.hutool.core.util.ObjectUtil |
| 10 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-admin\src\main\java\org\dromara\web\service\SysLoginService.java` | cn.hutool.core.bean.BeanUtil, cn.hutool.core.collection.CollUtil, cn.hutool.core.lang.Opt, cn.hutool.core.util.ObjectUtil |
| 11 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-admin\src\main\java\org\dromara\web\service\SysRegisterService.java` | cn.hutool.crypto.digest.BCrypt |
| 12 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-api\src\main\java\org\dromara\system\api\ConfigService.java` | cn.hutool.core.convert.Convert, cn.hutool.core.lang.Dict |
| 13 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-api\src\main\java\org\dromara\workflow\api\domain\StartProcessDTO.java` | cn.hutool.core.util.ObjectUtil |
| 14 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\constant\RegexConstants.java` | cn.hutool.core.lang.RegexPool |
| 15 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\enums\BusinessStatusEnum.java` | cn.hutool.core.util.StrUtil |
| 16 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\exception\ServiceException.java` | cn.hutool.core.text.StrFormatter |
| 17 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\factory\RegexPatternPoolFactory.java` | cn.hutool.core.lang.PatternPool |
| 18 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\utils\DateUtils.java` | cn.hutool.core.convert.Convert, cn.hutool.core.date.BetweenFormatter, cn.hutool.core.date.DateUnit, cn.hutool.core.date.DateUtil, cn.hutool.core.lang.Assert |
| 19 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\utils\DesensitizedUtils.java` | cn.hutool.core.util.DesensitizedUtil, cn.hutool.core.util.StrUtil |
| 20 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\utils\file\FileUtils.java` | cn.hutool.core.io.FileUtil |
| 21 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\utils\file\MimeTypeUtils.java` | cn.hutool.core.util.StrUtil |
| 22 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\utils\ip\AddressUtils.java` | cn.hutool.http.HtmlUtil |
| 23 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\utils\ip\RegionUtils.java` | cn.hutool.core.io.resource.ResourceUtil |
| 24 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\utils\MapstructUtils.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.map.MapUtil, cn.hutool.core.util.ObjectUtil |
| 25 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\utils\NetUtils.java` | cn.hutool.core.lang.PatternPool, cn.hutool.core.net.NetUtil |
| 26 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\utils\ObjectUtils.java` | cn.hutool.core.util.ObjectUtil |
| 27 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\utils\reflect\AnnotationUtils.java` | cn.hutool.core.annotation.AnnotationUtil, cn.hutool.core.exceptions.UtilException, cn.hutool.core.lang.Dict |
| 28 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\utils\reflect\ReflectUtils.java` | cn.hutool.core.util.ReflectUtil |
| 29 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\utils\regex\RegexUtils.java` | cn.hutool.core.util.ReUtil |
| 30 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\utils\regex\RegexValidator.java` | cn.hutool.core.exceptions.ValidateException, cn.hutool.core.lang.Validator |
| 31 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\utils\ServletUtils.java` | cn.hutool.core.convert.Convert, cn.hutool.core.util.ArrayUtil, cn.hutool.extra.servlet.JakartaServletUtil, cn.hutool.http.HttpStatus |
| 32 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\utils\SpringUtils.java` | cn.hutool.extra.spring.SpringUtil |
| 33 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\utils\sql\SqlUtil.java` | cn.hutool.core.exceptions.UtilException |
| 34 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\utils\StreamUtils.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.map.MapUtil |
| 35 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\utils\StringUtils.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.convert.Convert, cn.hutool.core.lang.Validator, cn.hutool.core.util.StrUtil |
| 36 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\utils\TreeBuildUtils.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.lang.tree.parser.NodeParser, cn.hutool.core.lang.tree.Tree, cn.hutool.core.lang.tree.TreeNodeConfig, cn.hutool.core.lang.tree.TreeUtil, cn.hutool.core.util.StrUtil |
| 37 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\validate\enums\EnumPatternValidator.java` | cn.hutool.core.convert.Convert, cn.hutool.core.util.BooleanUtil |
| 38 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-core\src\main\java\org\dromara\common\core\xss\XssValidator.java` | cn.hutool.core.util.ReUtil, cn.hutool.http.HtmlUtil |
| 39 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-doc\src\main\java\org\dromara\common\doc\core\customizer\ClassTagOperationCustomizer.java` | cn.hutool.core.io.IoUtil |
| 40 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-doc\src\main\java\org\dromara\common\doc\core\resolver\AbstractMetadataJavadocResolver.java` | cn.hutool.core.annotation.AnnotationUtil, cn.hutool.core.util.ClassLoaderUtil |
| 41 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-doc\src\main\java\org\dromara\common\doc\core\resolver\SaTokenAnnotationMetadataJavadocResolver.java` | cn.hutool.core.convert.Convert, cn.hutool.core.util.ClassLoaderUtil |
| 42 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-encrypt\src\main\java\org\dromara\common\encrypt\core\EncryptedFieldProcessor.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.convert.Convert, cn.hutool.core.util.ObjectUtil |
| 43 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-encrypt\src\main\java\org\dromara\common\encrypt\core\EncryptorManager.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.util.ReflectUtil |
| 44 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-encrypt\src\main\java\org\dromara\common\encrypt\filter\CryptoFilter.java` | cn.hutool.core.util.ObjectUtil |
| 45 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-encrypt\src\main\java\org\dromara\common\encrypt\filter\DecryptRequestBodyWrapper.java` | cn.hutool.core.io.IoUtil |
| 46 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-encrypt\src\main\java\org\dromara\common\encrypt\interceptor\MybatisEncryptInterceptor.java` | cn.hutool.core.util.ObjectUtil |
| 47 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-encrypt\src\main\java\org\dromara\common\encrypt\utils\EncryptUtils.java` | cn.hutool.core.codec.Base64, cn.hutool.core.util.ArrayUtil, cn.hutool.core.util.StrUtil, cn.hutool.crypto.asymmetric.KeyType, cn.hutool.crypto.asymmetric.RSA, cn.hutool.crypto.asymmetric.SM2, cn.hutool.crypto.SecureUtil, cn.hutool.crypto.SmUtil |
| 48 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-excel\src\main\java\org\dromara\common\excel\convert\ExcelBigNumberConvert.java` | cn.hutool.core.convert.Convert, cn.hutool.core.util.ObjectUtil |
| 49 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-excel\src\main\java\org\dromara\common\excel\convert\ExcelDictConvert.java` | cn.hutool.core.annotation.AnnotationUtil, cn.hutool.core.convert.Convert, cn.hutool.core.util.ObjectUtil |
| 50 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-excel\src\main\java\org\dromara\common\excel\convert\ExcelEnumConvert.java` | cn.hutool.core.annotation.AnnotationUtil, cn.hutool.core.convert.Convert, cn.hutool.core.util.ObjectUtil |
| 51 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-excel\src\main\java\org\dromara\common\excel\core\CellMergeHandler.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.util.ReflectUtil, cn.hutool.core.util.StrUtil |
| 52 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-excel\src\main\java\org\dromara\common\excel\core\CellMergeStrategy.java` | cn.hutool.core.collection.CollUtil |
| 53 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-excel\src\main\java\org\dromara\common\excel\core\DefaultExcelListener.java` | cn.hutool.core.util.StrUtil |
| 54 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-excel\src\main\java\org\dromara\common\excel\core\DefaultExcelResult.java` | cn.hutool.core.util.StrUtil |
| 55 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-excel\src\main\java\org\dromara\common\excel\core\DropDownOptions.java` | cn.hutool.core.convert.Convert, cn.hutool.core.util.StrUtil |
| 56 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-excel\src\main\java\org\dromara\common\excel\core\ExcelDownHandler.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.convert.Convert, cn.hutool.core.util.ArrayUtil, cn.hutool.core.util.EnumUtil, cn.hutool.core.util.ObjectUtil, cn.hutool.core.util.StrUtil |
| 57 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-excel\src\main\java\org\dromara\common\excel\handler\DataWriteHandler.java` | cn.hutool.core.collection.CollUtil |
| 58 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-excel\src\main\java\org\dromara\common\excel\utils\ExcelBuilder.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.collection.ListUtil, cn.hutool.core.io.resource.ClassPathResource, cn.hutool.core.util.CharsetUtil, cn.hutool.core.util.IdUtil, cn.hutool.core.util.ZipUtil |
| 59 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-json\src\main\java\org\dromara\common\json\handler\CustomDateDeserializer.java` | cn.hutool.core.date.DateTime, cn.hutool.core.date.DateUtil |
| 60 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-json\src\main\java\org\dromara\common\json\handler\CustomLocalDateTimeDeserializer.java` | cn.hutool.core.date.DateTime, cn.hutool.core.date.DateUtil |
| 61 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-json\src\main\java\org\dromara\common\json\utils\JsonUtils.java` | cn.hutool.core.lang.Dict, cn.hutool.core.util.ArrayUtil, cn.hutool.core.util.ObjectUtil |
| 62 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-log\src\main\java\org\dromara\common\log\aspect\LogAspect.java` | cn.hutool.core.map.MapUtil, cn.hutool.core.util.ArrayUtil, cn.hutool.core.util.ObjectUtil |
| 63 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-mail\src\main\java\org\dromara\common\mail\config\MailConfig.java` | cn.hutool.extra.mail.MailAccount |
| 64 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-mail\src\main\java\org\dromara\common\mail\config\properties\MailProperties.java` | cn.hutool.extra.mail.MailAccount |
| 65 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-mail\src\main\java\org\dromara\common\mail\core\MailBuilder.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.io.IoUtil, cn.hutool.core.map.MapUtil, cn.hutool.core.util.ObjectUtil, cn.hutool.core.util.StrUtil, cn.hutool.extra.mail.JakartaMail, cn.hutool.extra.mail.MailAccount |
| 66 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-mybatis\src\main\java\org\dromara\common\mybatis\config\MybatisPlusConfig.java` | cn.hutool.core.net.NetUtil |
| 67 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-mybatis\src\main\java\org\dromara\common\mybatis\core\domain\DataPermissionAccess.java` | cn.hutool.core.collection.CollUtil |
| 68 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-mybatis\src\main\java\org\dromara\common\mybatis\core\mapper\BaseMapperPlus.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.util.ObjectUtil |
| 69 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-mybatis\src\main\java\org\dromara\common\mybatis\core\page\PageQuery.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.util.ObjectUtil |
| 70 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-mybatis\src\main\java\org\dromara\common\mybatis\handler\InjectionMetaObjectHandler.java` | cn.hutool.core.util.ObjectUtil, cn.hutool.http.HttpStatus |
| 71 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-mybatis\src\main\java\org\dromara\common\mybatis\handler\MybatisExceptionHandler.java` | cn.hutool.http.HttpStatus |
| 72 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-mybatis\src\main\java\org\dromara\common\mybatis\handler\PlusDataPermissionHandler.java` | cn.hutool.core.annotation.AnnotationUtil, cn.hutool.core.collection.CollUtil, cn.hutool.core.util.ObjectUtil |
| 73 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-mybatis\src\main\java\org\dromara\common\mybatis\handler\PlusPostInitTableInfoHandler.java` | cn.hutool.core.convert.Convert |
| 74 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-mybatis\src\main\java\org\dromara\common\mybatis\helper\DataBaseHelper.java` | cn.hutool.core.convert.Convert |
| 75 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-mybatis\src\main\java\org\dromara\common\mybatis\helper\DataPermissionHelper.java` | cn.hutool.core.util.ObjectUtil |
| 76 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-mybatis\src\main\java\org\dromara\common\mybatis\helper\DataPermissionIgnoreContext.java` | cn.hutool.core.collection.CollectionUtil, cn.hutool.core.util.ObjectUtil |
| 77 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-mybatis\src\main\java\org\dromara\common\mybatis\interceptor\SqlLogInterceptor.java` | cn.hutool.core.date.DateUtil, cn.hutool.core.util.StrUtil |
| 78 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-oss\src\main\java\org\dromara\common\oss\client\AbstractOssClientImpl.java` | cn.hutool.core.lang.Assert, cn.hutool.core.util.IdUtil |
| 79 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-oss\src\main\java\org\dromara\common\oss\client\OssClient.java` | cn.hutool.core.util.IdUtil |
| 80 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-push\src\main\java\org\dromara\common\push\core\SseEmitterSessionManager.java` | cn.hutool.core.map.MapUtil |
| 81 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-push\src\main\java\org\dromara\common\push\core\WebSocketSessionManager.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.map.MapUtil |
| 82 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-push\src\main\java\org\dromara\common\push\handler\PlusWebSocketHandler.java` | cn.hutool.core.util.ObjectUtil |
| 83 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-push\src\main\java\org\dromara\common\push\listener\MessageTopicListener.java` | cn.hutool.core.collection.CollUtil |
| 84 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-redis\src\main\java\org\dromara\common\redis\aspectj\RepeatSubmitAspect.java` | cn.hutool.core.util.ArrayUtil, cn.hutool.core.util.ObjectUtil, cn.hutool.crypto.SecureUtil |
| 85 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-redis\src\main\java\org\dromara\common\redis\config\Lock4jConfig.java` | cn.hutool.http.HttpStatus |
| 86 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-redis\src\main\java\org\dromara\common\redis\config\RedisConfig.java` | cn.hutool.core.util.ObjectUtil |
| 87 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-redis\src\main\java\org\dromara\common\redis\handler\RedisExceptionHandler.java` | cn.hutool.http.HttpStatus |
| 88 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-redis\src\main\java\org\dromara\common\redis\utils\SequenceUtils.java` | cn.hutool.core.convert.Convert, cn.hutool.core.date.DatePattern |
| 89 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-satoken\src\main\java\org\dromara\common\satoken\core\service\SaPermissionImpl.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.util.ObjectUtil |
| 90 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-satoken\src\main\java\org\dromara\common\satoken\handler\SaTokenExceptionHandler.java` | cn.hutool.http.HttpStatus |
| 91 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-satoken\src\main\java\org\dromara\common\satoken\utils\LoginHelper.java` | cn.hutool.core.convert.Convert, cn.hutool.core.util.ObjectUtil, cn.hutool.http.useragent.UserAgent, cn.hutool.http.useragent.UserAgentUtil |
| 92 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-security\src\main\java\org\dromara\common\security\handler\AllUrlHandler.java` | cn.hutool.core.util.ReUtil |
| 93 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-sensitive\src\main\java\org\dromara\common\sensitive\core\SensitiveStrategy.java` | cn.hutool.core.convert.Convert, cn.hutool.core.util.DesensitizedUtil |
| 94 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-sensitive\src\main\java\org\dromara\common\sensitive\handler\SensitiveJsonFieldProcessor.java` | cn.hutool.core.util.ObjectUtil |
| 95 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-sms\src\main\java\org\dromara\common\sms\handler\SmsExceptionHandler.java` | cn.hutool.http.HttpStatus |
| 96 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-social\src\main\java\org\dromara\common\social\utils\SocialUtils.java` | cn.hutool.core.util.ObjectUtil |
| 97 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-translation\src\main\java\org\dromara\common\translation\core\handler\TranslationJsonFieldProcessor.java` | cn.hutool.core.util.ObjectUtil |
| 98 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-translation\src\main\java\org\dromara\common\translation\core\impl\DeptNameTranslationImpl.java` | cn.hutool.core.convert.Convert |
| 99 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-translation\src\main\java\org\dromara\common\translation\core\impl\NicknameTranslationImpl.java` | cn.hutool.core.convert.Convert |
| 100 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-translation\src\main\java\org\dromara\common\translation\core\impl\OssUrlTranslationImpl.java` | cn.hutool.core.convert.Convert |
| 101 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-translation\src\main\java\org\dromara\common\translation\core\impl\UserNameTranslationImpl.java` | cn.hutool.core.convert.Convert |
| 102 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-translation\src\main\java\org\dromara\common\translation\core\TranslationInterface.java` | cn.hutool.core.convert.Convert |
| 103 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-web\src\main\java\org\dromara\common\web\config\ResourcesConfig.java` | cn.hutool.core.date.DateTime |
| 104 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-web\src\main\java\org\dromara\common\web\core\WaveAndCircleCaptcha.java` | cn.hutool.captcha.AbstractCaptcha, cn.hutool.captcha.generator.CodeGenerator, cn.hutool.captcha.generator.RandomGenerator, cn.hutool.core.img.GraphicsUtil, cn.hutool.core.img.ImgUtil, cn.hutool.core.util.ObjectUtil, cn.hutool.core.util.RandomUtil |
| 105 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-web\src\main\java\org\dromara\common\web\filter\RepeatedlyRequestWrapper.java` | cn.hutool.core.io.IoUtil |
| 106 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-web\src\main\java\org\dromara\common\web\filter\XssHttpServletRequestWrapper.java` | cn.hutool.core.io.IoUtil, cn.hutool.core.map.MapUtil, cn.hutool.core.util.ArrayUtil, cn.hutool.core.util.StrUtil, cn.hutool.http.HtmlUtil |
| 107 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-web\src\main\java\org\dromara\common\web\handler\GlobalExceptionHandler.java` | cn.hutool.core.util.ObjectUtil, cn.hutool.core.util.RandomUtil, cn.hutool.http.HttpStatus |
| 108 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-common\ruoyi-common-web\src\main\java\org\dromara\common\web\interceptor\PlusWebInvokeTimeInterceptor.java` | cn.hutool.core.io.IoUtil, cn.hutool.core.map.MapUtil, cn.hutool.core.util.ObjectUtil |
| 109 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-demo\src\main\java\org\dromara\demo\controller\queue\PriorityQueueController.java` | cn.hutool.core.util.RandomUtil |
| 110 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-demo\src\main\java\org\dromara\demo\controller\RedisCacheController.java` | cn.hutool.core.thread.ThreadUtil |
| 111 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-demo\src\main\java\org\dromara\demo\controller\RedisLockController.java` | cn.hutool.core.thread.ThreadUtil |
| 112 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-demo\src\main\java\org\dromara\demo\controller\TestExcelController.java` | cn.hutool.core.collection.CollUtil |
| 113 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-demo\src\main\java\org\dromara\demo\listener\ExportDemoListener.java` | cn.hutool.core.util.NumberUtil |
| 114 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-demo\src\main\java\org\dromara\demo\service\impl\ExportExcelServiceImpl.java` | cn.hutool.core.util.RandomUtil |
| 115 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-gen\src\main\java\org\dromara\gen\constant\GenConstants.java` | cn.hutool.core.collection.CollUtil |
| 116 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-gen\src\main\java\org\dromara\gen\controller\GenController.java` | cn.hutool.core.convert.Convert, cn.hutool.core.io.IoUtil |
| 117 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-gen\src\main\java\org\dromara\gen\service\GenTableServiceImpl.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.convert.Convert, cn.hutool.core.date.LocalDateTimeUtil, cn.hutool.core.io.IoUtil, cn.hutool.core.lang.Dict, cn.hutool.core.util.ObjectUtil |
| 118 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-gen\src\main\java\org\dromara\gen\util\template\PathNamedTemplate.java` | cn.hutool.extra.template.Template, cn.hutool.extra.template.TemplateEngine |
| 119 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-gen\src\main\java\org\dromara\gen\util\TemplateEngineUtils.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.convert.Convert, cn.hutool.core.lang.Dict, cn.hutool.core.util.ObjectUtil, cn.hutool.extra.template.engine.freemarker.FreemarkerEngine, cn.hutool.extra.template.TemplateConfig, cn.hutool.extra.template.TemplateEngine, cn.hutool.extra.template.TemplateUtil |
| 120 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-job\src\main\java\org\dromara\job\snailjob\TestBroadcastJob.java` | cn.hutool.core.util.RandomUtil |
| 121 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-job\src\main\java\org\dromara\job\snailjob\TestMapJobAnnotation.java` | cn.hutool.core.thread.ThreadUtil, cn.hutool.extra.spring.SpringUtil |
| 122 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-job\src\main\java\org\dromara\job\snailjob\TestMapReduceAnnotation1.java` | cn.hutool.core.thread.ThreadUtil, cn.hutool.extra.spring.SpringUtil |
| 123 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-job\src\main\java\org\dromara\job\snailjob\TestStaticShardingJob.java` | cn.hutool.core.convert.Convert |
| 124 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\controller\monitor\SysUserOnlineController.java` | cn.hutool.core.bean.BeanUtil |
| 125 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\controller\system\SysDeptController.java` | cn.hutool.core.convert.Convert |
| 126 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\controller\system\SysDictDataController.java` | cn.hutool.core.util.ObjectUtil |
| 127 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\controller\system\SysMenuController.java` | cn.hutool.core.lang.tree.Tree |
| 128 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\controller\system\SysPostController.java` | cn.hutool.core.lang.tree.Tree, cn.hutool.core.util.ObjectUtil |
| 129 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\controller\system\SysProfileController.java` | cn.hutool.core.bean.BeanUtil, cn.hutool.crypto.digest.BCrypt |
| 130 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\controller\system\SysRoleController.java` | cn.hutool.core.lang.tree.Tree |
| 131 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\controller\system\SysUserController.java` | cn.hutool.core.lang.tree.Tree, cn.hutool.core.util.ArrayUtil, cn.hutool.core.util.ObjectUtil, cn.hutool.crypto.digest.BCrypt |
| 132 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\event\OnlineUserCleanEvent.java` | cn.hutool.core.collection.CollUtil |
| 133 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\listener\DeptExcelConverter.java` | cn.hutool.core.lang.tree.Tree |
| 134 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\listener\DeptExcelOptions.java` | cn.hutool.core.lang.tree.Tree |
| 135 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\listener\OnlineUserCleanListener.java` | cn.hutool.core.collection.CollUtil |
| 136 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\listener\SysUserImportListener.java` | cn.hutool.core.bean.BeanUtil, cn.hutool.core.util.ObjectUtil, cn.hutool.crypto.digest.BCrypt, cn.hutool.http.HtmlUtil |
| 137 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\mapper\SysMenuMapper.java` | cn.hutool.core.collection.CollUtil |
| 138 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\mapper\SysUserRoleMapper.java` | cn.hutool.core.convert.Convert |
| 139 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\service\impl\SysClientServiceImpl.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.util.ObjectUtil, cn.hutool.crypto.SecureUtil |
| 140 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\service\impl\SysConfigServiceImpl.java` | cn.hutool.core.convert.Convert, cn.hutool.core.lang.Dict, cn.hutool.core.util.ObjectUtil |
| 141 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\service\impl\SysDataScopeServiceImpl.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.convert.Convert, cn.hutool.core.util.ObjectUtil |
| 142 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\service\impl\SysDeptServiceImpl.java` | cn.hutool.core.bean.BeanUtil, cn.hutool.core.collection.CollUtil, cn.hutool.core.convert.Convert, cn.hutool.core.lang.tree.Tree, cn.hutool.core.util.ObjectUtil |
| 143 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\service\impl\SysDictTypeServiceImpl.java` | cn.hutool.core.bean.BeanUtil, cn.hutool.core.collection.CollUtil, cn.hutool.core.util.ObjectUtil |
| 144 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\service\impl\SysLoginInfoServiceImpl.java` | cn.hutool.core.util.ObjectUtil, cn.hutool.http.useragent.UserAgent, cn.hutool.http.useragent.UserAgentUtil |
| 145 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\service\impl\SysMenuServiceImpl.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.lang.tree.Tree, cn.hutool.core.util.ObjectUtil |
| 146 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\service\impl\SysMessageServiceImpl.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.convert.Convert |
| 147 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\service\impl\SysOperLogServiceImpl.java` | cn.hutool.core.util.ArrayUtil |
| 148 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\service\impl\SysOssConfigServiceImpl.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.util.ObjectUtil |
| 149 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\service\impl\SysOssServiceImpl.java` | cn.hutool.core.bean.BeanUtil, cn.hutool.core.convert.Convert, cn.hutool.core.io.IoUtil, cn.hutool.core.util.ObjectUtil |
| 150 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\service\impl\SysPermissionServiceImpl.java` | cn.hutool.core.collection.CollUtil |
| 151 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\service\impl\SysPostServiceImpl.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.util.ObjectUtil |
| 152 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\service\impl\SysRoleServiceImpl.java` | cn.hutool.core.bean.BeanUtil, cn.hutool.core.collection.CollUtil, cn.hutool.core.util.ObjectUtil |
| 153 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\service\impl\SysSensitiveServiceImpl.java` | cn.hutool.core.util.ArrayUtil |
| 154 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\service\impl\SysTaskAssigneeServiceImpl.java` | cn.hutool.core.convert.Convert |
| 155 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\service\impl\SysUserServiceImpl.java` | cn.hutool.core.bean.BeanUtil, cn.hutool.core.collection.CollUtil, cn.hutool.core.convert.Convert, cn.hutool.core.util.ArrayUtil, cn.hutool.core.util.ObjectUtil |
| 156 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\service\ISysDeptService.java` | cn.hutool.core.lang.tree.Tree |
| 157 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-system\src\main\java\org\dromara\system\service\ISysMenuService.java` | cn.hutool.core.lang.tree.Tree |
| 158 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\controller\FlwCategoryController.java` | cn.hutool.core.lang.tree.Tree |
| 159 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\controller\FlwInstanceController.java` | cn.hutool.core.convert.Convert |
| 160 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\domain\bo\StartProcessBo.java` | cn.hutool.core.util.ObjectUtil |
| 161 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\event\WorkflowCopyEvent.java` | cn.hutool.core.collection.CollUtil |
| 162 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\event\WorkflowResultMessageEvent.java` | cn.hutool.core.collection.CollUtil |
| 163 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\event\WorkflowTaskMessageEvent.java` | cn.hutool.core.collection.CollUtil |
| 164 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\listener\WorkflowGlobalListener.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.lang.TypeReference, cn.hutool.core.map.MapUtil, cn.hutool.core.util.ObjectUtil |
| 165 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\listener\WorkflowSideEffectListener.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.convert.Convert |
| 166 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\liteflow\complete\CompleteExecuteComponent.java` | cn.hutool.core.convert.Convert |
| 167 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\liteflow\complete\CompletePrepareComponent.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.util.ObjectUtil |
| 168 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\liteflow\instance\InstanceDeleteEventComponent.java` | cn.hutool.core.util.ObjectUtil |
| 169 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\liteflow\instance\InstanceDeleteExecuteComponent.java` | cn.hutool.core.collection.CollUtil |
| 170 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\liteflow\instance\InstanceDeleteExistsComponent.java` | cn.hutool.core.collection.CollUtil |
| 171 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\liteflow\instance\InstanceDeleteLoadComponent.java` | cn.hutool.core.collection.CollUtil |
| 172 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\liteflow\operation\TaskOpLoadComponent.java` | cn.hutool.core.util.ObjectUtil |
| 173 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\liteflow\operation\TaskOpNeedNotifyComponent.java` | cn.hutool.core.collection.CollUtil |
| 174 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\liteflow\operation\TaskOpNotifyComponent.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.convert.Convert |
| 175 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\liteflow\start\StartExecuteComponent.java` | cn.hutool.core.collection.CollUtil |
| 176 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\liteflow\start\StartExistsComponent.java` | cn.hutool.core.util.ObjectUtil |
| 177 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\liteflow\start\StartPrepareInstanceComponent.java` | cn.hutool.core.convert.Convert, cn.hutool.core.util.ObjectUtil |
| 178 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\liteflow\start\StartResumeComponent.java` | cn.hutool.core.collection.CollUtil |
| 179 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\mapper\FlwInstanceBizExtMapper.java` | cn.hutool.core.util.ObjectUtil |
| 180 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\rule\SpelRuleComponent.java` | cn.hutool.core.util.ObjectUtil |
| 181 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\service\IFlwCategoryService.java` | cn.hutool.core.lang.tree.Tree |
| 182 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\service\impl\CategoryNameTranslationImpl.java` | cn.hutool.core.convert.Convert |
| 183 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\service\impl\FlwCategoryServiceImpl.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.convert.Convert, cn.hutool.core.lang.tree.Tree, cn.hutool.core.util.ObjectUtil |
| 184 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\service\impl\FlwChartExtServiceImpl.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.convert.Convert, cn.hutool.core.util.ObjectUtil |
| 185 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\service\impl\FlwCommonServiceImpl.java` | cn.hutool.core.collection.CollUtil, cn.hutool.core.util.ObjectUtil |
| 186 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\service\impl\FlwDefinitionServiceImpl.java` | cn.hutool.core.bean.BeanUtil, cn.hutool.core.collection.CollUtil, cn.hutool.core.convert.Convert, cn.hutool.core.io.IoUtil |
| 187 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\service\impl\FlwInstanceServiceImpl.java` | cn.hutool.core.bean.BeanUtil, cn.hutool.core.collection.CollUtil, cn.hutool.core.convert.Convert, cn.hutool.core.util.ObjectUtil |
| 188 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\service\impl\FlwNodeExtServiceImpl.java` | cn.hutool.core.convert.Convert, cn.hutool.core.lang.Dict, cn.hutool.core.util.ObjectUtil |
| 189 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\service\impl\FlwSpelServiceImpl.java` | cn.hutool.core.collection.CollUtil |
| 190 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\service\impl\FlwTaskAssigneeServiceImpl.java` | cn.hutool.core.bean.BeanUtil, cn.hutool.core.collection.CollUtil, cn.hutool.core.convert.Convert, cn.hutool.core.lang.Pair, cn.hutool.core.map.MapUtil |
| 191 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\service\impl\FlwTaskServiceImpl.java` | cn.hutool.core.bean.BeanUtil, cn.hutool.core.collection.CollUtil, cn.hutool.core.convert.Convert, cn.hutool.core.util.ObjectUtil |
| 192 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\service\impl\TestLeaveServiceImpl.java` | cn.hutool.core.convert.Convert, cn.hutool.core.map.MapUtil, cn.hutool.core.util.ObjectUtil, cn.hutool.core.util.StrUtil |
| 193 | `D:\Repos\RuoYi\RuoYi-Vue-Plus\ruoyi-modules\ruoyi-workflow\src\main\java\org\dromara\workflow\service\impl\WorkflowServiceImpl.java` | cn.hutool.core.bean.BeanUtil, cn.hutool.core.util.ObjectUtil |

<!-- HUTOOL-INVENTORY:END -->

## 3. 已知语义差异（人工确认，需在代码评审时留意）

| 能力 | 差异 | .NET 侧处置 |
|---|---|---|
| `BeanUtil.copyProperties` | hutool 隐式按名拷贝、忽略 null 策略可选；Mapperly 为编译期显式映射 | 统一用 Mapperly/手写映射，禁止"隐式全字段拷贝"，避免漏字段与类型静默转换 |
| `Convert` | hutool 对 `null`/空串/枚举有宽松默认值 | 显式 `IParsable`/`TryParse` + 校验，非法值返回业务错误而非默认值 |
| `UserAgentUtil` | hutool 内置完整 UA 规则库；本端为常见浏览器/OS 的简化规则 | `HttpClientInfoAccessor` 输出与源端字段名一致；非常见 UA 回落原文截断（≤64 字符） |
| `HtmlUtil`/`EscapeUtil` | hutool 转义范围更宽；本端 XSS 过滤器按 JSON 报文安全边界收敛 | `XssMiddleware` 只清洗危险标签/伪协议、不转义引号，避免破坏 JSON 字段 |

## 4. 复现与门禁

```powershell
cd backend
./tools/hutool-inventory.ps1            # 报告模式（打印生成块，不落盘）
./tools/hutool-inventory.ps1 -Update    # 重写本文件生成块（审查 diff 后提交）
./tools/hutool-inventory.ps1 -Check     # CI：清单与 Java 源端不同步或存在未映射类即失败
```

> 说明：`-Check` 依赖本地 Java 源端路径（默认与 `RuoYi.Net` 同级）；CI 无源端时可跳过，但发布前须在具备源端的
> 环境执行一次。清单是**import 级**销项：某类被替换不等于逐方法语义等价，方法级差异按 §3 口径评审。
