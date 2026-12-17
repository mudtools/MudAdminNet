namespace MudAdmin.Documents.Print;

/// <summary>HTML 段落块（标题/正文）；<paramref name="Level"/> 0 表示正文</summary>
internal sealed record HtmlParagraphBlock(string Text, int Level, bool Bold, bool Center);

/// <summary>HTML 表格块</summary>
internal sealed record HtmlTableBlock(IReadOnlyList<IReadOnlyList<string>> Rows);
