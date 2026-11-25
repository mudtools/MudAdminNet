using MudAdmin.Application.Tool;
using MudAdmin.Application.Tool.Ports;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Tool;

/// <summary>
/// 生成预览 Handler（对应源 preview）：加载聚合 → 渲染全部模板。
/// 渲染器为应用层纯函数组件（无 IO），读模型只负责取数。
/// </summary>
public sealed class GetGenPreviewQueryHandler(IGenTableRepository repository)
    : IQueryHandler<GetGenPreviewQuery, IReadOnlyDictionary<string, string>>
{
    public async ValueTask<IReadOnlyDictionary<string, string>> Handle(GetGenPreviewQuery query,
        CancellationToken cancellationToken)
    {
        var table = await repository.GetAsync(query.TableId, cancellationToken)
                    ?? throw new ServiceException("表不存在，无法预览");
        if (table.Columns.Count == 0)
        {
            throw new ServiceException("表没有可用字段，请先同步表结构");
        }

        return GenCodeRenderer.RenderAll(table);
    }
}
