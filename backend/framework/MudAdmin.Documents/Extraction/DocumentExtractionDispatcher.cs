using System.Security.Cryptography;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Formats;

namespace MudAdmin.Documents.Extraction;

/// <summary>
/// 抽取格式分派：限值校验、扩展名归一、旧格式/不可读类型中文提示、第三方异常收口。
/// </summary>
internal sealed partial class DocumentExtractionDispatcher(
    DocumentFormatExtractorRegistry registry,
    ILogger<DocumentExtractionDispatcher> logger)
{
    private static readonly HashSet<string> LegacyOfficeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".doc", ".xls", ".ppt",
    };

    private static readonly HashSet<string> UnreadableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".rar", ".7z",
    };

    /// <summary>支持的扩展名清单（由注册表汇总）。</summary>
    public IReadOnlyCollection<string> SupportedExtensions => registry.SupportedExtensions;

    public async Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        DocumentExtractionLimits limits, CancellationToken ct)
    {
        if (limits.MaxChars <= 0 || limits.MaxPdfPages <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limits), "文档抽取上限必须大于零");
        }
        var extension = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();

        // 前置硬校验：超限文件不进入 NPOI/PdfPig 同步解析（避免白跑一趟并长时间占线程）
        if (limits.MaxBytes > 0 && content.Length > limits.MaxBytes)
        {
            return DocumentTextResult.Fail(
                $"文档超过 AI 读取上限（{Math.Max(1, limits.MaxBytes / (1024 * 1024))}MB），建议导入知识库后问答");
        }

        try
        {
            // 音视频在受支持扩展名校验前显式特判，给出专用文案而非笼统的「暂不支持」
            if (DocumentMediaFormats.IsAudioVideo(extension))
            {
                return DocumentTextResult.Fail(DocumentMediaFormats.RejectedMessage);
            }

            if (LegacyOfficeExtensions.Contains(extension))
            {
                return DocumentTextResult.Fail($"暂不支持 {extension} 旧格式，请另存为 {extension}x 后重试");
            }
            if (UnreadableExtensions.Contains(extension))
            {
                return DocumentTextResult.Fail("该文件类型不属于可读文档（压缩包），请上传文本类文档");
            }
            if (!registry.TryGet(extension, out var extractor))
            {
                var supported = string.Join("/", registry.SupportedExtensions
                    .OrderBy(item => item, StringComparer.Ordinal));
                return DocumentTextResult.Fail(
                    $"暂不支持的文件类型：{extension}。支持 {supported}");
            }
            return await extractor.ExtractAsync(content, fileName ?? string.Empty, limits, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 第三方解析异常收口为可读文案（加密/损坏/不支持版本），不把原始堆栈透给用户
            Log.ExtractionFailed(logger, ex);
            return DocumentTextResult.Fail(BuildParseError(ex));
        }
    }

    /// <summary>
    /// 将第三方解析异常映射为稳定的中文用户文案。
    /// 只按类型与消息关键字分类，绝不回传异常原文，避免把 NPOI/PdfPig 内部细节透给前端。
    /// </summary>
    private static string BuildParseError(Exception exception)
    {
        var type = exception.GetType();
        if (typeof(CryptographicException).IsAssignableFrom(type))
        {
            return "文件已加密或受密码保护，请先解除保护后再上传";
        }
        if (typeof(IOException).IsAssignableFrom(type) || typeof(InvalidDataException).IsAssignableFrom(type))
        {
            return "文件已损坏或格式不受支持，请重新导出后再上传";
        }

        var message = exception.Message ?? string.Empty;
        if (ContainsAny(message, "password", "encrypted", "加密", "密码"))
        {
            return "文件已加密或受密码保护，请先解除保护后再上传";
        }
        if (ContainsAny(message, "corrupt", "invalid", "损坏", "无法读取"))
        {
            return "文件已损坏或格式不受支持，请重新导出后再上传";
        }
        return "文件解析失败，请确认文件完整后重试或改用其他格式";
    }

    private static bool ContainsAny(string message, params string[] keywords)
        => keywords.Any(keyword => message.Contains(keyword, StringComparison.OrdinalIgnoreCase));

    /// <summary>抽取分派结构化日志（[LoggerMessage] 源生成，禁止手写 LogXxx）。</summary>
    private static partial class Log
    {
        [LoggerMessage(EventId = 1004, Level = LogLevel.Error, Message = "文档抽取失败")]
        public static partial void ExtractionFailed(ILogger logger, Exception exception);
    }
}
