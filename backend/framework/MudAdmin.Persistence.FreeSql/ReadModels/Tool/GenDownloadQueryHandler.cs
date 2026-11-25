using MudAdmin.Application.Tool;
using MudAdmin.Application.Tool.Ports;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Tool;

/// <summary>
/// 生成下载 Handler（对应源 download(tableId)）：按主键取聚合 → 渲染全部产物 → zip 打包。
/// 压缩包文件名固定 mudadmin.zip（源端 genCode 统一命名）。
/// </summary>
public sealed class GetGenDownloadQueryHandler(IGenTableRepository repository)
    : IQueryHandler<GetGenDownloadQuery, GenDownloadResult>
{
    public async ValueTask<GenDownloadResult> Handle(GetGenDownloadQuery query, CancellationToken cancellationToken)
    {
        var table = await repository.GetAsync(query.TableId, cancellationToken)
                    ?? throw new ServiceException("业务表不存在，无法下载");
        if (table.Columns.Count == 0)
        {
            throw new ServiceException($"表'{table.TableName}'没有可用字段，请先同步表结构");
        }

        var files = GenCodeRenderer.RenderAll(table);
        return new GenDownloadResult(GenZipPacker.Pack(files), "mudadmin.zip");
    }
}

/// <summary>
/// 批量生成下载 Handler（对应源 batchGenCode：多表产物合并为一个 zip）。
/// 多表产物路径相同（同模块同业务名）时后者覆盖前者，与源端多 entry 同名覆盖一致。
/// </summary>
public sealed class GetGenBatchDownloadQueryHandler(IGenTableRepository repository)
    : IQueryHandler<GetGenBatchDownloadQuery, GenDownloadResult>
{
    public async ValueTask<GenDownloadResult> Handle(GetGenBatchDownloadQuery query, CancellationToken cancellationToken)
    {
        if (query.TableIds.Length == 0)
        {
            throw new ServiceException("请选择要生成的表");
        }

        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var tableId in query.TableIds.Distinct())
        {
            var table = await repository.GetAsync(tableId, cancellationToken)
                        ?? throw new ServiceException("业务表不存在，无法下载");
            if (table.Columns.Count == 0)
            {
                throw new ServiceException($"表'{table.TableName}'没有可用字段，请先同步表结构");
            }

            foreach (var (path, content) in GenCodeRenderer.RenderAll(table))
            {
                files[path] = content;
            }
        }

        return new GenDownloadResult(GenZipPacker.Pack(files), "mudadmin.zip");
    }
}