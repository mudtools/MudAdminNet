using System.Text.Json;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.ContractTests;

/// <summary>AI 工具授权契约：角色 ID 字符串入参与出参、来源大类与角色授予三态字段命名。</summary>
public sealed class AiToolGrantContractTests(ApiHostFactory factory) : IClassFixture<ApiHostFactory>
{
    private JsonSerializerOptions JsonOptions()
        => factory.Services.GetRequiredService<IOptions<JsonOptions>>().Value.JsonSerializerOptions;

    [Fact]
    public void 批量授权请求应兼容字符串角色ID()
    {
        var request = JsonSerializer.Deserialize<AiToolGrantDeltaRequest>(
            """
            {
              "items": [
                { "toolKey": "business:search_documents", "addRoleIds": ["1762000000000000001"], "removeRoleIds": ["12"] }
              ]
            }
            """, JsonOptions());

        Assert.NotNull(request);
        var item = Assert.Single(request!.Items);
        Assert.Equal("business:search_documents", item.ToolKey);
        Assert.Equal(1762000000000000001L, Assert.Single(item.AddRoleIds!));
        Assert.Equal(12L, Assert.Single(item.RemoveRoleIds!));
    }

    [Fact]
    public void 工具清单应以字符串输出角色ID并携带分类与角色状态()
    {
        var result = new AiToolListResult([
            new AiToolItem("search_documents", "文档检索", "说明", AiToolCategories.Business, AiToolEffectKinds.Read,
                null, null, "business:search_documents", true,
                [new AiToolRoleGrantItem(1762000000000000001L, "运营角色", "enabled")])
        ]);

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(result, JsonOptions()));
        var item = json.RootElement.GetProperty("items")[0];
        Assert.Equal("business", item.GetProperty("categoryCode").GetString());
        Assert.Equal("read", item.GetProperty("effectKind").GetString());
        var grant = item.GetProperty("roleGrants")[0];
        Assert.Equal("1762000000000000001", grant.GetProperty("roleId").GetString());
        Assert.Equal("运营角色", grant.GetProperty("roleName").GetString());
        Assert.Equal("enabled", grant.GetProperty("state").GetString());
    }
}
