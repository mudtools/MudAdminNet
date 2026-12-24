using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace MudAdmin.Documents.Extraction.Formats.Email;

/// <summary>
/// 极简 MIME（RFC 2045/2046/2047）解析器：手写实现，避免引入第三方邮件包。
/// 只覆盖知识库抽取需要的子集：折叠头、encoded-word 主题、multipart 分层、base64/quoted-printable、message/rfc822 内嵌邮件。
/// </summary>
internal static partial class MimeMessageParser
{
    /// <summary>单段 MIME：头部（小写键）与原始字节体。</summary>
    internal sealed record MimePart(IReadOnlyDictionary<string, string> Headers, byte[] Body)
    {
        private string? _contentTypeRaw;

        public string? Header(string name) =>
            Headers.TryGetValue(name.ToLowerInvariant(), out var value) ? value : null;

        public string ContentTypeRaw => _contentTypeRaw ??= Header("content-type") ?? string.Empty;

        public string? ContentType
        {
            get
            {
                if (string.IsNullOrWhiteSpace(ContentTypeRaw))
                {
                    return null;
                }
                var semi = ContentTypeRaw.IndexOf(';');
                return (semi < 0 ? ContentTypeRaw : ContentTypeRaw[..semi]).Trim().ToLowerInvariant();
            }
        }

        public string? Boundary => Parameter("boundary");

        public string? Charset => Parameter("charset");

        public string TransferEncoding => (Header("content-transfer-encoding") ?? string.Empty).Trim().ToLowerInvariant();

        public string? FileName => FileNameFrom(Header("content-disposition")) ?? FileNameFrom(ContentTypeRaw);

        /// <summary>解析 Content-Type 参数（大小写不敏感，支持带引号值）。</summary>
        public string? Parameter(string name)
        {
            var raw = ContentTypeRaw;
            var lower = raw.ToLowerInvariant();
            var position = 0;
            while ((position = lower.IndexOf(name, position, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                var after = position + name.Length;
                // 必须是完整参数名（前后不是token字符），避免 filename 命中 xfilename
                var boundaryOk = position == 0 || !IsTokenChar(lower[position - 1]);
                var rest = raw[after..].TrimStart();
                if (boundaryOk && rest.StartsWith('='))
                {
                    rest = rest[1..].TrimStart();
                    if (rest.StartsWith('"'))
                    {
                        var close = rest.IndexOf('"', 1);
                        if (close > 0)
                        {
                            return DecodeEncodedWords(rest[1..close]);
                        }
                    }
                    var stop = rest.IndexOfAny([';', ' ']);
                    return stop < 0 ? DecodeEncodedWords(rest) : DecodeEncodedWords(rest[..stop]);
                }
                position = after;
            }
            return null;
        }
    }

    /// <summary>解析整封邮件为根部件（头部 + 原始体）。</summary>
    public static MimePart Parse(byte[] raw)
    {
        var (headers, bodyOffset) = SplitHeaders(raw);
        return new MimePart(headers, ExtractBodyBytes(raw, bodyOffset));
    }

    /// <summary>按 boundary 拆分 multipart 体；结束标记段自动丢弃。</summary>
    public static IReadOnlyList<MimePart> SplitMultipart(MimePart part)
    {
        var boundary = part.Boundary;
        if (string.IsNullOrEmpty(boundary))
        {
            return [part];
        }
        var segments = SplitByBoundary(part.Body, boundary);
        var result = new List<MimePart>(segments.Count);
        foreach (var segment in segments)
        {
            if (!segment.IsEmpty)
            {
                result.Add(Parse(segment.Bytes));
            }
        }
        return result;
    }

    /// <summary>解码正文为字符串：按 charset 解码，HTML 降级为纯文本。</summary>
    public static string DecodeTextBody(MimePart part)
    {
        var contentType = part.ContentType;
        var charset = part.Charset;
        var bytes = DecodeTransfer(part.Body, part.TransferEncoding);
        string text;
        try
        {
            text = string.IsNullOrEmpty(charset)
                ? DocumentResultBuilder.DecodeText(bytes)
                : DecodeWithCharset(bytes, charset);
        }
        catch (ArgumentException)
        {
            text = DocumentResultBuilder.DecodeText(bytes);
        }

        return contentType is not null && contentType.Contains("html", StringComparison.Ordinal)
            ? HtmlToPlainText(text)
            : text;
    }

    /// <summary>解码传输编码；未知或失败时按原字节返回。</summary>
    public static byte[] DecodeTransfer(byte[] body, string transferEncoding) => transferEncoding switch
    {
        "base64" => TryBase64(body),
        "quoted-printable" => TryQuotedPrintable(body),
        _ => body,
    };

    /// <summary>HTML 降级纯文本：去脚本/样式、块级标签转换行、实体解码。</summary>
    public static string HtmlToPlainText(string html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return string.Empty;
        }
        var text = ScriptAndStyleBlock.Replace(html, " ");
        text = Comment.Replace(text, " ");
        text = BreakTag.Replace(text, "\n");
        text = BlockCloseTag.Replace(text, "\n");
        text = StandaloneTag.Replace(text, " ");
        text = text.Replace("&nbsp;", " ", StringComparison.Ordinal);
        text = WebUtility.HtmlDecode(text);
        text = DocumentResultBuilder.Normalize(text);
        // 压缩连续空行，避免引用链炸出大量空段
        while (text.Contains("\n\n\n", StringComparison.Ordinal))
        {
            text = text.Replace("\n\n\n", "\n\n", StringComparison.Ordinal);
        }
        return text.Trim();
    }

