namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// 技能源 ZIP 读取端口（运行期按 OSS 对象 ID 还原字节，供资源按需读取复用）。
/// 实现复用 <c>MudAdmin.Application.System.AiSkillPackageStore</c>，避免 AI 适配器直接依赖应用层具体类。
/// </summary>
public interface IAiSkillPackageReader
{
    /// <summary>读取技能版本对应的源 ZIP 字节；对象缺失时抛 <c>ServiceException</c>。</summary>
    Task<byte[]> ReadZipAsync(long zipOssId, CancellationToken ct);
}
