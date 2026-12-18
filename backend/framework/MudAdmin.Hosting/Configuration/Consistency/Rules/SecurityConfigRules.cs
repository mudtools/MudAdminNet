using System.Text;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Hosting.Configuration.Consistency.Rules;

/// <summary>
/// 安全配置一致性：字段加密算法与密钥口径、导出闸门（PDF/Excel 行数上限）。
/// </summary>
internal sealed class SecurityConfigRules : IConfigConsistencyRule
{
    public IReadOnlyList<ConfigIssue> Evaluate(ConfigCheckContext context)
    {
        var issues = new List<ConfigIssue>();

        // 字段加密：Api/JobWorker 共用同一配置；只按默认算法校验其必需密钥，避免 RSA/SM2 被误要求 AES 密钥。
        //    显式 AES 标注字段在写入时另做 fail-closed 校验，防止 Encryption:Enabled=false 时明文落库。
        if (context.GetValue("Encryption:Enabled", false))
        {
            var rawAlgorithm = context.Get("Encryption:Algorithm");
            var algorithm = new EncryptionOptions().Algorithm;
            var validAlgorithm = true;
            if (!string.IsNullOrWhiteSpace(rawAlgorithm))
            {
                // 按枚举名解析并拒绝数字形态：非法值否则会落到非对称分支或静默通过
                var trimmed = rawAlgorithm.Trim();
                if (int.TryParse(trimmed, out _)
                    || !Enum.TryParse<EncryptAlgorithm>(trimmed, ignoreCase: true, out var parsed)
                    || !Enum.IsDefined(parsed))
                {
                    issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                        $"Encryption:Algorithm={rawAlgorithm} 非法：只接受 AES、SM4、RSA、SM2、Base64、Default"));
                    validAlgorithm = false;
                }
                else
                {
                    algorithm = parsed;
                }
            }

            if (validAlgorithm)
            {
                if (algorithm is EncryptAlgorithm.Default or EncryptAlgorithm.Base64)
                {
                    issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                        "Encryption:Enabled=true 但默认算法为 Base64（仅编码，无机密性）：敏感字段请改用 AES/SM4 并注入 Encryption:Password"));
                }

                if ((algorithm is EncryptAlgorithm.Rsa or EncryptAlgorithm.Sm2)
                    && (string.IsNullOrWhiteSpace(context.Get("Encryption:PublicKey"))
                        || string.IsNullOrWhiteSpace(context.Get("Encryption:PrivateKey"))))
                {
                    issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                        $"Encryption:Algorithm={algorithm} 时必须同时配置 Encryption:PublicKey 与 Encryption:PrivateKey"));
                }

                var password = context.Get("Encryption:Password");
                if (string.IsNullOrWhiteSpace(password))
                {
                    // 对称算法本身依赖 Password；RSA/SM2 下 sys_ai_model.api_key 等 [EncryptField(Aes)]
                    // 固定字段同样依赖它，缺失会在首次写入抛"AES 需要传入秘钥信息"
                    issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                        algorithm is EncryptAlgorithm.Rsa or EncryptAlgorithm.Sm2
                            ? "Encryption:Enabled=true 但 Encryption:Password 为空：sys_ai_model.api_key 等 [EncryptField(Aes)] 字段无法加密（首次写入抛\"AES 需要传入秘钥信息\"）；" +
                              "本地请使用 appsettings.Shared.Development.json 的开发口令，生产由环境变量 Encryption__Password 注入（16/24/32 位）"
                            : "Encryption:Enabled=true 但 Encryption:Password 为空：当前对称算法或 AES 标注字段无法加解密，请由 Api/JobWorker 同时注入 Encryption__Password"));
                }
                else if (algorithm is not (EncryptAlgorithm.Rsa or EncryptAlgorithm.Sm2))
                {
                    var keyBytes = Encoding.UTF8.GetByteCount(password);
                    var validLength = algorithm == EncryptAlgorithm.Sm4
                        ? keyBytes == 16
                        : keyBytes is 16 or 24 or 32;
                    if (!validLength)
                    {
                        var requirement = algorithm == EncryptAlgorithm.Sm4
                            ? "16 字节"
                            : "16/24/32 字节";
                        issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                            $"Encryption:Password 的 UTF-8 长度必须为 {requirement}（当前 {keyBytes} 字节），否则对称字段会在首次使用时失败"));
                    }
                }
            }
        }
        // XSS 清洗上限：不在此处与 Excel:MaxImportBytes 比较——导入是 multipart（本就不清洗），
        //    两者比较会在默认配置下永久告警（误报）。超限行为由 XssMiddleware 的按路径采样告警揭示。

        // 导出闸门：PDF 上限被 Excel 上限静默钳制（取较小者），配大了不生效也不报错
        var pdfRows = context.GetValue("Pdf:MaxExportRows", new PdfOptions().MaxExportRows);
        var excelRows = context.GetValue("Excel:MaxExportRows", new ExcelOptions().MaxExportRows);
        if (pdfRows > excelRows)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                $"Pdf:MaxExportRows({pdfRows}) 大于 Excel:MaxExportRows({excelRows})：PDF 导出实际被钳制为 {excelRows} 行"));
        }

        return issues;
    }
}
