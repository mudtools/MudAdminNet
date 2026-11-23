using System.Globalization;
using System.Reflection;

using Microsoft.Extensions.Options;

using NPOI.SS.UserModel;

using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.SharedKernel.Excel;
using MudAdmin.SharedKernel.Utils;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Documents.Excel;

/// <summary>
/// NPOI 导入实现（对应源 ExcelBuilder.read(stream, clazz).doRead()）：
/// 首个工作表、首行表头按列名（去空白）匹配。
/// 失败语义：文件级问题（无法解析/缺工作表/缺表头/缺必填列/超行数/超体积）抛业务异常整体失败；
/// 行级问题（必填为空、格式错误、类型不支持）跳过该行并在结果中登记行号列名，不再中断整份文件。
/// 整行空白静默跳过（先判空、后校验必填），避免"删除数据行保留空行"产生脏数据。
/// </summary>
public sealed class ExcelImporter(IOptions<ExcelOptions> excelOptions) : IExcelImporter
{
    private readonly ExcelOptions _limits = excelOptions.Value;

    public ExcelReadResult<T> Import<T>(Stream stream, CancellationToken ct = default) where T : new()
    {
        var columns = ExcelColumnMap.Of<T>();
        if (columns.Count == 0)
        {
            throw new InvalidOperationException($"{typeof(T).Name} 未声明任何 [ExcelColumn] 列");
        }

        if (stream.CanSeek && stream.Length > _limits.MaxImportBytes)
        {
            throw new ServiceException($"导入文件不能超过 {_limits.MaxImportBytesText}");
        }

        using var workbook = CreateWorkbook(stream);
        var sheet = workbook.GetSheetAt(0) ?? throw new ServiceException("导入文件缺少工作表");
        var headerRow = sheet.GetRow(0) ?? throw new ServiceException("导入文件缺少表头");

        var headerIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < headerRow.LastCellNum; i++)
        {
            var name = ReadCellText(headerRow.GetCell(i))?.Trim();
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

        // lastRow 为 0 基最大行号；数据从第 1 行开始，故数据行数即 lastRow
        var lastRow = sheet.LastRowNum;
        if (lastRow > _limits.MaxImportRows)
        {
            throw new ServiceException($"导入数据不能超过 {_limits.MaxImportRows} 行，请拆分后重试");
        }

        var rows = new List<T>();
        var errors = new List<ExcelRowError>();

        for (var rowIndex = 1; rowIndex <= lastRow; rowIndex++)
        {
            ct.ThrowIfCancellationRequested();

            var row = sheet.GetRow(rowIndex);
            if (row is null)
            {
                continue;
            }

            var cells = mapping
                .Select(a => (a.Column, a.Index, Text: ReadCellText(row.GetCell(a.Index))))
                .ToList();

            // I4：整行空白静默跳过（必须先判空再校验必填，否则模板尾部空行会全部报"必填为空"）
            if (cells.All(a => string.IsNullOrWhiteSpace(a.Text)))
            {
                continue;
            }

            var excelRowNumber = rowIndex + 1;
            var entity = new T();
            var rowErrors = new List<ExcelRowError>();

            foreach (var (column, _, text) in cells)
            {
                if (string.IsNullOrWhiteSpace(text))
                {
                    if (column.Attribute.Required)
                    {
                        rowErrors.Add(new ExcelRowError(excelRowNumber, column.Attribute.Name, "必填列不能为空"));
                    }
                    continue;
                }

                if (!TryConvert(text, column, out var value, out var reason))
                {
                    rowErrors.Add(new ExcelRowError(excelRowNumber, column.Attribute.Name, reason));
                    continue;
                }

                try
                {
                    column.Property.SetValue(entity, value);
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidCastException or TargetException)
                {
                    rowErrors.Add(new ExcelRowError(excelRowNumber, column.Attribute.Name, $"值与列类型不匹配：{text}"));
                }
            }

            if (rowErrors.Count > 0)
            {
                errors.AddRange(rowErrors);
                continue;
            }

            rows.Add(entity);
        }

        return new ExcelReadResult<T>(rows, errors);
    }

    /// <summary>
    /// 打开工作簿：损坏/非 Excel 文件属"文件级"问题，统一转业务异常（I5：不允许解析异常逃逸成 500）。
    /// NPOI 对非 OLE2/非 OOXML 流分别抛 IOException / POIXMLException / InvalidFormatException / 加密异常，
    /// 类型分散且随版本变动，故在此边界统一收口（OOM 与取消不吞）。
    /// </summary>
    private static IWorkbook CreateWorkbook(Stream stream)
    {
        try
        {
            return WorkbookFactory.Create(stream);
        }
        catch (Exception ex) when (ex is not ServiceException and not OperationCanceledException
                                       and not OutOfMemoryException)
        {
            throw new ServiceException("导入文件无法解析，请确认上传的是有效的 Excel 文件（.xlsx 或 .xls）");
        }
    }

