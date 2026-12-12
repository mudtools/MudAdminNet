using System.Collections;
using System.Globalization;
using System.Text.Json;

namespace MudAdmin.Modules.Workflow.Domain.Conditions;

/// <summary>类型化条件值；对象与数组保留结构，绝不文本化后比较。</summary>
[NonPersistentDomainType]
public sealed record WorkflowConditionValue(WorkflowConditionValueKind Kind, object? Raw)
{
    public static WorkflowConditionValue Null { get; } = new(WorkflowConditionValueKind.Null, null);

    public static WorkflowConditionValue FromObject(object? value)
    {
        if (value is JsonElement element)
        {
            return FromJson(element);
        }
        return value switch
        {
            null => Null,
            bool flag => new(WorkflowConditionValueKind.Boolean, flag),
            decimal number => Number(number),
            int number => Number(number),
            long number => Number(number),
            short number => Number(number),
            sbyte number => Number(number),
            byte number => Number(number),
            uint number => Number(number),
            ulong number => Number(number),
            float number when float.IsFinite(number) => Number((decimal)number),
            double number when double.IsFinite(number) => Number((decimal)number),
            DateTime date => new(WorkflowConditionValueKind.Date, date),
            DateTimeOffset date => new(WorkflowConditionValueKind.Date, date.UtcDateTime),
            string text => new(WorkflowConditionValueKind.Text, text),
            IReadOnlyDictionary<string, object?> map => new(WorkflowConditionValueKind.Map,
                map.ToDictionary(pair => pair.Key, pair => FromObject(pair.Value).Raw, StringComparer.Ordinal)),
            IDictionary<string, object?> dictionary => new(WorkflowConditionValueKind.Map,
                dictionary.ToDictionary(pair => pair.Key, pair => FromObject(pair.Value).Raw, StringComparer.Ordinal)),
            IDictionary dictionary => new(WorkflowConditionValueKind.Map,
                dictionary.Cast<DictionaryEntry>().ToDictionary(entry => Convert.ToString(entry.Key,
                    CultureInfo.InvariantCulture) ?? string.Empty, entry => FromObject(entry.Value).Raw, StringComparer.Ordinal)),
            JsonDocument document => FromJson(document.RootElement),
            _ => FromEnumerable(value) ?? throw new DomainException("条件值类型不受支持")
        };
    }

