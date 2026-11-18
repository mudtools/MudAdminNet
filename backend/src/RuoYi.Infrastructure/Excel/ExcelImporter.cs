using System.Globalization;

using NPOI.SS.UserModel;

using RuoYi.Api.Contracts.Excel;
using RuoYi.Api.Contracts.Notifications;
using RuoYi.Api.Contracts.Persistence;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Infrastructure.Excel;

/// <summary>
/// NPOI 导入实现（对应源 ExcelBuilder.read(stream, clazz).doRead()）：
/// 首个工作表、首行表头按列名（去空白）匹配；必填列缺失或行值转换失败立即抛出带行列信息的业务异常。
/// 行数上限见 <see cref="MaxRows"/>（§5.5 导入行数限制）。
/// </summary>
public sealed class ExcelImporter : IExcelImporter
{
    /// <summary>单次导入最大数据行数（防内存放大攻击）</summary>
    private const int MaxRows = 5000;

    public IReadOnlyList<T> Import<T>(Stream stream) where T : new()
    {
        var columns = ExcelColumnMap.Of<T>();
        if (columns.Count == 0)
        {
            throw new InvalidOperationException($"{typeof(T).Name} 未声明任何 [ExcelColumn] 列");
        }

        using var workbook = WorkbookFactory.Create(stream);
        var sheet = workbook.GetSheetAt(0) ?? throw new ServiceException("导入文件缺少工作表");
        var headerRow = sheet.GetRow(0) ?? throw new ServiceException("导入文件缺少表头");

        var headerIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < headerRow.LastCellNum; i++)
        {
            var name = headerRow.GetCell(i)?.ToString()?.Trim();
            if (!string.IsNullOrEmpty(name))
            {
                headerIndex[name] = i;
            }
        }

        var mapping = new List<(ExcelColumn Column, int Index)>();
        foreach (var column in columns)
        {
            if (headerIndex.TryGetValue(column.Attribute.Name, out var index))
            {
                mapping.Add((column, index));
            }
            else if (column.Attribute.Required)
            {
                throw new ServiceException($"导入文件缺少必填列'{column.Attribute.Name}'");
            }
        }

        var rows = new List<T>();
        var lastRow = sheet.LastRowNum;
        if (lastRow - 1 > MaxRows)
        {
            throw new ServiceException($"导入数据不能超过 {MaxRows} 行，请拆分后重试");
        }

        for (var rowIndex = 1; rowIndex <= lastRow; rowIndex++)
        {
            var row = sheet.GetRow(rowIndex);
            if (row is null)
            {
                continue;
            }

            var entity = new T();
            var hasValue = false;
            foreach (var (column, index) in mapping)
            {
                var cell = row.GetCell(index);
                var text = ReadCellText(cell);
                if (string.IsNullOrWhiteSpace(text) && column.Property.PropertyType != typeof(string))
                {
                    continue;
                }

                hasValue = true;
                var converted = ConvertValue(text, (column, index), rowIndex + 1);
                if (converted is not null)
                {
                    column.Property.SetValue(entity, converted);
                }
            }

            if (hasValue)
            {
                rows.Add(entity);
            }
        }

        return rows;
    }

    /// <summary>单元格文本读取（数值/日期/布尔统一转字符串，空单元格为 null）</summary>
    private static string? ReadCellText(ICell? cell)
    {
        if (cell is null)
        {
            return null;
        }

        return cell.CellType switch
        {
            CellType.Blank => null,
            CellType.String => cell.StringCellValue?.Trim(),
            CellType.Numeric => DateUtil.IsCellDateFormatted(cell)
                ? cell.DateCellValue?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                : cell.NumericCellValue.ToString(CultureInfo.InvariantCulture),
            CellType.Boolean => cell.BooleanCellValue ? "true" : "false",
            CellType.Formula => cell.CachedFormulaResultType == CellType.Numeric
                ? cell.NumericCellValue.ToString(CultureInfo.InvariantCulture)
                : cell.ToString()?.Trim(),
            _ => cell.ToString()?.Trim()
        };
    }

    /// <summary>文本 → 目标属性类型（支持 string/数值/DateTime/可空类型与 readConverterExp 反查）</summary>
    private static object? ConvertValue(string? text, (ExcelColumn Column, int Index) mapping, int excelRow)
    {
        var type = Nullable.GetUnderlyingType(mapping.Column.Property.PropertyType)
                   ?? mapping.Column.Property.PropertyType;
        var value = ExcelValueFormatter.ToValue(text, mapping.Column.Attribute);

        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        try
        {
            if (type == typeof(string))
            {
                return value;
            }
            if (type == typeof(int))
            {
                return int.Parse(value, CultureInfo.InvariantCulture);
            }
            if (type == typeof(long))
            {
                return long.Parse(value, CultureInfo.InvariantCulture);
            }
            if (type == typeof(decimal))
            {
                return decimal.Parse(value, CultureInfo.InvariantCulture);
            }
            if (type == typeof(double))
            {
                return double.Parse(value, CultureInfo.InvariantCulture);
            }
            if (type == typeof(bool))
            {
                return value is "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase)
                                     || string.Equals(value, "是", StringComparison.Ordinal);
            }
            if (type == typeof(DateTime))
            {
                return DateTime.Parse(value, CultureInfo.InvariantCulture);
            }
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException)
        {
            throw new ServiceException($"第 {excelRow} 行'{mapping.Column.Attribute.Name}'列数据格式不正确：{text}");
        }

        return value;
    }
}
