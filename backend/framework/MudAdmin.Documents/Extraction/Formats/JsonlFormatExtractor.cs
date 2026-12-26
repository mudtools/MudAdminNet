using System.Text.Json;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Documents.Extraction.Formats;

/// <summary>
/// JSONL（.jsonl/.ndjson）抽取：逐行解析 JSON 对象，按白名单字段拼成片段；
/// 字段口径由 <c>Ai:Rag:JsonlFieldWhitelist</c> 配置，空值回退内置默认。
/// </summary>
internal sealed class JsonlFormatExtractor : IDocumentFormatExtractor
{
    private static readonly string[] DefaultFields =
        ["title", "text", "content", "chunk", "body", "paragraph", "answer", "question", "summary", "document"];

    private readonly string[] _fields;

    public JsonlFormatExtractor(IOptions<AiOptions> options)
        => _fields = Normalize(options.Value.Rag.JsonlFieldWhitelist);

    public IReadOnlyCollection<string> Extensions { get; } = [".jsonl", ".ndjson"];

    public Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        DocumentExtractionLimits limits, CancellationToken ct)
    {
        var text = DocumentResultBuilder.Normalize(DocumentResultBuilder.DecodeText(content.Span));
        var sections = new List<DocumentSection>();
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (TryBuildSection(line, out var body) && !string.IsNullOrWhiteSpace(body))
            {
                sections.Add(new DocumentSection(body));
            }
        }

        return Task.FromResult(DocumentResultBuilder.BuildFromSections(sections, limits));
    }

    /// <summary>按白名单顺序取字段值：字符串直取、标量转文本、数组拼接字符串元素，对象/空值跳过。</summary>
    private bool TryBuildSection(string line, out string body)
    {
        body = string.Empty;
        try
        {
            using var document = JsonDocument.Parse(line);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var parts = new List<string>();
            foreach (var field in _fields)
            {
                if (!document.RootElement.TryGetProperty(field, out var value))
                {
                    continue;
                }

                var part = ReadValue(value);
                if (!string.IsNullOrWhiteSpace(part))
                {
                    parts.Add(part);
                }
            }

            body = string.Join(' ', parts).Trim();
            return body.Length > 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string ReadValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() ?? string.Empty,
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Array => ReadArray(value),
        _ => string.Empty
    };

    private static string ReadArray(JsonElement value)
    {
        var parts = new List<string>();
        foreach (var item in value.EnumerateArray())
        {
            var part = item.ValueKind == JsonValueKind.String ? item.GetString() : null;
            if (!string.IsNullOrWhiteSpace(part))
            {
                parts.Add(part);
            }
        }

        return string.Join(' ', parts);
    }

    private static string[] Normalize(string[]? configured)
    {
        var fields = configured?
            .Where(field => !string.IsNullOrWhiteSpace(field))
            .Select(field => field.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return fields is { Length: > 0 } ? fields : DefaultFields;
    }
}