    /// <summary>单元格文本读取（数值/日期/布尔统一转字符串，空单元格为 null；公式读缓存结果）</summary>
    private static string? ReadCellText(ICell? cell)
    {
        if (cell is null)
        {
            return null;
        }

        if (cell.CellType == CellType.Formula)
        {
            // 公式单元格必须按缓存结果读：HSSF 的 ToString() 会返回公式文本，导致读到 "SUM(A1:A3)"
            return cell.CachedFormulaResultType switch
            {
                CellType.String => cell.StringCellValue?.Trim(),
                CellType.Numeric => DateUtil.IsCellDateFormatted(cell)
                    ? cell.DateCellValue?.ToString(DateUtils.DateTimePattern, CultureInfo.InvariantCulture)
                    : cell.NumericCellValue.ToString(CultureInfo.InvariantCulture),
                CellType.Boolean => cell.BooleanCellValue ? "true" : "false",
                CellType.Blank => null,
                _ => null
            };
        }

        return cell.CellType switch
        {
            CellType.Blank => null,
            CellType.String => cell.StringCellValue?.Trim(),
            CellType.Numeric => DateUtil.IsCellDateFormatted(cell)
                ? cell.DateCellValue?.ToString(DateUtils.DateTimePattern, CultureInfo.InvariantCulture)
                : cell.NumericCellValue.ToString(CultureInfo.InvariantCulture),
            CellType.Boolean => cell.BooleanCellValue ? "true" : "false",
            _ => null
        };
    }

    /// <summary>
    /// 文本 → 目标属性类型（显式支持矩阵，见方案 §10）。
    /// 失败返回 false + 中文原因，由调用方汇总为行级错误，不允许异常逃逸到管道。
    /// </summary>
    private static bool TryConvert(string? text, ExcelColumn column, out object? value, out string reason)
    {
        value = null;
        reason = string.Empty;

        var propertyType = column.Property.PropertyType;
        var type = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
        var label = ExcelValueFormatter.ToValue(text, column.Attribute);

        if (string.IsNullOrWhiteSpace(label))
        {
            return true;
        }

        try
        {
            if (type == typeof(string))
            {
                value = label;
                return true;
            }

            if (type.IsEnum)
            {
                if (Enum.TryParse(type, label, true, out var parsed))
                {
                    value = parsed;
                    return true;
                }

                reason = $"不是有效的枚举值：{text}";
                return false;
            }

            if (type == typeof(bool))
            {
                if (label is "1" or "0" || string.Equals(label, "true", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(label, "false", StringComparison.OrdinalIgnoreCase)
                    || label is "是" or "否")
                {
                    value = label is "1" or "是" || string.Equals(label, "true", StringComparison.OrdinalIgnoreCase);
                    return true;
                }

                reason = $"不是有效的布尔值（应为 是/否、true/false 或 1/0）：{text}";
                return false;
            }

            if (type == typeof(DateTime))
            {
                value = DateTime.Parse(label, CultureInfo.InvariantCulture);
                return true;
            }

            if (type == typeof(DateOnly))
            {
                value = DateOnly.Parse(label, CultureInfo.InvariantCulture);
                return true;
            }

            if (type == typeof(TimeOnly))
            {
                value = TimeOnly.Parse(label, CultureInfo.InvariantCulture);
                return true;
            }

            if (type == typeof(TimeSpan))
            {
                value = TimeSpan.Parse(label, CultureInfo.InvariantCulture);
                return true;
            }

            if (type == typeof(Guid))
            {
                value = Guid.Parse(label);
                return true;
            }

            if (type == typeof(int))
            {
                value = int.Parse(label, CultureInfo.InvariantCulture);
                return true;
            }

            if (type == typeof(uint))
            {
                value = uint.Parse(label, CultureInfo.InvariantCulture);
                return true;
            }

            if (type == typeof(long))
            {
                value = long.Parse(label, CultureInfo.InvariantCulture);
                return true;
            }

            if (type == typeof(ulong))
            {
                value = ulong.Parse(label, CultureInfo.InvariantCulture);
                return true;
            }

            if (type == typeof(short))
            {
                value = short.Parse(label, CultureInfo.InvariantCulture);
                return true;
            }

            if (type == typeof(ushort))
            {
                value = ushort.Parse(label, CultureInfo.InvariantCulture);
                return true;
            }

            if (type == typeof(byte))
            {
                value = byte.Parse(label, CultureInfo.InvariantCulture);
                return true;
            }

            if (type == typeof(sbyte))
            {
                value = sbyte.Parse(label, CultureInfo.InvariantCulture);
                return true;
            }

            if (type == typeof(decimal))
            {
                value = decimal.Parse(label, CultureInfo.InvariantCulture);
                return true;
            }

            if (type == typeof(double))
            {
                value = double.Parse(label, CultureInfo.InvariantCulture);
                return true;
            }

            if (type == typeof(float))
            {
                value = float.Parse(label, CultureInfo.InvariantCulture);
                return true;
            }
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException
                                       or InvalidCastException)
        {
            reason = $"数据格式不正确：{text}";
            return false;
        }

        reason = $"该类型未支持导入转换：{type.Name}";
        return false;
    }
}