    private static readonly Regex ScriptAndStyleBlock =
        GetScriptAndStyleBlock();

    private static readonly Regex Comment = GetComment();

    private static readonly Regex BreakTag = GetBreakTag();

    private static readonly Regex BlockCloseTag =
        GetBlockCloseTag();

    private static readonly Regex StandaloneTag = GetStandaloneTag();

    private static bool IsTokenChar(char c) => char.IsLetterOrDigit(c) || c is '-' or '_' or '.';

    private static byte[] TryBase64(byte[] body)
    {
        var compact = new List<byte>(body.Length);
        foreach (var b in body)
        {
            if (b is not ((>= (byte)'A' and <= (byte)'Z') or (>= (byte)'a' and <= (byte)'z')
                or (>= (byte)'0' and <= (byte)'9') or (byte)'+' or (byte)'/' or (byte)'='))
            {
                continue;
            }
            compact.Add(b);
        }
        try
        {
            return Convert.FromBase64String(Encoding.ASCII.GetString(compact.ToArray()));
        }
        catch (FormatException)
        {
            return [];
        }
    }

    private static byte[] TryQuotedPrintable(byte[] body)
    {
        using var output = new MemoryStream(body.Length);
        for (var i = 0; i < body.Length; i++)
        {
            var b = body[i];
            if (b != (byte)'=')
            {
                output.WriteByte(b);
                continue;
            }
            // 软换行：= 后紧跟 CRLF/LF 表示续行
            if (i + 2 < body.Length && body[i + 1] == (byte)'\r' && body[i + 2] == (byte)'\n')
            {
                i += 2;
                continue;
            }
            if (i + 1 < body.Length && body[i + 1] == (byte)'\n')
            {
                i += 1;
                continue;
            }
            if (i + 2 < body.Length && TryHex(body[i + 1], body[i + 2], out var decoded))
            {
                output.WriteByte(decoded);
                i += 2;
                continue;
            }
        }
        return output.ToArray();
    }

    private static bool TryHex(byte high, byte low, out byte value)
    {
        var h = HexValue(high);
        var l = HexValue(low);
        if (h < 0 || l < 0)
        {
            value = 0;
            return false;
        }
        value = (byte)((h << 4) | l);
        return true;
    }

    private static int HexValue(byte b) => b switch
    {
        >= (byte)'0' and <= (byte)'9' => b - (byte)'0',
        >= (byte)'A' and <= (byte)'F' => b - (byte)'A' + 10,
        >= (byte)'a' and <= (byte)'f' => b - (byte)'a' + 10,
        _ => -1,
    };

    private static string DecodeWithCharset(byte[] bytes, string charset)
    {
        try
        {
            return Encoding.GetEncoding(charset).GetString(bytes);
        }
        catch (ArgumentException)
        {
            return new UTF8Encoding(false, false).GetString(bytes);
        }
    }