    public static WorkflowConditionValue FromJson(JsonElement element)
        => element.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => Null,
            JsonValueKind.True => new(WorkflowConditionValueKind.Boolean, true),
            JsonValueKind.False => new(WorkflowConditionValueKind.Boolean, false),
            JsonValueKind.Number when element.TryGetDecimal(out var number) => Number(number),
            JsonValueKind.String => new(WorkflowConditionValueKind.Text, element.GetString() ?? string.Empty),
            JsonValueKind.Array => new(WorkflowConditionValueKind.Array,
                element.EnumerateArray().Select(item => FromJson(item).Raw).ToList()),
            JsonValueKind.Object => new(WorkflowConditionValueKind.Map,
                element.EnumerateObject().ToDictionary(property => property.Name,
                    property => FromJson(property.Value).Raw, StringComparer.Ordinal)),
            _ => throw new DomainException("条件值不是合法 JSON")
        };

    public static WorkflowConditionValue Number(decimal value)
        => new(WorkflowConditionValueKind.Number, value);

    public static WorkflowConditionValue Date(DateTime value)
        => new(WorkflowConditionValueKind.Date, value);

    public IReadOnlyList<WorkflowConditionValue> Items
        => Kind == WorkflowConditionValueKind.Array && Raw is IReadOnlyList<WorkflowConditionValue> items
            ? items
            : ((IEnumerable?)Raw)?.Cast<object?>()

                .Select(item => FromObject(item)).ToList() ?? [];

    public string ScalarText
        => Kind switch
        {
            WorkflowConditionValueKind.Text => (string)Raw!,
            WorkflowConditionValueKind.Number => ((decimal)Raw!).ToString(CultureInfo.InvariantCulture),
            WorkflowConditionValueKind.Boolean => (bool)Raw! ? "true" : "false",
            WorkflowConditionValueKind.Date => ((DateTime)Raw!).ToString("O", CultureInfo.InvariantCulture),
            _ => throw new DomainException("标量条件不支持对象或数组值")
        };

    /// <summary>按运算符做严格类型比较；缺失字段由调用方返回 false。</summary>
    public bool Compare(string @operator, WorkflowConditionValue expected)
    {
        var op = @operator.ToLowerInvariant();
        return op switch
        {
            "eq" or "ne" => Equal(expected) is var equal && (op == "eq" ? equal : !equal),
            "like" => Like(expected),
            "notlike" => !Like(expected),
            "in" or "notin" => Membership(expected) is var contains && (op == "in" ? contains : !contains),
            "between" or "notbetween" => Between(expected) is var within && (op == "between" ? within : !within),
            "gt" or "ge" or "lt" or "le" => Ordered(expected, op),
            _ => throw new DomainException($"不支持的条件运算符 [{@operator}]")
        };
    }

    /// <summary>DSL 右值是文本，按左值真实类型解析，避免把数字/布尔/日期互相强转。</summary>
    public static WorkflowConditionValue ParseExpected(string? text, WorkflowConditionValue actual)
        => actual.Kind switch
        {
            WorkflowConditionValueKind.Text => new(WorkflowConditionValueKind.Text, text ?? string.Empty),
            WorkflowConditionValueKind.Number when decimal.TryParse(text, NumberStyles.Any,
                CultureInfo.InvariantCulture, out var number) => Number(number),
            WorkflowConditionValueKind.Boolean when bool.TryParse(text, out var flag)
                => new(WorkflowConditionValueKind.Boolean, flag),
            WorkflowConditionValueKind.Date when TryDate(text, out var date) => Date(date),
            _ => throw new DomainException("条件右值与字段实际类型不匹配")
        };

    private bool Equal(WorkflowConditionValue other)
    {
        if (Kind != other.Kind)
        {
            throw new DomainException($"条件比较类型不匹配：{Kind} 与 {other.Kind}");
        }
        return Kind switch
        {
            WorkflowConditionValueKind.Null => true,
            WorkflowConditionValueKind.Boolean => (bool)Raw! == (bool)other.Raw!,
            WorkflowConditionValueKind.Number => (decimal)Raw! == (decimal)other.Raw!,
            WorkflowConditionValueKind.Text => StringEqual(this, other),
            WorkflowConditionValueKind.Date => DatesEqual(this, other),
            _ => throw new DomainException("条件不支持直接比较对象或数组，请使用成员、下标或集合运算符")
        };
    }

    private bool Like(WorkflowConditionValue other)
    {
        if (Kind != WorkflowConditionValueKind.Text || other.Kind != WorkflowConditionValueKind.Text)
        {
            throw new DomainException("包含运算符两侧必须为字符串");
        }
        return ((string)Raw!).Contains((string)other.Raw!, StringComparison.Ordinal);
    }

    private bool Membership(WorkflowConditionValue other)
    {
        if (Kind != WorkflowConditionValueKind.Array || other.Kind != WorkflowConditionValueKind.Array)
        {
            throw new DomainException("集合运算符两侧必须为数组");
        }
        var leftItems = ScalarItems(this);
        var rightItems = ScalarItems(other);
        return leftItems.Any(item => rightItems.Any(expected => item.Equal(expected)));
    }

    private bool Between(WorkflowConditionValue other)
    {
        if (Kind != WorkflowConditionValueKind.Array || Items.Count != 2
            || other.Kind != WorkflowConditionValueKind.Array || other.Items.Count != 2)
        {
            throw new DomainException("区间运算符两侧必须为恰好两个值的数组");
        }
        var leftItems = ScalarItems(this);
        var rightItems = ScalarItems(other);
        return leftItems[0].Ordered(rightItems[0], "ge")
               && leftItems[0].Ordered(rightItems[1], "le");
    }

    private static IReadOnlyList<WorkflowConditionValue> ScalarItems(WorkflowConditionValue value)
    {
        var items = value.Items;
        if (items.Count == 0)
        {
            return items;
        }
        var kind = items[0].Kind;
        if (kind is WorkflowConditionValueKind.Array or WorkflowConditionValueKind.Map
            || items.Any(item => item.Kind != kind))
        {
            throw new DomainException("集合元素类型不一致或包含非标量值");
        }
        return items;
    }

    private bool Ordered(WorkflowConditionValue other, string op)
    {
        int comparison;
        if (Kind == WorkflowConditionValueKind.Number && other.Kind == WorkflowConditionValueKind.Number)
        {
            comparison = ((decimal)Raw!).CompareTo((decimal)other.Raw!);
        }
        else if (Kind == WorkflowConditionValueKind.Text && other.Kind == WorkflowConditionValueKind.Text)
        {
            var leftIsDate = TryDate((string)Raw!, out _);
            var rightIsDate = TryDate((string)other.Raw!, out _);
            if (leftIsDate != rightIsDate)
            {
                throw new DomainException("日期条件值格式非法");
            }
            if (leftIsDate)
            {
                var left = AsDate(this);
                var right = AsDate(other);
                comparison = IsDateOnly(Raw) && IsDateOnly(other.Raw)
                    ? left.Date.CompareTo(right.Date)
                    : left.ToUniversalTime().CompareTo(right.ToUniversalTime());
            }
            else
            {
                comparison = string.Compare((string)Raw!, (string)other.Raw!, StringComparison.Ordinal);
            }
        }
        else
        {
            throw new DomainException($"条件比较类型不匹配：{Kind} 与 {other.Kind}");
        }
        return op switch
        {
            "gt" => comparison > 0,
            "ge" => comparison >= 0,
            "lt" => comparison < 0,
            _ => comparison <= 0
        };
    }

    private static bool StringEqual(WorkflowConditionValue left, WorkflowConditionValue right)
    {
        var leftIsDate = TryDate((string)left.Raw!, out _);
        var rightIsDate = TryDate((string)right.Raw!, out _);
        if (leftIsDate != rightIsDate)
        {
            throw new DomainException("日期条件值格式非法");
        }
        return leftIsDate
            ? DatesEqual(left, right)
            : string.Equals((string)left.Raw!, (string)right.Raw!, StringComparison.Ordinal);
    }

    private static bool DatesEqual(WorkflowConditionValue left, WorkflowConditionValue right)
    {
        var leftDate = AsDate(left);
        var rightDate = AsDate(right);
        return IsDateOnly(left.Raw) && IsDateOnly(right.Raw)
            ? leftDate.Date == rightDate.Date
            : leftDate.ToUniversalTime() == rightDate.ToUniversalTime();
    }

    private static DateTime AsDate(WorkflowConditionValue value)
    {
        if (value.Kind == WorkflowConditionValueKind.Date)
        {
            return (DateTime)value.Raw!;
        }
        if (value.Kind == WorkflowConditionValueKind.Text && TryDate((string)value.Raw!, out var date))
        {
            return date;
        }
        throw new DomainException("日期条件值格式非法");
    }

    private static bool IsDateOnly(object? raw)
        => raw is DateTime { Hour: 0, Minute: 0, Second: 0, Millisecond: 0, Ticks: 0 }
           || raw is string text && DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture,
               DateTimeStyles.None, out _);

    private static bool TryDate(string? text, out DateTime date)
    {
        date = default;
        if (DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var calendar))
        {
            // 日历日期不随本地时区偏移；仅带时刻的值按 UTC 比较。
            date = DateTime.SpecifyKind(calendar, DateTimeKind.Utc);
            return true;
        }
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var offset)
               && (date = offset.UtcDateTime) == date;
    }

    private static WorkflowConditionValue? FromEnumerable(object? value)
    {
        if (value is not IEnumerable items || value is string)
        {
            return null;
        }
        return new(WorkflowConditionValueKind.Array, items.Cast<object?>()
            .Select(item => FromObject(item)).ToList());
    }
}

public enum WorkflowConditionValueKind
{
    Null,
    Boolean,
    Number,
    Date,
    Text,
    Array,
    Map
}
