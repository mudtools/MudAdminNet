using System.IO.Compression;
using System.Text;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Formats;
using MudAdmin.Documents.Extraction.Formats.Email;

namespace MudAdmin.UnitTests.Documents.Extraction;

public sealed class EmailEpubFormatExtractorTests
{
    private static readonly DocumentExtractionLimits Limits = new(10_000, 100);

    [Fact]
    public async Task eml多部件按纯文本优先并登记附件()
    {
        var raw = """
            From: 张三 <a@example.com>
            To: b@example.com
            Subject: =?UTF-8?B?6YKu5Lu25Li76aKY?=
            Date: Fri, 18 Dec 2026 10:30:00 +0800
            MIME-Version: 1.0
            Content-Type: multipart/mixed; boundary="mixed"

            --mixed
            Content-Type: multipart/alternative; boundary="alt"

            --alt
            Content-Type: text/plain; charset="utf-8"

            纯文本正文
            --alt
            Content-Type: text/html; charset="utf-8"

            <html><body><p>HTML正文</p></body></html>
            --alt--
            --mixed
            Content-Type: text/plain; charset="utf-8"; name="合同.txt"
            Content-Disposition: attachment; filename="合同.txt"
            Content-Transfer-Encoding: base64

            5ZCI5ZCM5YaF5a65
            --mixed--
            """;

        var result = await new EmailFormatExtractor()
            .ExtractAsync(Encoding.UTF8.GetBytes(raw), "a.eml", Limits, default);

        Assert.True(result.Success);
        Assert.Equal("邮件主题", result.Sections[0].Heading);
        Assert.Contains("发件人：张三 <a@example.com>", result.Sections[0].Text);
        Assert.Contains("收件人：b@example.com", result.Sections[0].Text);
        Assert.Equal("纯文本正文", result.Sections[1].Text);
        Assert.DoesNotContain("<p>", result.Text);
        var attachment = Assert.Single(result.Attachments);
        Assert.Equal("合同.txt", attachment.FileName);
        Assert.Equal("合同内容", Encoding.UTF8.GetString(attachment.Content));
    }

    [Fact]
    public async Task eml仅有HTML时降级为纯文本()
    {
        var raw = """
            From: a@example.com
            Subject: 仅有HTML
            MIME-Version: 1.0
            Content-Type: text/html; charset="utf-8"

            <html><body><p>第一行</p><p>第二行</p></body></html>
            """;

        var result = await new EmailFormatExtractor()
            .ExtractAsync(Encoding.UTF8.GetBytes(raw), "a.eml", Limits, default);

        Assert.True(result.Success);
        Assert.Contains("第一行", result.Text);
        Assert.Contains("第二行", result.Text);
        Assert.DoesNotContain("<p>", result.Text);
    }

    [Fact]
    public async Task eml换行风格不应影响正文抽取()
    {
        const string template = "From: a@example.com\nSubject: 换行\nMIME-Version: 1.0\nContent-Type: text/plain; charset=\"utf-8\"\n\n正文行";
        var lf = await new EmailFormatExtractor()
            .ExtractAsync(Encoding.UTF8.GetBytes(template), "a.eml", Limits, default);
        var crlf = await new EmailFormatExtractor()
            .ExtractAsync(Encoding.UTF8.GetBytes(template.Replace("\n", "\r\n")), "a.eml", Limits, default);

        Assert.True(lf.Success);
        Assert.True(crlf.Success);
        Assert.Contains("正文行", lf.Text);
        Assert.Contains("正文行", crlf.Text);
    }

    [Fact]
    public async Task eml无正文但有头部时仍产出摘要片段()
    {
        var raw = "From: a@example.com\r\nSubject: 空\r\nMIME-Version: 1.0\r\n\r\n";

        var result = await new EmailFormatExtractor()
            .ExtractAsync(Encoding.UTF8.GetBytes(raw), "a.eml", Limits, default);

        Assert.True(result.Success);
        Assert.Equal("空", result.Sections[0].Heading);
        Assert.Contains("发件人：a@example.com", result.Text);
    }

    [Fact]
    public async Task 完全空白eml返回未包含可提取的文本()
    {
        var result = await new EmailFormatExtractor()
            .ExtractAsync("   "u8.ToArray(), "a.eml", Limits, default);

        Assert.False(result.Success);
        Assert.Equal("文件未包含可提取的文本", result.Error);
    }

