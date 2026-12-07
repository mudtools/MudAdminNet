using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.Ai;

/// <summary>
/// PDF 页面视觉转录（docs/PRD/PRD-13-扫描件与转曲PDF识别能力完善-v1.0.md §4.3）：
/// 本地四级识别仍无文本的页，渲染成图后交给<b>本轮会话模型</b>逐页转录。
/// <para>
/// <b>复用既有连接</b>：只经 <see cref="IAiChatClientProvider.GetClient"/> 取模型连接，不新建配置、
/// 不落库、不写 <c>sys_ai_usage</c>、不计配额（与改写/摘要/追问等内部调用口径一致）。
/// </para>
/// <para>
/// <b>失败静默</b>：模型不支持视觉、上游 400、超时等一律返回 null 并记 Warning，
/// 由调用方保留抽取器给出的原文本/原失败文案，绝不打断整轮对话。
/// </para>
/// </summary>
public sealed partial class PdfPageVisionTranscriber(
    IAiChatClientProvider clientProvider,
    ILogger<PdfPageVisionTranscriber> logger) : IPdfPageVisionTranscriber
{
    /// <summary>单次转录的输出上限：4 页正文足够，超出部分截断由模型自行收敛。</summary>
    private const int MaxOutputTokens = 4096;

    private const string SystemInstruction =
        "你是文档转录助手：只把页面图像上的文字逐行转录为纯文本，不总结、不解释、不补全、不评论。";

    /// <inheritdoc />
    public async Task<string?> TranscribeAsync(AiModelDescriptor model, string fileName,
        IReadOnlyList<DocumentPageImage> pages, CancellationToken ct = default)
    {
        if (pages.Count == 0 || !model.SupportsVision)
        {
            return null;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, model.TimeoutSeconds)));
        try
        {
            var contents = new List<AIContent>(pages.Count * 2 + 1)
            {
                new TextContent(BuildInstruction(fileName, pages)),
            };
            foreach (var page in pages)
            {
                // 每张图前标注页码：模型据此在正文里写“第 N 页”，调用方回填时才有依据
                contents.Add(new TextContent($"第 {page.Page} 页："));
                contents.Add(new DataContent(page.Bytes, page.MimeType));
            }

            var messages = new List<ChatMessage>
            {
                new(ChatRole.System, SystemInstruction),
                new(ChatRole.User, contents),
            };
            var chatOptions = new ChatOptions { MaxOutputTokens = MaxOutputTokens };

            var response = await clientProvider.GetClient(model)
                .GetResponseAsync(messages, chatOptions, timeout.Token)
                .ConfigureAwait(false);
            var text = response.Text?.Trim();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Log.LogTimeout(logger, model.ModelKey, pages.Count);
            return null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Log.LogFailed(logger, model.ModelKey, exception);
            return null;
        }
    }

    private static string BuildInstruction(string fileName, IReadOnlyList<DocumentPageImage> pages)
    {
        var pageList = string.Join('、', pages.Select(page => page.Page));
        var name = string.IsNullOrWhiteSpace(fileName) ? "该文档" : $"《{fileName}》";
        return $"""
                {name}中第 {pageList} 页是无法直接提取文字的页面（扫描或文字已转曲），已按页渲染为图像附在下方。
                要求：
                1. 按给定顺序逐页转录，每页以「第 N 页」单独占一行开头，N 取该页的真实页码；
                2. 保留标题、编号、条款序号、表格行的先后顺序，逐行照抄；
                3. 不总结、不解释、不猜测被遮挡的内容，无法辨认的字符用「□」占位；
                4. 只输出转录正文，不要任何开场白或结尾说明。
                """;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "页面视觉转录超时（模型 {ModelKey}，{PageCount} 页），保留本地识别结果")]
        public static partial void LogTimeout(ILogger logger, string modelKey, int pageCount);

        [LoggerMessage(Level = LogLevel.Warning, Message = "页面视觉转录失败（模型 {ModelKey}），保留本地识别结果")]
        public static partial void LogFailed(ILogger logger, string modelKey, Exception exception);
    }
}
