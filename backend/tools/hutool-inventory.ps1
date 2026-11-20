<#
.SYNOPSIS
    hutool 逐文件销项清单生成器（里程碑 M1 WP1.2 / 方案 §5.9）。

.DESCRIPTION
    扫描 Java 源端主源码的 cn.hutool.* import，按 hutool 类聚合引用文件数，
    与脚本内置的 .NET 替代映射合并，生成 docs/hutool-inventory.md 中标记块的内容：
      - 能力映射表（hutool 类 → .NET 落点 → 状态）
      - 逐文件清单（Java 文件 → 引用到的 hutool 类）
    源端测试代码（src/test）不参与统计；未在映射表中的类会以"未映射"输出并使 -Check 失败。

.PARAMETER JavaRoot
    Java 源端仓库根目录，默认 ..\..\..\RuoYi-Vue-Plus。

.PARAMETER DocPath
    清单文档，默认 docs/hutool-inventory.md。

.PARAMETER Update
    用生成结果重写文档中的标记块（<!-- HUTOOL-INVENTORY:BEGIN/END -->）。

.PARAMETER Check
    校验文档标记块与当前生成结果一致（用于 CI）；不一致退出码 1。

.EXAMPLE
    ./tools/hutool-inventory.ps1 -Update
    ./tools/hutool-inventory.ps1 -Check
#>
param(
    [string]$JavaRoot = (Join-Path $PSScriptRoot '..\..\..\RuoYi-Vue-Plus'),
    [string]$DocPath = (Join-Path $PSScriptRoot '..\..\docs\hutool-inventory.md'),
    [switch]$Update,
    [switch]$Check
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path $JavaRoot)) {
    Write-Host "未找到 Java 源端：$JavaRoot（可用 -JavaRoot 指定）" -ForegroundColor Red
    exit 2
}