    [Fact]
    public async Task msg最小文档可提取主题正文与附件()
    {
        var fileTime = new DateTime(2026, 12, 18, 10, 30, 0, DateTimeKind.Utc).ToFileTimeUtc();
        var nodes = new MsgCompoundFileBuilder.MsgNode[]
        {
            new("Root Entry", 5, null, 1, 2),
            new("__attach_version1.0_#00000000", 1, null, 8),
            new("__substg1.0_0037001F", 2, Unicode("邮件主题"), 3, 4, 5, 6, 7),
            new("__substg1.0_0C1A001E", 2, Ansi("张三")),
            new("__substg1.0_0C1F001E", 2, Ansi("a@example.com")),
            new("__substg1.0_0E04001E", 2, Ansi("b@example.com")),
            new("__substg1.0_1000001F", 2, Unicode("正文内容")),
            new("__substg1.0_00390040", 2, BitConverter.GetBytes(fileTime)),
            new("__substg1.0_3707001E", 2, Ansi("合同.txt"), 9),
            new("__substg1.0_37010102", 2, Encoding.UTF8.GetBytes("合同内容"), 10),
            new("__substg1.0_370E001E", 2, Ansi("text/plain"))
        };

        var result = await new EmailFormatExtractor()
            .ExtractAsync(MsgCompoundFileBuilder.Build(nodes), "a.msg", Limits, default);

        Assert.True(result.Success);
        Assert.Equal("邮件主题", result.Sections[0].Heading);
        Assert.Contains("收件人：b@example.com", result.Sections[0].Text);
        Assert.Contains("正文内容", result.Text);
        var attachment = Assert.Single(result.Attachments);
        Assert.Equal("合同.txt", attachment.FileName);
        Assert.Equal("text/plain", attachment.ContentType);
        Assert.Equal("合同内容", Encoding.UTF8.GetString(attachment.Content));
    }

    [Fact]
    public void msg构建产物可被复合文档读取器消费()
    {
        var nodes = new MsgCompoundFileBuilder.MsgNode[]
        {
            new("Root Entry", 5, null, 1),
            new("__substg1.0_0037001F", 2, Unicode("主题"))
        };

        var file = OleCompoundFile.Open(MsgCompoundFileBuilder.Build(nodes));

        Assert.True(file.TryGetEntry(0, out var root));
        Assert.True(file.TryGetEntry("__substg1.0_0037001F", out var entry));
        Assert.True(root.Size > 0);
        Assert.Equal(6UL, entry.Size);
        Assert.Equal("主题", Encoding.Unicode.GetString(file.ReadStream(entry)).TrimEnd('\0'));
    }

    [Fact]
    public void msg非复合文档应抛中文数据异常()
    {
        Assert.Throws<InvalidDataException>(() => OleCompoundFile.Open("not an ole file"u8.ToArray()));
    }

    [Fact]
    public async Task epub按spine产出章节与图形片段()
    {
        var bytes = BuildEpub();

        var result = await new EpubFormatExtractor().ExtractAsync(bytes, "a.epub", Limits, default);

        Assert.True(result.Success);
        Assert.Contains(result.Sections, section => section.Heading == "第一章");
        Assert.Contains(result.Sections, section => section.Heading == "第二节");
        var figure = Assert.Single(result.Sections, section => section.Kind == DocumentSectionKind.Figure);
        Assert.Equal("插图", figure.Text);
        Assert.Contains("pic.png", figure.SemanticDescription);
    }

    [Fact]
    public async Task epub缺少容器声明返回中文失败原因()
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            archive.CreateEntry("random.txt");
        }

        var result = await new EpubFormatExtractor()
            .ExtractAsync(stream.ToArray(), "a.epub", Limits, default);

        Assert.False(result.Success);
        Assert.Contains("container.xml", result.Error);
    }

    private static byte[] Unicode(string text) => Encoding.Unicode.GetBytes(text + "\0");

    private static byte[] Ansi(string text) => Encoding.UTF8.GetBytes(text).Append((byte)0).ToArray();

    private static byte[] BuildEpub()
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, "META-INF/container.xml", """
                <?xml version="1.0"?>
                <container xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
                  <rootfiles>
                    <rootfile full-path="OEBPS/content.opf" media-type="application/oebps-package+xml"/>
                  </rootfiles>
                </container>
                """);
            WriteEntry(archive, "OEBPS/content.opf", """
                <?xml version="1.0"?>
                <package xmlns="http://www.idpf.org/2007/opf">
                  <manifest>
                    <item id="c1" href="chap1.xhtml" media-type="application/xhtml+xml"/>
                    <item id="c2" href="chap2.xhtml" media-type="application/xhtml+xml"/>
                  </manifest>
                  <spine>
                    <itemref idref="c1"/>
                    <itemref idref="c2"/>
                  </spine>
                </package>
                """);
            WriteEntry(archive, "OEBPS/chap1.xhtml", "<h1>第一章</h1><p>第一节正文</p>");
            WriteEntry(archive, "OEBPS/chap2.xhtml",
                "<h2>第二节</h2><img src=\"pic.png\" alt=\"插图\"/><p>第二节正文</p>");
        }
        return stream.ToArray();
    }

    private static void WriteEntry(ZipArchive archive, string path, string content)
    {
        var entry = archive.CreateEntry(path);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
