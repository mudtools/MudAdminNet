namespace MudAdmin.Documents.Extraction.Regions;

/// <summary>
/// 区域语义描述端口（会话式）：一次 <see cref="OpenSession"/> 对应一页的区域描述批次，
/// 无可用描述器时返回 <c>null</c>（调用方零副作用跳过，不裁剪、不计数、不记降级原因）。
/// </summary>
internal interface IPdfRegionDescriber
{
    /// <summary>开启一次描述会话；返回 <c>null</c> 表示当前容器未注册 <c>IDocumentRegionDescriber</c></summary>
    IPdfRegionDescribeSession? OpenSession();
}

/// <summary>
/// 单次页面批次的描述会话：持有底层作用域并在 <see cref="IDisposable.Dispose"/> 时释放。
/// </summary>
internal interface IPdfRegionDescribeSession : IDisposable
{
    /// <summary>对单个区域裁剪图求语义描述；返回空表示无需占位</summary>
    Task<string?> DescribeAsync(ReadOnlyMemory<byte> regionImage, string? modelKey,
        string? hint = null, CancellationToken ct = default);
}
