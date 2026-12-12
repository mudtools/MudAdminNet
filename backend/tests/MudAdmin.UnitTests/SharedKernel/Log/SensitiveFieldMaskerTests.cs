using MudAdmin.SharedKernel.Log;

namespace MudAdmin.UnitTests.SharedKernel.Log;

/// <summary>集中脱敏测试（docs/需求说明-01-系统基础设施.md）：JSON / 嵌套 / 对象值 / 表单，大小写不敏感。</summary>
public class SensitiveFieldMaskerTests
{
    [Fact]
    public void JSON字符串值应掩码且保留其它字段()
    {
        var text = SensitiveFieldMasker.Mask(
            "{\"userName\":\"admin\",\"password\":\"P@ssw0rd\",\"nickName\":\"管理员\"}");

        Assert.Contains("\"userName\":\"admin\"", text);
        Assert.Contains("\"password\":\"******\"", text);
        Assert.DoesNotContain("P@ssw0rd", text);
        Assert.Contains("管理员", text);
    }

    [Fact]
    public void 键名大小写不敏感()
    {
        var text = SensitiveFieldMasker.Mask("{\"ApiKey\":\"k-1\",\"TOKEN\":\"t-1\"}");

        Assert.DoesNotContain("k-1", text);
        Assert.DoesNotContain("t-1", text);
        Assert.Contains("\"ApiKey\":\"******\"", text);
        Assert.Contains("\"TOKEN\":\"******\"", text);
    }

    [Fact]
    public void 嵌套对象中的敏感字段应掩码()
    {
        var text = SensitiveFieldMasker.Mask(
            "{\"user\":{\"name\":\"admin\",\"secret\":\"s-1\"},\"meta\":{\"token\":\"t-2\"}}");

        Assert.DoesNotContain("s-1", text);
        Assert.DoesNotContain("t-2", text);
        Assert.Contains("\"name\":\"admin\"", text);
    }

    [Fact]
    public void 对象与数组值应整体掩码()
    {
        var text = SensitiveFieldMasker.Mask("{\"token\":{\"value\":\"t-1\"},\"cookie\":[\"c-1\",\"c-2\"]}");

        Assert.DoesNotContain("t-1", text);
        Assert.DoesNotContain("c-1", text);
        Assert.Contains("\"token\":\"******\"", text);
    }

    [Fact]
    public void 表单与查询串应掩码()
    {
        var text = SensitiveFieldMasker.Mask("userName=admin&password=P%40ss&idCard=110101199001011234");

        Assert.Contains("userName=admin", text);
        Assert.DoesNotContain("P%40ss", text);
        Assert.Contains("password=******", text);
        Assert.DoesNotContain("110101199001011234", text);
    }

    [Fact]
    public void 追加字段应参与掩码且非法字段名被忽略()
    {
        var text = SensitiveFieldMasker.Mask("{\"customKey\":\"c-1\",\"other\":\"o-1\"}",
            ["customKey", "bad\"name"]);

        Assert.DoesNotContain("c-1", text);
        Assert.Contains("\"other\":\"o-1\"", text);
    }

    [Fact]
    public void 空文本应原样返回()
    {
        Assert.Null(SensitiveFieldMasker.Mask(null));
        Assert.Equal(string.Empty, SensitiveFieldMasker.Mask(string.Empty));
    }
}