# —— hutool 类 → .NET 替代（落点 + 状态）——
# 状态口径：已覆盖 = 有直接等价实现；等价替代 = 能力等价但实现/语义不同（需注意差异）。
$mapping = [ordered]@{
    'cn.hutool.core.util.ObjectUtil' = @('is null / Equals / ?? 运算符（BCL）', '已覆盖')
    'cn.hutool.core.collection.CollUtil' = @('LINQ（Where/Select/Chunk/DistinctBy）', '已覆盖')
    'cn.hutool.core.convert.Convert' = @('Convert.ChangeType / IParsable / 显式映射', '等价替代')
    'cn.hutool.core.util.StrUtil' = @('SharedKernel/Utils/StringUtils', '已覆盖')
    'cn.hutool.core.bean.BeanUtil' = @('Mapperly / 手写显式映射（不引全能拷贝）', '等价替代')
    'cn.hutool.core.lang.tree.Tree' = @('ReadModels 显式树构建', '已覆盖')
    'cn.hutool.core.map.MapUtil' = @('Dictionary / GetValueOrDefault', '已覆盖')
    'cn.hutool.core.util.ArrayUtil' = @('数组 API / LINQ / Array.Empty', '已覆盖')
    'cn.hutool.core.io.IoUtil' = @('Stream / File / CopyToAsync（BCL）', '已覆盖')
    'cn.hutool.http.HttpStatus' = @('SharedKernel/Domain/HttpStatus', '已覆盖')
    'cn.hutool.core.lang.Dict' = @('Dictionary<string,object?> / JsonObject', '已覆盖')
    'cn.hutool.core.util.RandomUtil' = @('RandomNumberGenerator / Random.Shared', '已覆盖')
    'cn.hutool.crypto.digest.BCrypt' = @('Infrastructure/Security/BcryptPasswordService（BCrypt.Net-Next）', '已覆盖')
    'cn.hutool.core.annotation.AnnotationUtil' = @('System.Reflection 特性读取', '已覆盖')
    'cn.hutool.core.thread.ThreadUtil' = @('Task / PeriodicTimer / ThreadPool', '已覆盖')
    'cn.hutool.http.HtmlUtil' = @('WebUtility.HtmlEncode + XssMiddleware', '等价替代')
    'cn.hutool.core.util.IdUtil' = @('SnowflakeId / Guid（Infrastructure/Persistence）', '已覆盖')
    'cn.hutool.core.date.DateUtil' = @('SharedKernel/Utils/DateUtils + TimeProvider', '已覆盖')
    'cn.hutool.core.util.ReUtil' = @('[GeneratedRegex] / Regex', '已覆盖')
    'cn.hutool.http.useragent.UserAgent' = @('Api/Context/HttpClientInfoAccessor（简化规则）', '等价替代')
    'cn.hutool.core.date.DateTime' = @('DateTime / DateTimeOffset', '已覆盖')
    'cn.hutool.crypto.SecureUtil' = @('BouncyCastle（ApiCryptoMiddleware / 字段加密 AOP）', '已覆盖')
    'cn.hutool.extra.mail.MailAccount' = @('SharedKernel/Options/MailOptions', '已覆盖')
    'cn.hutool.extra.spring.SpringUtil' = @('构造注入 / IServiceProvider', '等价替代')
    'cn.hutool.core.util.ReflectUtil' = @('System.Reflection', '已覆盖')
    'cn.hutool.http.useragent.UserAgentUtil' = @('Api/Context/HttpClientInfoAccessor（简化规则）', '等价替代')
    'cn.hutool.core.util.DesensitizedUtil' = @('[Sensitive] + Serialization/SensitiveMasker', '已覆盖')
    'cn.hutool.core.util.ClassLoaderUtil' = @('Assembly / AppContext.BaseDirectory', '已覆盖')
    'cn.hutool.core.net.NetUtil' = @('IPAddress / Dns（BCL）', '已覆盖')
    'cn.hutool.extra.template.TemplateEngine' = @('Application/Tool/Templates/PlaceholderTemplateRenderer', '等价替代')
    'cn.hutool.core.lang.Validator' = @('FluentValidation', '已覆盖')
    'cn.hutool.core.lang.PatternPool' = @('[GeneratedRegex]', '已覆盖')
    'cn.hutool.captcha.generator.CodeGenerator' = @('Api/Captcha/CaptchaCodeGenerator（SkiaSharp）', '已覆盖')
    'cn.hutool.core.exceptions.UtilException' = @('ServiceException / ArgumentException', '等价替代')
    'cn.hutool.captcha.generator.RandomGenerator' = @('Api/Captcha/CaptchaCodeGenerator', '已覆盖')
    'cn.hutool.core.lang.Assert' = @('ArgumentException / FluentValidation', '等价替代')
    'cn.hutool.core.lang.tree.parser.NodeParser' = @('ReadModels 显式树构建', '已覆盖')
    'cn.hutool.crypto.asymmetric.RSA' = @('BouncyCastle（ApiCryptoMiddleware）', '已覆盖')
    'cn.hutool.crypto.asymmetric.SM2' = @('BouncyCastle（EncryptorManager）', '已覆盖')
    'cn.hutool.core.date.BetweenFormatter' = @('WorkflowDuration / DateUtils', '已覆盖')
    'cn.hutool.core.collection.ListUtil' = @('LINQ', '已覆盖')
    'cn.hutool.crypto.SmUtil' = @('BouncyCastle（SM2/SM4）', '已覆盖')
    'cn.hutool.extra.mail.JakartaMail' = @('Infrastructure/Notifications/SmtpEmailSender', '已覆盖')
    'cn.hutool.core.codec.Base64' = @('Convert.ToBase64String / FromBase64String', '已覆盖')
    'cn.hutool.extra.servlet.JakartaServletUtil' = @('HttpContext / IClientInfo', '已覆盖')
    'cn.hutool.crypto.asymmetric.KeyType' = @('BouncyCastle 密钥类型', '已覆盖')
    'cn.hutool.extra.template.engine.freemarker.FreemarkerEngine' = @('PlaceholderTemplateRenderer（零模板引擎）', '等价替代')
    'cn.hutool.extra.template.Template' = @('PlaceholderTemplateRenderer', '等价替代')
    'cn.hutool.extra.template.TemplateConfig' = @('PlaceholderTemplateRenderer', '等价替代')
    'cn.hutool.extra.template.TemplateUtil' = @('PlaceholderTemplateRenderer', '等价替代')
    'cn.hutool.captcha.generator.MathGenerator' = @('Api/Captcha/CaptchaCodeGenerator（math）', '已覆盖')
    'cn.hutool.core.collection.CollectionUtil' = @('LINQ', '已覆盖')
    'cn.hutool.core.util.ZipUtil' = @('System.IO.Compression.ZipArchive（GenZipPacker）', '已覆盖')
    'cn.hutool.core.date.DateUnit' = @('TimeSpan', '已覆盖')
    'cn.hutool.core.lang.RegexPool' = @('[GeneratedRegex]', '已覆盖')
    'cn.hutool.core.lang.tree.TreeNodeConfig' = @('ReadModels 显式树构建', '已覆盖')
    'cn.hutool.core.lang.tree.TreeUtil' = @('ReadModels 显式树构建', '已覆盖')
    'cn.hutool.core.lang.TypeReference' = @('泛型 / JsonSerializer.Deserialize<T>', '已覆盖')
    'cn.hutool.core.lang.Pair' = @('(T1, T2) 元组', '已覆盖')
    'cn.hutool.core.lang.Opt' = @('可空引用类型 / ?. / ??', '已覆盖')
    'cn.hutool.core.text.StrFormatter' = @('字符串插值 / string.Format', '已覆盖')
    'cn.hutool.core.io.resource.ResourceUtil' = @('嵌入资源 / File（BCL）', '已覆盖')
    'cn.hutool.core.io.resource.ClassPathResource' = @('嵌入资源 / File（BCL）', '已覆盖')
    'cn.hutool.core.util.BooleanUtil' = @('bool.TryParse', '已覆盖')
    'cn.hutool.core.util.CharsetUtil' = @('System.Text.Encoding', '已覆盖')
    'cn.hutool.core.io.FileUtil' = @('File / Directory（BCL）', '已覆盖')
    'cn.hutool.core.img.ImgUtil' = @('SkiaSharp（验证码渲染）', '等价替代')
    'cn.hutool.core.util.EnumUtil' = @('Enum.Parse / ToString', '已覆盖')
    'cn.hutool.core.img.GraphicsUtil' = @('SkiaSharp（验证码渲染）', '等价替代')
    'cn.hutool.core.util.NumberUtil' = @('decimal / Math.Round（BCL）', '已覆盖')
    'cn.hutool.core.exceptions.ValidateException' = @('FluentValidation / ServiceException', '已覆盖')
    'cn.hutool.core.date.LocalDateTimeUtil' = @('DateUtils / TimeProvider', '已覆盖')
    'cn.hutool.core.date.DatePattern' = @('常量格式（yyyy-MM-dd HH:mm:ss）', '已覆盖')
    'cn.hutool.captcha.AbstractCaptcha' = @('Api/Captcha（SkiaSharp）', '已覆盖')
}