    private static (Dictionary<string, string> Headers, int BodyOffset) SplitHeaders(byte[] raw)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var index = 0;
        string? lastName = null;
        var value = new StringBuilder();
        while (index < raw.Length)
        {
            var lineEnd = IndexOfLineEnd(raw, index);
            var stop = lineEnd < 0 ? raw.Length : lineEnd;
            // CRLF 行尾的 CR 不属于头值，否则空行会被当成坏头行、正文偏移整体错位
            if (stop > index && raw[stop - 1] == (byte)'\r')
            {
                stop--;
            }
            var lineBytes = raw[index..stop];
            var next = lineEnd < 0 ? raw.Length : SkipLineEnd(raw, lineEnd);
            // 空行是头部/正文分隔；CRLF 下该行只剩一个 '\r'，不能当作头部行吞掉正文。
            if (lineBytes.Length == 0 || (lineBytes.Length == 1 && lineBytes[0] == (byte)'\r'))
            {
                FlushHeader(headers, lastName, value);
                return (headers, next);
            }
            if (lineBytes[0] is (byte)' ' or (byte)'\t' && lastName is not null)
            {
                value.Append(' ').Append(DecodeHeaderToken(lineBytes));
                index = next;
                continue;
            }
            FlushHeader(headers, lastName, value);
            var colon = IndexOfColon(lineBytes);
            if (colon <= 0)
            {
                lastName = null;
                index = next;
                continue;
            }
            lastName = Encoding.ASCII.GetString(lineBytes[..colon]).Trim().ToLowerInvariant();
            value.Clear();
            value.Append(DecodeHeaderToken(lineBytes[(colon + 1)..]));
            index = next;
        }
        FlushHeader(headers, lastName, value);
        return (headers, raw.Length);
    }

    private static void FlushHeader(Dictionary<string, string> headers, string? name, StringBuilder value)
    {
        if (name is null || headers.ContainsKey(name))
        {
            return;
        }
        headers[name] = DecodeEncodedWords(value.ToString()).Trim();
    }

    private static string DecodeHeaderToken(byte[] token) =>
        DecodeEncodedWords(new UTF8Encoding(false, false).GetString(token));

    /// <summary>展开 =?charset?B/Q?=...?= 编码词；连续多个拼接解码。</summary>
    private static string DecodeEncodedWords(string text)
    {
        if (!text.Contains("=?", StringComparison.Ordinal))
        {
            return text;
        }
        var builder = new StringBuilder(text.Length);
        var index = 0;
        while (index < text.Length)
        {
            var start = text.IndexOf("=?", index, StringComparison.Ordinal);
            if (start < 0)
            {
                builder.Append(text, index, text.Length - index);
                break;
            }
            builder.Append(text, index, start - index);
            var end = text.IndexOf("?=", start + 2, StringComparison.Ordinal);
            if (end < 0)
            {
                builder.Append(text, start, text.Length - start);
                break;
            }
            builder.Append(DecodeOneEncodedWord(text[start..(end + 2)]));
            index = end + 2;
        }
        return builder.ToString();
    }

    private static string DecodeOneEncodedWord(string encoded)
    {
        var parts = encoded.Split('?');
        if (parts.Length < 4 || !encoded.EndsWith("?=", StringComparison.Ordinal))
        {
            return encoded;
        }
        var charset = parts[1];
        var kind = parts[2];
        var payload = string.Join("?", parts[3..^1]);
        try
        {
            var bytes = kind.Equals("B", StringComparison.OrdinalIgnoreCase)
                ? Convert.FromBase64String(payload)
                : QuotedPrintableToBytes(payload);
            return DecodeWithCharset(bytes, charset);
        }
        catch (FormatException)
        {
            return encoded;
        }
    }

    private static byte[] QuotedPrintableToBytes(string payload)
    {
        using var output = new MemoryStream(payload.Length);
        for (var i = 0; i < payload.Length; i++)
        {
            var c = payload[i];
            if (c == '_')
            {
                output.WriteByte((byte)' ');
                continue;
            }
            if (c == '=' && i + 2 < payload.Length && TryHex((byte)payload[i + 1], (byte)payload[i + 2], out var decoded))
            {
                output.WriteByte(decoded);
                i += 2;
                continue;
            }
            output.WriteByte((byte)c);
        }
        return output.ToArray();
    }

