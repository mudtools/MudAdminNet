using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.Tool;

// 读侧定义在应用层，实现位于 Infrastructure/ReadModels/Tool/GenRenderQueryHandlers.cs。

/// <summary>
/// 生成预览（对应源 GET /tool/gen/preview/{tableId}）：
/// 返回「产物路径 → 渲染内容」字典，前端按文件树展示。
/// </summary>
public sealed record GetGenPreviewQuery(long TableId) : IQuery<IReadOnlyDictionary<string, string>>;
