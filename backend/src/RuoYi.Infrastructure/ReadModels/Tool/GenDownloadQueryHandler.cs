using RuoYi.Application.Tool;
using RuoYi.Application.Tool.Ports;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Infrastructure.ReadModels.Tool;

/// <summary>
/// 生成下载 Handler（对应源 download）：按表名取聚合 → 渲染全部产物 → zip 打包。
/// 表名同时作为压缩包文件名（源端以表名命名）。
/// </summary>
public sealed class GetGenDownloadQueryHandler(IGenTableRepository repository, GenCodeRenderer renderer)
    : IQueryHandler<GetGenDownloadQuery, GenDownloadResult>
{
    public async ValueTask<GenDownloadResult> Handle(GetGenDownloadQuery query, CancellationToken ct)
    {
        var table = await repository.GetByTableNameAsync(query.TableName, ct)
                    ?? throw new ServiceException($"表'{query.TableName}'不存在或尚未导入");
        if (table.Columns.Count == 0)
        {
            throw new ServiceException("表没有可用字段，请先同步表结构");
        }

        var files = renderer.RenderAll(table);
        return new GenDownloadResult(GenZipPacker.Pack(files), query.TableName + ".zip");
    }
}
