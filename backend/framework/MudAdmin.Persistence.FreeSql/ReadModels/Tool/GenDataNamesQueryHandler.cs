using MudAdmin.Application.Tool;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Tool;

/// <summary>
/// 数据源名称列表 Handler。
/// 当前为单数据源实现：固定返回主库名称 master。
/// </summary>
public sealed class GetGenDataNamesQueryHandler : IQueryHandler<GetGenDataNamesQuery, IReadOnlyList<string>>
{
    public ValueTask<IReadOnlyList<string>> Handle(GetGenDataNamesQuery query, CancellationToken cancellationToken)
        => ValueTask.FromResult<IReadOnlyList<string>>(["master"]);
}
