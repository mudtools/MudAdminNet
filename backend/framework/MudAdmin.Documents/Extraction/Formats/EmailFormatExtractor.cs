using System.Text;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Formats.Email;

namespace MudAdmin.Documents.Extraction.Formats;

/// <summary>
/// 邮件类文档（.eml/.msg）：正文/HTML 正文转纯文本，按主题聚合会话串（含 message/rfc822 内嵌邮件），
/// 附件按体积/数量上限收集；超限与解码失败只注记不阻断。
/// </summary>
internal sealed class EmailFormatExtractor : IDocumentFormatExtractor
{
    /// <summary>单封邮件最多收集的附件数。</summary>
    internal const int MaxAttachmentsPerDocument = 50;

    /// <summary>单个附件体积上限（字节）。</summary>
    internal const long MaxAttachmentBytes = 20 * 1024 * 1024;

    private const int MaxPartDepth = 5;

    // MSG 属性 tag（MS-OXPROPS），常量名 PascalCase、值保持协议原样
    private const ushort TagSubject = 0x0037;
    private const ushort TagSenderName = 0x0C1A;
    private const ushort TagSenderEmail = 0x0C1F;
    private const ushort TagDisplayTo = 0x0E04;
    private const ushort TagDisplayCc = 0x0E03;
    private const ushort TagBody = 0x1000;
    private const ushort TagHtml = 0x1013;
    private const ushort TagSubmitTime = 0x0039;
    private const ushort TagConversationTopic = 0x0070;
    private const ushort TagAttachData = 0x3701;
    private const ushort TagAttachShortName = 0x3704;
    private const ushort TagAttachLongName = 0x3707;
    private const ushort TagAttachMimeType = 0x370E;

    public IReadOnlyCollection<string> Extensions { get; } = [".eml", ".msg"];

