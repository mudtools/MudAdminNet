using MudAdmin.Ai.Tools;

namespace MudAdmin.UnitTests.Ai.Tools;

/// <summary>参数化占位符替换：白名单命中才替换，其余原样保留并回传清单。</summary>
public sealed class AiSkillParameterInjectorTests
{
    private static readonly IReadOnlyDictionary<string, string> Values = new Dictionary<string, string>
    {
        ["user_name"] = "张三",
        ["dept_name"] = "财务部",
        ["current_date"] = "2026-12-19"
    };

    private static readonly string[] ReportTitleVariable = ["report_title"];
    private static readonly string[] TenantNameVariable = ["tenant_name"];
    private static readonly string[] UnknownVariable = ["x"];
    private static readonly string[] WhitelistMissingVariables = ["user_name", "current_date"];

    [Fact]
    public void 白名单变量全部替换为服务端取值()
    {
        var (content, unresolved) = AiSkillParameterInjector.Replace(
            "你好 {{user_name}}，{{dept_name}}，今天是 {{current_date}}。",
            ["user_name", "dept_name", "current_date"], Values);

        Assert.Equal("你好 张三，财务部，今天是 2026-12-19。", content);
        Assert.Empty(unresolved);
    }

    [Fact]
    public void 未知变量原样保留并回传清单()
    {
        var (content, unresolved) = AiSkillParameterInjector.Replace(
            "{{user_name}} 与 {{report_title}}", ["user_name"], Values);

        Assert.Equal("张三 与 {{report_title}}", content);
        Assert.Equal(ReportTitleVariable, unresolved);
    }

    [Fact]
    public void 白名单变量取值缺失时保留占位符()
    {
        var (content, unresolved) = AiSkillParameterInjector.Replace(
            "{{user_name}}/{{tenant_name}}", ["user_name", "tenant_name"], Values);

        Assert.Equal("张三/{{tenant_name}}", content);
        Assert.Equal(TenantNameVariable, unresolved);
    }

    [Fact]
    public void 重复未知变量只回传一次()
    {
        var (_, unresolved) = AiSkillParameterInjector.Replace(
            "{{x}} {{x}}", [], Values);

        Assert.Equal(UnknownVariable, unresolved);
    }

    [Fact]
    public void 白名单缺失时视为未声明任何变量()
    {
        // 旧包无 variables 元数据：不得把 {{user_name}} 之类交给服务端取值静默改写
        var (content, unresolved) = AiSkillParameterInjector.Replace(
            "你好 {{user_name}}，今天 {{current_date}}", null, Values);

        Assert.Equal("你好 {{user_name}}，今天 {{current_date}}", content);
        Assert.Equal(WhitelistMissingVariables, unresolved);
    }

    [Fact]
    public void 空内容与空占位符不处理()
    {
        var (content, unresolved) = AiSkillParameterInjector.Replace(string.Empty, [], Values);
        Assert.Equal(string.Empty, content);
        Assert.Empty(unresolved);

        // 空占位符不匹配替换语法，原样保留且不算未解析变量
        var (empty, emptyUnresolved) = AiSkillParameterInjector.Replace("{{}}", ["user_name"], Values);
        Assert.Equal("{{}}", empty);
        Assert.Empty(emptyUnresolved);
    }

    [Fact]
    public void 白名单匹配大小写不敏感但取值查询区分大小写()
    {
        var (content, unresolved) = AiSkillParameterInjector.Replace(
            "{{User_Name}}", ["user_name"], Values);

        Assert.Equal("张三", content);
        Assert.Empty(unresolved);
    }
}
