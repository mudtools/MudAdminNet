using System.Text.Json.Nodes;

using MudAdmin.Api.OpenApi;

namespace MudAdmin.ContractTests;

/// <summary>
/// OpenAPI 分组契约（docs/需求说明-01-系统基础设施.md 的 5 个 GroupedOpenApi）：
/// 分组文档必须存在、只包含本分组前缀的路径、彼此不重叠，且并集等于全量 v1 文档——
/// 后者保证新增控制器时不会"掉出"任何分组（漏分组等于前端/网关抓不到该模块）。
/// </summary>
public sealed class OpenApiGroupContractTests(ApiHostFactory factory) : IClassFixture<ApiHostFactory>
{
    private async Task<JsonObject> LoadAsync(string documentName)
    {
        var client = factory.CreateClient();
        var json = await client.GetStringAsync($"/openapi/{documentName}.json");
        return JsonNode.Parse(json) as JsonObject ?? throw new InvalidOperationException("OpenAPI 文档为空");
    }

    private static List<string> PathsOf(JsonObject document)
        => (document["paths"] as JsonObject)?.Select(pair => pair.Key).ToList() ?? [];

    [Fact]
    public async Task 分组文档应只包含本分组前缀的路径()
    {
        foreach (var group in OpenApiGroupExtensions.All)
        {
            var document = await LoadAsync(group.Name);
            var paths = PathsOf(document);

            Assert.True(paths.Count > 0, $"分组 {group.Name} 文档为空");
            Assert.Equal(group.Title, document["info"]?["title"]?.GetValue<string>());

            var leaked = paths.Where(path => !group.BelongsTo(path)).ToList();
            Assert.True(leaked.Count == 0,
                $"分组 {group.Name} 出现非本分组路径：{string.Join(", ", leaked)}");
        }
    }

    [Fact]
    public async Task 分组并集应覆盖全量文档且互不重叠()
    {
        var fullPaths = PathsOf(await LoadAsync("v1")).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var grouped = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in OpenApiGroupExtensions.All)
        {
            foreach (var path in PathsOf(await LoadAsync(group.Name)))
            {
                Assert.False(grouped.ContainsKey(path),
                    $"路径 {path} 同时落入分组 {grouped.GetValueOrDefault(path)} 与 {group.Name}");
                grouped[path] = group.Name;
            }
        }

        var uncovered = fullPaths.Except(grouped.Keys, StringComparer.OrdinalIgnoreCase).ToList();
        Assert.True(uncovered.Count == 0,
            "以下路径未归入任何 OpenAPI 分组，请在 OpenApiGroupExtensions.All 中补充前缀：\n  "
            + string.Join("\n  ", uncovered));

        var unknown = grouped.Keys.Except(fullPaths, StringComparer.OrdinalIgnoreCase).ToList();
        Assert.True(unknown.Count == 0,
            $"分组文档包含 v1 中不存在的路径：{string.Join(", ", unknown)}");
    }
}