# —— 扫描：main 源码，import（含 static）——
$files = @(Get-ChildItem $JavaRoot -Recurse -Filter *.java |
    Where-Object { $_.FullName -notmatch '\\src\\test\\' })
$rows = foreach ($file in $files) {
    $text = Get-Content $file.FullName -Raw -Encoding UTF8
    foreach ($match in [regex]::Matches($text, 'import\s+(?:static\s+)?cn\.hutool\.[a-zA-Z0-9_.]+;')) {
        [pscustomobject]@{
            File = $file.FullName.Replace($JavaRoot + '\', '')
            Class = ($match.Value -replace '^import\s+(static\s+)?', '' -replace ';$', '')
        }
    }
}
$rows = @($rows)
# 同引用数按类名升序兜底，保证 -Check 跨运行确定性（文件枚举顺序不影响结果）
$byClass = $rows | Group-Object Class | Sort-Object @{ Expression = 'Count'; Descending = $true }, Name
$fileCount = ($rows | Select-Object -ExpandProperty File -Unique).Count
$classCount = $byClass.Count
$unmapped = @($byClass | Where-Object { -not $mapping.Contains($_.Name) })

# —— 生成标记块 ——
$builder = [System.Text.StringBuilder]::new()
[void]$builder.AppendLine('<!-- HUTOOL-INVENTORY:BEGIN（由 backend/tools/hutool-inventory.ps1 生成，勿手工编辑） -->')
[void]$builder.AppendLine('')
[void]$builder.AppendLine('### 扫描结果')
[void]$builder.AppendLine('')
[void]$builder.AppendLine(('源端主源码（排除 `src/test`）：**{0}** 个文件引用 hutool，**{1}** 处 import，**{2}** 个不同的 hutool 类。' -f $fileCount, $rows.Count, $classCount))
[void]$builder.AppendLine('')
[void]$builder.AppendLine('### 能力映射（按引用文件数降序）')
[void]$builder.AppendLine('')
[void]$builder.AppendLine('| hutool 类 | 文件数 | .NET 替代/落点 | 状态 |')
[void]$builder.AppendLine('|---|---:|---|---|')
foreach ($group in $byClass) {
    $target = $mapping[$group.Name]
    if ($target) {
        [void]$builder.AppendLine(('| `{0}` | {1} | {2} | {3} |' -f $group.Name, $group.Count, $target[0], $target[1]))
    }
    else {
        [void]$builder.AppendLine(('| `{0}` | {1} | （未映射，需人工确认） | 未映射 |' -f $group.Name, $group.Count))
    }
}
[void]$builder.AppendLine('')
[void]$builder.AppendLine('### 逐文件清单')
[void]$builder.AppendLine('')
[void]$builder.AppendLine(('| # | Java 文件 | hutool 类 |' -f $fileCount))
[void]$builder.AppendLine('|---:|---|---|')
$index = 0
foreach ($fileGroup in ($rows | Group-Object File | Sort-Object Name)) {
    $index++
    $classes = ($fileGroup.Group | Select-Object -ExpandProperty Class -Unique | Sort-Object) -join ', '
    [void]$builder.AppendLine(('| {0} | `{1}` | {2} |' -f $index, $fileGroup.Name, $classes))
}
[void]$builder.AppendLine('')
[void]$builder.AppendLine('<!-- HUTOOL-INVENTORY:END -->')
$generated = $builder.ToString().TrimEnd()

if ($Check) {
    if (-not (Test-Path $DocPath)) {
        Write-Host "未找到清单文档：$DocPath" -ForegroundColor Red
        exit 2
    }
    $doc = Get-Content $DocPath -Raw -Encoding UTF8
    $match = [regex]::Match($doc, '<!-- HUTOOL-INVENTORY:BEGIN[\s\S]*?<!-- HUTOOL-INVENTORY:END -->')
    if (-not $match.Success) {
        Write-Host '清单文档缺少 HUTOOL-INVENTORY 标记块，请执行 -Update 生成' -ForegroundColor Red
        exit 1
    }
    if ($match.Value.TrimEnd() -ne $generated) {
        Write-Host 'hutool 清单与 Java 源端不一致，请执行 ./tools/hutool-inventory.ps1 -Update 并审查 diff' -ForegroundColor Red
        exit 1
    }
    Write-Host ("hutool 清单一致：{0} 文件 / {1} imports / {2} 类" -f $fileCount, $rows.Count, $classCount) -ForegroundColor Green
    if ($unmapped.Count -gt 0) {
        Write-Host ("存在未映射类：{0}" -f (($unmapped | ForEach-Object { $_.Name }) -join ', ')) -ForegroundColor Red
        exit 1
    }
    exit 0
}

if ($Update) {
    if (-not (Test-Path $DocPath)) {
        Write-Host "未找到清单文档：$DocPath" -ForegroundColor Red
        exit 2
    }
    $doc = Get-Content $DocPath -Raw -Encoding UTF8
    if ($doc -notmatch '<!-- HUTOOL-INVENTORY:BEGIN') {
        $doc = $doc.TrimEnd() + "`r`n`r`n" + $generated + "`r`n"
    }
    else {
        $doc = [regex]::Replace($doc, '<!-- HUTOOL-INVENTORY:BEGIN[\s\S]*?<!-- HUTOOL-INVENTORY:END -->', { param($m) $generated })
    }
    [System.IO.File]::WriteAllText($DocPath, $doc, [System.Text.UTF8Encoding]::new($false))
    Write-Host ("已更新 {0}：{1} 文件 / {2} imports / {3} 类；未映射 {4} 个" -f $DocPath, $fileCount, $rows.Count, $classCount, $unmapped.Count) -ForegroundColor Green
    exit 0
}

# —— 报告模式 ——
Write-Host $generated
if ($unmapped.Count -gt 0) {
    Write-Host ("`n未映射类：{0}" -f (($unmapped | ForEach-Object { $_.Name }) -join ', ')) -ForegroundColor Red
    exit 1
}
exit 0
