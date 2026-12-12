using MudAdmin.Domain.Tool;

namespace MudAdmin.UnitTests.Generation;

/// <summary>代码生成列类型映射测试（源 GenUtils 的 .NET 等价实现）。</summary>
public class GenColumnTypeMapperTests
{
    [Theory]
    [InlineData("bigint(20)", "long?")]
    [InlineData("int(11)", "long?")]
    [InlineData("tinyint(1)", "int?")]
    [InlineData("decimal(10,2)", "decimal?")]
    [InlineData("double", "double?")]
    [InlineData("varchar(64)", "string")]
    [InlineData("longtext", "string")]
    [InlineData("datetime", "DateTime?")]
    [InlineData("timestamp", "DateTime?")]
    public void 数据库类型应映射为CSharp类型(string dbType, string expected)
    {
        Assert.Equal(expected, GenColumnTypeMapper.Map("col", dbType).CsType);
    }

    [Fact]
    public void 类型归一应去掉长度与修饰()
    {
        Assert.Equal("varchar", GenColumnTypeMapper.NormalizeDbType("VARCHAR(255)"));
        Assert.Equal("decimal", GenColumnTypeMapper.NormalizeDbType("decimal(10,2)"));
        Assert.Equal("bigint", GenColumnTypeMapper.NormalizeDbType("bigint(20) unsigned"));
        Assert.Equal(string.Empty, GenColumnTypeMapper.NormalizeDbType(null));
    }

    [Theory]
    [InlineData("user_name", "UserName")]
    [InlineData("create_time", "CreateTime")]
    [InlineData("id", "Id")]
    [InlineData("a_b_c", "ABC")]
    [InlineData("", "")]
    public void 列名应转为属性名(string column, string expected)
    {
        Assert.Equal(expected, GenColumnTypeMapper.ToPascalCase(column));
    }

    [Theory]
    [InlineData("status", "varchar(1)", "radio", "EQ")]
    [InlineData("user_type", "varchar(2)", "select", "EQ")]
    [InlineData("avatar", "varchar(255)", "imageUpload", "EQ")]
    [InlineData("create_time", "datetime", "datetime", "BETWEEN")]
    [InlineData("user_name", "varchar(30)", "input", "LIKE")]
    [InlineData("remark", "varchar(500)", "input", "EQ")]
    public void 控件与查询方式应按列名约定推导(string column, string dbType, string html, string query)
    {
        var mapping = GenColumnTypeMapper.Map(column, dbType);
        Assert.Equal(html, mapping.HtmlType);
        Assert.Equal(query, mapping.QueryType);
    }
}
