using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.UnitTests.Testing.TestDoubles;

/// <summary>
/// 版面分析桩：默认不可用（返回 null = 该页无结构），用例可注入 <see cref="Handler"/> 返回假版面。
/// </summary>
internal sealed class NoopDocumentLayoutAnalyzer : IDocumentLayoutAnalyzer
{
    /// <summary>假版面：输入页返回结构；默认 null。</summary>
    public Func<DocumentPageImage, DocumentLayoutPage?>? Handler { get; set; }

    public bool IsAvailable { get; set; }

    public string? UnavailableReason => IsAvailable ? null : "测试桩：版面分析未启用";

    public int Calls { get; private set; }

    public Task<DocumentLayoutPage?> AnalyzeAsync(DocumentPageImage page, CancellationToken ct = default)
    {
        Calls++;
        return Task.FromResult(IsAvailable ? Handler?.Invoke(page) : null);
    }
}
