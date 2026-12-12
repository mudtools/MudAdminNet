using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

using MudAdmin.IntegrationTests.Testing;
namespace MudAdmin.IntegrationTests.Sensitive;

/// <summary>
/// 敏感词真实链路验证：临时 SQLite 库 + 本机 Redis 会话 + 完整请求管道。
/// 覆盖规则新增缓存失效、JSON 转义输入还原、写守卫与响应脱敏。
/// </summary>
[Trait("Category", "E2E")]
[Trait("Requires", "Redis")]
public sealed class SensitiveTermEndToEndTests(WorkflowE2EHostFactory factory)
    : IClassFixture<WorkflowE2EHostFactory>
{
    [Fact]
    public async Task 规则新增后应还原别名并拦截真实术语()
    {
        var suffix = Guid.NewGuid().ToString("N");
        var term = $"通信工程{suffix}";
        var alias = $"#TXGC_{suffix}#";
        var dictType = $"sensitive_e2e_{suffix}";
        var adminUser = WorkflowE2EHostFactory.NewUser(
            SystemConstants.SuperAdminUserId, 500, "system:sensitiveTerm:add");
        var user = WorkflowE2EHostFactory.NewUser(960, 500, "system:dict:add");
        var admin = await factory.CreateClientForAsync(adminUser);
        var client = await factory.CreateClientForAsync(user);

        try
        {
            var addRule = await PostJson(admin, "/system/sensitive-term", new
            {
                term,
                alias,
                enabled = true,
            });
            Assert.Equal(200, Code(addRule));

            var blocked = await PostJson(client, "/system/dict/data", new
            {
                dictSort = 1,
                dictLabel = term,
                dictValue = "blocked",
                dictType,
            });
            Assert.Equal(400, Code(blocked));
            Assert.Equal(0, factory.Raw.Select<SysDictData>()
                .Where(row => row.DictType == dictType && row.DictValue == "blocked").Count());

            var restoredJson = JsonSerializer.Serialize(new
            {
                dictSort = 1,
                dictLabel = alias,
                dictValue = "restored",
                dictType,
            }).Replace(alias, $"\\u0023TXGC_{suffix}\\u0023", StringComparison.Ordinal);
            using var restoredContent = new StringContent(restoredJson, Encoding.UTF8, "application/json");
            using var restoredResponse = await client.PostAsync("/system/dict/data", restoredContent);
            Assert.Equal(HttpStatusCode.OK, restoredResponse.StatusCode);
            var restored = await restoredResponse.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(200, Code(restored));
            Assert.Equal(1, factory.Raw.Select<SysDictData>()
                .Where(row => row.DictType == dictType && row.DictLabel == term).Count());

            using var response = await client.GetAsync($"/system/dict/data/type/{dictType}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(200, Code(payload));
            var label = payload.GetProperty("data")[0].GetProperty("dictLabel").GetString();
            Assert.Equal(alias, label);
        }
        finally
        {
            using var scope = factory.Services.CreateScope();
            var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
            await tokenService.RemoveSessionAsync(adminUser.Token!);
            await tokenService.RemoveSessionAsync(user.Token!);
        }
    }

    private static async Task<JsonElement> PostJson(HttpClient client, string url, object body)
    {
        using var response = await client.PostAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static int Code(JsonElement payload) => payload.GetProperty("code").GetInt32();
}
