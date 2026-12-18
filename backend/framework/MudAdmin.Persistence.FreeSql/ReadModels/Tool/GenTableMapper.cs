using MudAdmin.Api.Contracts.Dtos.Tool;
using MudAdmin.Domain.Tool;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Tool;

/// <summary>实体 → 视图（列表不返回列，详情返回列）</summary>
internal static class GenTableMapper
{
    public static GenTableVo Map(GenTable a, bool includeColumns) => new()
    {
        TableId = a.TableId,
        DataName = a.DataName,
        TableName = a.TableName,
        TableComment = a.TableComment,
        ClassName = a.ClassName,
        TplCategory = a.TplCategory,
        FrontendType = a.FrontendType,
        PackageName = a.PackageName,
        ModuleName = a.ModuleName,
        BusinessName = a.BusinessName,
        FunctionName = a.FunctionName,
        FunctionAuthor = a.FunctionAuthor,
        GenType = a.GenType,
        GenPath = a.GenPath,
        Options = a.Options,
        Remark = a.Remark,
        CreateTime = a.CreateTime,
        UpdateTime = a.UpdateTime,
        Columns = includeColumns
            ? a.Columns.Select(MapColumn).ToList()
            : []
    };

    public static GenTableColumnVo MapColumn(GenTableColumn c) => new()
    {
        ColumnId = c.ColumnId,
        TableId = c.TableId,
        ColumnName = c.ColumnName,
        ColumnComment = c.ColumnComment,
        ColumnType = c.ColumnType,
        JavaType = c.JavaType,
        JavaField = c.JavaField,
        IsPk = c.IsPk,
        IsIncrement = c.IsIncrement,
        IsRequired = c.IsRequired,
        IsInsert = c.IsInsert,
        IsEdit = c.IsEdit,
        IsList = c.IsList,
        IsQuery = c.IsQuery,
        QueryType = c.QueryType,
        HtmlType = c.HtmlType,
        DictType = c.DictType,
        Sort = c.Sort
    };
}