    public Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        DocumentExtractionLimits limits, CancellationToken ct)
    {
        var bytes = content.ToArray();
        var extension = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        var result = extension == ".msg" ? FromMsg(bytes, limits) : FromEml(bytes, limits);
        return Task.FromResult(result);
    }

    /// <summary>.eml：手写 MIME 分层收集正文、会话串与附件。</summary>
    private static DocumentTextResult FromEml(byte[] bytes, DocumentExtractionLimits limits)
    {
        var root = MimeMessageParser.Parse(bytes);
        var context = new CollectContext(ReadHeader(root, "subject"));
        AddHeaderSummary(context, root);
        CollectEmlParts(root, context, depth: 0);
        return Build(context, limits);
    }

    /// <summary>.msg：OLE2 属性直读，正文优先纯文本、HTML 降级。</summary>
    private static DocumentTextResult FromMsg(byte[] bytes, DocumentExtractionLimits limits)
    {
        var file = OleCompoundFile.Open(bytes);
        var properties = MsgPropertyReader.ForRoot(file);
        var context = new CollectContext(properties.GetString(TagSubject) ?? properties.GetString(TagConversationTopic));
        AddSummaryLine(context, BuildSenderLine(properties.GetString(TagSenderName),
            properties.GetString(TagSenderEmail)));
        AddSummaryLine(context, FormatRecipients("收件人", properties.GetString(TagDisplayTo)));
        AddSummaryLine(context, FormatRecipients("抄送", properties.GetString(TagDisplayCc)));
        AddSummaryLine(context, FormatTimestamp("时间", properties.GetSystemTime(TagSubmitTime)));

        var body = properties.GetString(TagBody);
        if (string.IsNullOrWhiteSpace(body) && properties.TryGetBytes(TagHtml, out var html))
        {
            body = MimeMessageParser.HtmlToPlainText(DecodeHtmlBytes(html));
        }
        if (!string.IsNullOrWhiteSpace(body))
        {
            context.Sections.Add(new DocumentSection(body.Trim(), context.Subject, 1));
        }
        foreach (var attachment in ReadMsgAttachments(file))
        {
            AddAttachment(context, attachment.FileName, attachment.ContentType, attachment.Content);
        }
        return Build(context, limits);
    }

    /// <summary>收集 .eml 的全部相关部件；超深嵌套截断并注记。</summary>
    private static void CollectEmlParts(MimeMessageParser.MimePart part, CollectContext context, int depth)
    {
        var contentType = part.ContentType ?? "text/plain";
        if (contentType.StartsWith("multipart/", StringComparison.Ordinal))
        {
            if (depth >= MaxPartDepth)
            {
                context.TooDeep = true;
                return;
            }
            var children = MimeMessageParser.SplitMultipart(part);
            var selected = contentType.Equals("multipart/alternative", StringComparison.OrdinalIgnoreCase)
                ? SelectAlternative(children)
                : children;
            foreach (var child in selected)
            {
                CollectEmlParts(child, context, depth + 1);
            }
            return;
        }

        // 带附件名的 text/* 部件（如 txt 附件）仍按附件处理，先于正文分支判定
        var isAttachment = !string.IsNullOrEmpty(part.FileName)
            || (part.Header("content-disposition") ?? string.Empty).Contains("attachment", StringComparison.Ordinal);
        if (isAttachment)
        {
            AddAttachment(context, part.FileName ?? "attachment",
                part.ContentType, MimeMessageParser.DecodeTransfer(part.Body, part.TransferEncoding));
            return;
        }

        if (contentType.StartsWith("text/", StringComparison.Ordinal))
        {
            var text = MimeMessageParser.DecodeTextBody(part);
            AddBodyText(context, text);
            return;
        }

        if (contentType.Contains("rfc822", StringComparison.Ordinal))
        {
            // 转发/回复链：内嵌邮件按各自主题聚合成独立片段
            var nested = MimeMessageParser.Parse(MimeMessageParser.DecodeTransfer(part.Body, part.TransferEncoding));
            var nestedContext = new CollectContext(ReadHeader(nested, "subject") ?? context.Subject);
            AddHeaderSummary(nestedContext, nested);
            CollectEmlParts(nested, nestedContext, depth + 1);
            foreach (var section in nestedContext.Sections)
            {
                context.Sections.Add(section);
            }
            foreach (var attachment in nestedContext.Attachments)
            {
                AddAttachment(context, attachment.FileName, attachment.ContentType, attachment.Content);
            }
            context.BumpCounters(nestedContext);
            return;
        }

    }

    /// <summary>multipart/alternative 选择顺序：text/plain → text/html → 其余首个。</summary>
    private static IReadOnlyList<MimeMessageParser.MimePart> SelectAlternative(IReadOnlyList<MimeMessageParser.MimePart> parts)
    {
        var plain = parts.FirstOrDefault(part => part.ContentType == "text/plain");
        if (plain is not null)
        {
            return [plain];
        }
        var html = parts.FirstOrDefault(part => part.ContentType == "text/html");
        if (html is not null)
        {
            return [html];
        }
        return parts.Count > 0 ? [parts[0]] : [];
    }

    private static void AddHeaderSummary(CollectContext context, MimeMessageParser.MimePart part)
    {
        AddSummaryLine(context, BuildSenderLine(ReadHeader(part, "from"), null));
        AddSummaryLine(context, FormatRecipients("收件人", ReadHeader(part, "to")));
        AddSummaryLine(context, FormatRecipients("抄送", ReadHeader(part, "cc")));
        if (DateTimeOffset.TryParse(ReadHeader(part, "date"), out var sent))
        {
            AddSummaryLine(context, $"时间：{sent.LocalDateTime:yyyy-MM-dd HH:mm}");
        }
    }

    private static void AddSummaryLine(CollectContext context, string? line)
    {
        if (!string.IsNullOrWhiteSpace(line))
        {
            context.SummaryLines.Add(line);
        }
    }

    private static string? ReadHeader(MimeMessageParser.MimePart part, string name) => part.Header(name);

    private static string? BuildSenderLine(string? from, string? senderEmail)
    {
        if (string.IsNullOrWhiteSpace(from) && string.IsNullOrWhiteSpace(senderEmail))
        {
            return null;
        }
        return $"发件人：{from}{(string.IsNullOrWhiteSpace(senderEmail) ? "" : $" <{senderEmail}>")}";
    }

    private static string? FormatRecipients(string label, string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : $"{label}：{value}";

    private static string? FormatTimestamp(string label, DateTime? value) =>
        value?.ToLocalTime() is { } time ? $"{label}：{time:yyyy-MM-dd HH:mm}" : null;

    private static void AddBodyText(CollectContext context, string text)
    {
        var normalized = DocumentResultBuilder.Normalize(text).Trim();
        if (normalized.Length == 0)
        {
            return;
        }
        context.Sections.Add(new DocumentSection(normalized, context.Subject, 1));
    }

    private static void AddAttachment(CollectContext context, string? fileName, string? contentType, byte[] content)
    {
        if (context.Attachments.Count >= MaxAttachmentsPerDocument)
        {
            context.SkippedAttachments++;
            return;
        }
        if (content.LongLength > MaxAttachmentBytes)
        {
            context.SkippedAttachments++;
            return;
        }
        if (content.Length == 0)
        {
            context.DecodeFailedAttachments++;
            return;
        }
        context.Attachments.Add(new DocumentAttachment(
            string.IsNullOrWhiteSpace(fileName) ? $"attachment-{context.Attachments.Count + 1}" : fileName,
            content.Length, contentType, content));
    }

    /// <summary>MSG 附件：遍历根下 __attach_version1.0_* 存储读取属性。</summary>
    private static IEnumerable<(string FileName, string? ContentType, byte[] Content)> ReadMsgAttachments(OleCompoundFile file)
    {
        if (!file.TryGetEntry(0, out var root) || root.Child is 0xFFFFFFFF)
        {
            yield break;
        }
        var queue = new Queue<uint>();
        queue.Enqueue(root.Child);
        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            if (!file.TryGetEntry(id, out var entry))
            {
                continue;
            }
            // 附件存储本身也是红黑树节点：命中后仍要继续走兄弟边，否则同级的其它附件存储会被漏掉
            if (entry.Name.StartsWith("__attach_version1.0_", StringComparison.Ordinal))
            {
                var properties = MsgPropertyReader.ForContainer(file, id);
                var name = properties.GetString(TagAttachLongName) ?? properties.GetString(TagAttachShortName);
                if (properties.TryGetBytes(TagAttachData, out var data))
                {
                    yield return (string.IsNullOrWhiteSpace(name) ? "attachment" : name!,
                        properties.GetString(TagAttachMimeType), data);
                }
            }
            if (entry.Child is not 0xFFFFFFFF)
            {
                queue.Enqueue(entry.Child);
            }
            if (entry.Left is not 0xFFFFFFFF)
            {
                queue.Enqueue(entry.Left);
            }
            if (entry.Right is not 0xFFFFFFFF)
            {
                queue.Enqueue(entry.Right);
            }
        }
    }

    private static string DecodeHtmlBytes(byte[] bytes)
    {
        try
        {
            return new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    /// <summary>汇总片段/附件/注记并套用字符上限。</summary>
    private static DocumentTextResult Build(CollectContext context, DocumentExtractionLimits limits)
    {
        var sections = new List<DocumentSection>(context.Sections.Count + 1);
        var summary = string.Join("\n", context.SummaryLines.Where(line => !string.IsNullOrWhiteSpace(line)));
        if (summary.Length > 0)
        {
            sections.Add(new DocumentSection(summary, context.Subject, 1));
        }
        sections.AddRange(context.Sections);
        if (sections.Count == 0)
        {
            return DocumentTextResult.Fail("文件未包含可提取的文本");
        }

        var result = DocumentResultBuilder.BuildFromSections(sections, limits);
        var note = BuildNote(context);
        return note is null && context.Attachments.Count == 0
            ? result
            : result with { Note = note, Attachments = context.Attachments };
    }

    private static string? BuildNote(CollectContext context)
    {
        var parts = new List<string>(3);
        if (context.SkippedAttachments > 0)
        {
            parts.Add($"已跳过 {context.SkippedAttachments} 个超限附件（单封最多保留 {MaxAttachmentsPerDocument} 个、"
                + $"单个不超过 {MaxAttachmentBytes / (1024 * 1024)}MB），内容未纳入知识库");
        }
        if (context.DecodeFailedAttachments > 0)
        {
            parts.Add($"{context.DecodeFailedAttachments} 个附件内容解码失败，已跳过");
        }
        if (context.TooDeep)
        {
            parts.Add("邮件嵌套层级过深，超出部分未解析");
        }
        return parts.Count == 0 ? null : string.Join("；", parts);
    }

    /// <summary>单封邮件收集上下文（正文片段 + 头部摘要行 + 附件 + 跳过计数）。</summary>
    private sealed class CollectContext(string? subject)
    {
        public string? Subject { get; } = string.IsNullOrWhiteSpace(subject) ? null : subject;

        public List<string> SummaryLines { get; } = [];

        public List<DocumentSection> Sections { get; } = [];

        public List<DocumentAttachment> Attachments { get; } = [];

        public int SkippedAttachments { get; set; }

        public int DecodeFailedAttachments { get; set; }

        public bool TooDeep { get; set; }

        public void BumpCounters(CollectContext nested)
        {
            SkippedAttachments += nested.SkippedAttachments;
            DecodeFailedAttachments += nested.DecodeFailedAttachments;
            TooDeep |= nested.TooDeep;
        }
    }
}
