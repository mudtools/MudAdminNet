using MudAdmin.Documents.Excel;

namespace MudAdmin.UnitTests.Documents.Excel;

/// <summary>
/// <see cref="CellTypeConverter"/> 直测：17 种入表类型的正/负/溢出语义 + bool/enum 特判不入表。
/// bool/enum 的端到端文案由 <c>ExcelImporterTests</c> 守护（用户可见文案逐字一致）。
/// </summary>
public sealed class CellTypeConverterTests
{
    public static IEnumerable<object[]> ValidCases()
        => new List<object[]>
        {
            new object[] { typeof(string), "abc", "abc" },
            new object[] { typeof(DateTime), "2026-12-19T08:30:00", new DateTime(2026, 12, 19, 8, 30, 0) },
            new object[] { typeof(DateOnly), "2026-12-19", new DateOnly(2026, 12, 19) },
            new object[] { typeof(TimeOnly), "08:30:05", new TimeOnly(8, 30, 5) },
            new object[] { typeof(TimeSpan), "08:30:05", new TimeSpan(8, 30, 5) },
            new object[] { typeof(Guid), "0f8fad5b-dd9c-4f1c-9c2d-1234567890ab", Guid.Parse("0f8fad5b-dd9c-4f1c-9c2d-1234567890ab") },
            new object[] { typeof(int), "-123", -123 },
            new object[] { typeof(uint), "4000000000", 4000000000u },
            new object[] { typeof(long), "-9000000000000", -9000000000000L },
            new object[] { typeof(ulong), "18446744073709551615", 18446744073709551615ul },
            new object[] { typeof(short), "-32000", (short)-32000 },
            new object[] { typeof(ushort), "65535", (ushort)65535 },
            new object[] { typeof(byte), "255", (byte)255 },
            new object[] { typeof(sbyte), "-128", (sbyte)-128 },
            new object[] { typeof(decimal), "123456.789", 123456.789m },
            new object[] { typeof(double), "1.5e3", 1500d },
            new object[] { typeof(float), "1.5", 1.5f },
        };

    public static IEnumerable<object[]> InvalidCases()
        => new List<object[]>
        {
            new object[] { typeof(DateTime), "2026/13/45" },
            new object[] { typeof(DateOnly), "不是日期" },
            new object[] { typeof(TimeOnly), "99:99" },
            new object[] { typeof(TimeSpan), "abc" },
            new object[] { typeof(Guid), "not-a-guid" },
            new object[] { typeof(int), "abc" },
            new object[] { typeof(int), "99999999999999999999" },   // 溢出
            new object[] { typeof(byte), "256" },                     // 溢出
            new object[] { typeof(decimal), "abc" },
            new object[] { typeof(double), "abc" },
            new object[] { typeof(float), "abc" },
        };

    [Theory]
    [MemberData(nameof(ValidCases))]
    public void 已登记类型应解析合法文本(Type type, string text, object expected)
    {
        var converter = CellTypeConverter.Converters[type];

        Assert.Equal(expected, converter(text));
    }

    [Theory]
    [MemberData(nameof(InvalidCases))]
    public void 非法或溢出文本应抛格式类异常(Type type, string text)
    {
        var converter = CellTypeConverter.Converters[type];

        var exception = Record.Exception(() => converter(text));
        Assert.True(exception is FormatException or OverflowException,
            $"{type.Name} 对 \"{text}\" 抛出的异常类型不符：{exception?.GetType().Name}");
    }

    [Fact]
    public void 布尔与枚举不应入表而由导入器特判()
    {
        Assert.False(CellTypeConverter.Converters.ContainsKey(typeof(bool)));
        Assert.False(CellTypeConverter.Converters.ContainsKey(typeof(DayOfWeek)));
        Assert.Equal(17, CellTypeConverter.Converters.Count);
    }
}
