using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.SharedKernel.Domain;

public static class DataScopeTypeExtensions
{
    public static DataScopeType? FindByCode(string? code)
    {
        if (StringUtils.IsBlank(code) || !int.TryParse(code, out var v))
        {
            return null;
        }
        return Enum.IsDefined(typeof(DataScopeType), v) ? (DataScopeType)v : null;
    }
}

// 说明：数据权限解析端口（IDataScopeService）属于应用/基础设施协作契约，已上移到
// MudAdmin.Api.Contracts.Security；领域层只保留 DataScopeType 枚举与编码解析扩展。