    private static int IndexOfColon(byte[] line)
    {
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == (byte)':')
            {
                return i;
            }
        }
        return -1;
    }

    private static int IndexOfLineEnd(byte[] raw, int start)
    {
        for (var i = start; i < raw.Length; i++)
        {
            if (raw[i] == (byte)'\n')
            {
                return i;
            }
        }
        return -1;
    }

    private static int SkipLineEnd(byte[] raw, int lineEnd) => raw[lineEnd] == (byte)'\r' ? lineEnd + 2 : lineEnd + 1;

    private static byte[] ExtractBodyBytes(byte[] raw, int offset) => offset >= raw.Length ? [] : raw[offset..];

    private static string? FileNameFrom(string? headerValue)
    {
        if (string.IsNullOrWhiteSpace(headerValue))
        {
            return null;
        }
        const string nameMarker = "filename";
        var lower = headerValue.ToLowerInvariant();
        var position = lower.IndexOf(nameMarker, StringComparison.Ordinal);
        if (position < 0)
        {
            return null;
        }
        var rest = headerValue[(position + nameMarker.Length)..].TrimStart();
        if (rest.StartsWith('='))
        {
            rest = rest[1..].TrimStart();
        }
        if (rest.StartsWith('"'))
        {
            var close = rest.IndexOf('"', 1);
            if (close > 0)
            {
                return DecodeEncodedWords(rest[1..close]);
            }
        }
        var semicolon = rest.IndexOf(';');
        var candidate = (semicolon < 0 ? rest : rest[..semicolon]).Trim();
        return string.IsNullOrEmpty(candidate) ? null : DecodeEncodedWords(candidate);
    }

    private static List<(bool IsEmpty, byte[] Bytes)> SplitByBoundary(byte[] body, string boundary)
    {
        var marker = Encoding.ASCII.GetBytes("--" + boundary);
        var hits = new List<(int Start, bool Terminator)>();
        for (var i = 0; i <= body.Length - marker.Length; i++)
        {
            if (!MatchesAt(body, i, marker))
            {
                continue;
            }
            var terminator = i + marker.Length + 1 < body.Length && body[i + marker.Length] == (byte)'-'
                && body[i + marker.Length + 1] == (byte)'-';
            hits.Add((i, terminator));
            i += marker.Length - 1;
        }

        var segments = new List<(bool, byte[])>(hits.Count);
        for (var s = 0; s < hits.Count; s++)
        {
            if (hits[s].Terminator)
            {
                continue;
            }
            var contentStart = hits[s].Start + marker.Length;
            // 标记后的 CRLF/LF 属于分隔符，不进内容
            if (contentStart < body.Length && body[contentStart] == (byte)'\r')
            {
                contentStart++;
            }
            if (contentStart < body.Length && body[contentStart] == (byte)'\n')
            {
                contentStart++;
            }
            var contentEnd = s + 1 < hits.Count ? hits[s + 1].Start : body.Length;
            if (contentEnd > contentStart && body[contentEnd - 1] == (byte)'\n')
            {
                contentEnd--;
                if (contentEnd > contentStart && body[contentEnd - 1] == (byte)'\r')
                {
                    contentEnd--;
                }
            }
            segments.Add((contentEnd <= contentStart, contentEnd <= contentStart ? [] : body[contentStart..contentEnd]));
        }
        return segments;
    }

    private static bool MatchesAt(byte[] body, int offset, byte[] marker)
    {
        if (offset + marker.Length > body.Length)
        {
            return false;
        }
        for (var i = 0; i < marker.Length; i++)
        {
            if (body[offset + i] != marker[i])
            {
                return false;
            }
        }
        return true;
    }

    [GeneratedRegex(@"(?is)<(script|style|noscript|template)\b[^>]*>.*?</\1\s*>", RegexOptions.Compiled, "zh-CN")]
    private static partial Regex GetScriptAndStyleBlock();
    [GeneratedRegex(@"(?s)<!--.*?-->", RegexOptions.Compiled)]
    private static partial Regex GetComment();
    [GeneratedRegex(@"(?i)<br\s*/?>", RegexOptions.Compiled, "zh-CN")]
    private static partial Regex GetBreakTag();
    [GeneratedRegex(@"(?i)</(p|div|h[1-6]|tr|li|ul|ol|table|blockquote|pre|section|article)>", RegexOptions.Compiled, "zh-CN")]
    private static partial Regex GetBlockCloseTag();
    [GeneratedRegex(@"(?s)<[^>]+>", RegexOptions.Compiled)]
    private static partial Regex GetStandaloneTag();
}
