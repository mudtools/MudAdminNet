using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 触发器入参映射/模板渲染：点分路径、数组下标、根键回落、单 token 保留原始类型、
/// 幂等键渲染与过滤器变量构造。
/// </summary>
public sealed class WorkflowInputMappingTests
{
    private static Dictionary<string, object?> Context()
    {
        var root = WorkflowInputMapping.ParseJsonObject(
            "{\"orderNo\":\"SO-1\",\"amount\":120,\"order\":{\"items\":[{\"sku\":\"A\"}]}}")!;
        var context = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            [WorkflowInputMapping.PayloadKey] = root,
            ["nonce"] = "n-1",
            [WorkflowInputMapping.HeadersKey] = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["X-Tenant"] = "t1"
            }
        };
        return context;
    }

    [Fact]
    public void 单token应保留原始类型()
    {
        var variables = WorkflowInputMapping.Build(
            "{\"amount\":\"{{payload.amount}}\",\"orderNo\":\"{{orderNo}}\"}", Context());
        Assert.IsType<long>(variables["amount"]);
        Assert.Equal(120L, (long)variables["amount"]!);
        Assert.Equal("SO-1", variables["orderNo"]);
    }

    [Fact]
    public void 混合模板按文本拼接_字面量原样写入()
    {
        var variables = WorkflowInputMapping.Build(
            "{\"biz\":\"NO-{{payload.orderNo}}-{{nonce}}\",\"fixed\":\"x\"}", Context());
        Assert.Equal("NO-SO-1-n-1", variables["biz"]);
        Assert.Equal("x", variables["fixed"]);
    }

    [Fact]
    public void 数组下标与请求头路径可取值()
    {
        var variables = WorkflowInputMapping.Build(
            "{\"sku\":\"{{payload.order.items.0.sku}}\",\"tenant\":\"{{headers.X-Tenant}}\"}", Context());
        Assert.Equal("A", variables["sku"]);
        Assert.Equal("t1", variables["tenant"]);
    }

    [Fact]
    public void 缺失路径_单token为null_文本为空串()
    {
        var variables = WorkflowInputMapping.Build(
            "{\"missing\":\"{{payload.nope}}\",\"text\":\"a-{{payload.nope}}\"}", Context());
        Assert.Null(variables["missing"]);
        Assert.Equal("a-", variables["text"]);
    }

    [Fact]
    public void 非法映射应拒绝()
    {
        Assert.Throws<DomainException>(() => WorkflowInputMapping.Build("not json", Context()));
        Assert.Throws<DomainException>(() => WorkflowInputMapping.Build("[\"a\"]", Context()));
    }

    [Fact]
    public void 非对象JSON负载解析失败()
    {
        Assert.Null(WorkflowInputMapping.ParseJsonObject("123"));
        Assert.Null(WorkflowInputMapping.ParseJsonObject("null"));
        Assert.Null(WorkflowInputMapping.ParseJsonObject("abc"));
        Assert.Null(WorkflowInputMapping.ParseJsonObject(""));
    }

    [Fact]
    public void 幂等键_空模板回落_非空渲染并截断()
    {
        Assert.Equal("fallback", WorkflowInputMapping.RenderDedupeKey(null, Context(), "fallback"));
        Assert.Equal("SO-1", WorkflowInputMapping.RenderDedupeKey("{{payload.orderNo}}", Context(), "fallback"));
        Assert.Equal("fallback", WorkflowInputMapping.RenderDedupeKey("{{payload.nope}}", Context(), "fallback"));

        var longKey = WorkflowInputMapping.RenderDedupeKey(new string('a', 300), Context(), "fallback");
        Assert.Equal(200, longKey.Length);
    }

    [Fact]
    public void 过滤器变量_合并负载顶层与上下文()
    {
        var variables = WorkflowInputMapping.BuildFilterVariables(Context());
        Assert.Equal("SO-1", variables["orderNo"]);
        Assert.Equal("n-1", variables["nonce"]);
        Assert.IsType<Dictionary<string, object?>>(variables[WorkflowInputMapping.HeadersKey]);
    }
}
