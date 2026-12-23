using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Domain.AI;

using MudAdmin.IntegrationTests.Testing;

namespace MudAdmin.IntegrationTests.Ai;

/// <summary>
/// 回答反馈真实链路（PRD FR-3/FR-5/FR-6）：临时 SQLite 库 + 本机 Redis 会话 + 完整请求管道。
/// 覆盖提交/更新/清空、历史回显（含 Token 与耗时）、越权同语义、服务端校验，以及管理端只读统计明细。
/// </summary>
[Trait("Category", "E2E")]
[Trait("Requires", "Redis")]
public sealed class AiFeedbackEndToEndTests(WorkflowE2EHostFactory factory)
    : IClassFixture<WorkflowE2EHostFactory>
{
    private const long OwnerId = 970;
    private const long OtherId = 971;
    private const long AdminId = 972;
    private const string Permission = "ai:chat:use";
    private const string UsagePermission = "ai:usage:list";

    private static readonly string[] SingleIncorrect = ["incorrect"];
    private static readonly string[] InvalidTag = ["not_a_code"];
    private static readonly string[] IncorrectIrrelevant = ["incorrect", "irrelevant"];
    private static readonly string[] FourKnownTags =
        ["incorrect", "irrelevant", "incomplete", "outdated"];
    private static readonly string[] OtherIncorrectOther = ["other", "incorrect", "other"];

    [Fact(DisplayName = "AI-FB-E2E-01 赞踩切换、历史回显、越权隔离与管理端统计全链路")]
    public async Task Feedback_FullChain_WithHistoryAndAdmin()
    {
        var suffix = Guid.NewGuid().ToString("N");
        var sessionId = $"fb-e2e-{suffix}";
        SeedSession(sessionId, OwnerId);

        var ownerUser = WorkflowE2EHostFactory.NewUser(OwnerId, 500, Permission);
        var otherUser = WorkflowE2EHostFactory.NewUser(OtherId, 500, Permission);
        var adminUser = WorkflowE2EHostFactory.NewUser(AdminId, 500, UsagePermission);
        var owner = await factory.CreateClientForAsync(ownerUser);
        var other = await factory.CreateClientForAsync(otherUser);
        var admin = await factory.CreateClientForAsync(adminUser);

        try
        {
            // 1) 点赞：单击即 good，历史接口原样回显
            var good = await PutFeedback(owner, sessionId, 2, new { rating = "good" });
            Assert.Equal(200, Code(good));
            Assert.Equal("good", Feedback(good).GetProperty("rating").GetString());

            var history = await GetJson(owner, $"/ai/session/{sessionId}/turns");
            Assert.Equal(200, Code(history));
            var assistant = Turn(history, 2);
            Assert.Equal("good", assistant.GetProperty("feedback").GetProperty("rating").GetString());
            // FR-5：历史轮次同时回显本轮运行指标，供详情浮层展示
            Assert.Equal(80, assistant.GetProperty("inputTokens").GetInt32());
            Assert.Equal(20, assistant.GetProperty("outputTokens").GetInt32());
            Assert.Equal(1500, assistant.GetProperty("durationMs").GetInt32());

            // 2) 非归属人写入被按「不存在」拒绝，且不改变归属人的反馈（不泄漏存在性）
            var forbidden = await PutFeedback(other, sessionId, 2,
                new { rating = "bad", reasonTags = SingleIncorrect });
            Assert.NotEqual(200, Code(forbidden));
            var afterForbidden = Turn(await GetJson(owner, $"/ai/session/{sessionId}/turns"), 2);
            Assert.Equal("good", afterForbidden.GetProperty("feedback").GetProperty("rating").GetString());

            // 3) 切换点踩并带原因标签与备注；原因标签按稳定码保序回显
            var bad = await PutFeedback(owner, sessionId, 2, new
            {
                rating = "bad",
                reasonTags = IncorrectIrrelevant,
                comment = "答非所问",
            });
            Assert.Equal(200, Code(bad));
            Assert.Equal("bad", Feedback(bad).GetProperty("rating").GetString());
            Assert.Equal("incorrect|irrelevant", string.Join('|',
                Feedback(bad).GetProperty("reasonTags").EnumerateArray().Select(node => node.GetString())));

            // 4) 管理端总览与明细（FR-6）：只读、窗口过滤、摘要截断与引用数
            var overview = await GetJson(admin, "/ai/feedback/overview?days=7");
            Assert.Equal(200, Code(overview));
            Assert.True(overview.GetProperty("data").GetProperty("totalAssistantTurns").GetInt64() >= 1);
            Assert.True(overview.GetProperty("data").GetProperty("ratedCount").GetInt64() >= 1);
            Assert.True(overview.GetProperty("data").GetProperty("badCount").GetInt64() >= 1);

            var list = await GetJson(admin, "/ai/feedback/list?days=7&rating=bad&pageSize=20");
            Assert.Equal(200, Code(list));
            var row = list.GetProperty("data").GetProperty("rows").EnumerateArray()
                .SingleOrDefault(item => item.GetProperty("sessionId").GetString() == sessionId);
            Assert.True(row.ValueKind != JsonValueKind.Undefined);
            Assert.Equal("bad", row.GetProperty("rating").GetString());
            Assert.True(row.GetProperty("contentSnippet").GetString()!.Length <= 201);
            Assert.True(row.GetProperty("comment").GetString() == "答非所问");

            // 5) 权限：无 ai:usage:list 的普通用户访问管理端统计应 403
            var denied = await GetJson(owner, "/ai/feedback/overview?days=7");
            Assert.Equal(403, Code(denied));

            // 6) 清空反馈幂等：DELETE 后历史不再回显反馈
            var cleared = await DeleteFeedback(owner, sessionId, 2);
            Assert.Equal(200, Code(cleared));
            var afterClear = Turn(await GetJson(owner, $"/ai/session/{sessionId}/turns"), 2);
            Assert.True(IsMissingOrNull(afterClear, "feedback"));
        }
        finally
        {
            await CleanupAsync(ownerUser, otherUser, adminUser);
        }
    }

    [Fact(DisplayName = "AI-FB-E2E-02 服务端二次校验：评级、标签、备注、角色与会话归属")]
    public async Task Feedback_ServerValidation_RejectsBadPayloads()
    {
        var suffix = Guid.NewGuid().ToString("N");
        var sessionId = $"fb-e2e-{suffix}";
        SeedSession(sessionId, OwnerId);

        var ownerUser = WorkflowE2EHostFactory.NewUser(OwnerId, 500, Permission);
        var owner = await factory.CreateClientForAsync(ownerUser);
        try
        {
            Assert.NotEqual(200, Code(await PutFeedback(owner, sessionId, 2, new { rating = "neutral" })));
            Assert.NotEqual(200, Code(await PutFeedback(owner, sessionId, 2,
                new { rating = "bad", reasonTags = InvalidTag })));
            Assert.NotEqual(200, Code(await PutFeedback(owner, sessionId, 2,
                new { rating = "bad", reasonTags = FourKnownTags })));
            Assert.NotEqual(200, Code(await PutFeedback(owner, sessionId, 2,
                new { rating = "bad", comment = new string('备', 201) })));

            // 用户行不可反馈；不存在会话与不存在轮次同语义
            Assert.NotEqual(200, Code(await PutFeedback(owner, sessionId, 1, new { rating = "good" })));
            Assert.NotEqual(200, Code(await PutFeedback(owner, sessionId, 99, new { rating = "good" })));
            Assert.NotEqual(200, Code(await PutFeedback(owner, $"missing-{suffix}", 2, new { rating = "good" })));

            // 边界值：备注恰好 200 字、标签去重保序且好评强制清空原因与备注
            var exact = await PutFeedback(owner, sessionId, 2,
                new { rating = "bad", comment = new string('好', 200) });
            Assert.Equal(200, Code(exact));
            Assert.Equal(200, exact.GetProperty("data").GetProperty("comment").GetString()!.Length);

            var deduped = await PutFeedback(owner, sessionId, 2, new
            {
                rating = "bad",
                reasonTags = OtherIncorrectOther,
            });
            Assert.Equal(200, Code(deduped));
            Assert.Equal("other|incorrect", string.Join('|',
                Feedback(deduped).GetProperty("reasonTags").EnumerateArray().Select(node => node.GetString())));

            var goodWithNoise = await PutFeedback(owner, sessionId, 2, new
            {
                rating = "good",
                reasonTags = SingleIncorrect,
                comment = "应被清空",
            });
            Assert.Equal(200, Code(goodWithNoise));
            Assert.Empty(Feedback(goodWithNoise).GetProperty("reasonTags").EnumerateArray());
            Assert.True(IsMissingOrNull(Feedback(goodWithNoise), "comment"));
        }
        finally
        {
            await CleanupAsync(ownerUser);
        }
    }

    private void SeedSession(string sessionId, long userId)
    {
        var now = DateTime.UtcNow;
        var raw = factory.Raw;
        var sessionPk = Id();
        raw.Insert(new SysAiChatSession
        {
            Id = sessionPk,
            UserId = userId,
            SessionId = sessionId,
            ModelKey = "m-e2e",
            Title = sessionId,
            TurnCount = 1,
            LastMessageAt = now.AddHours(-1),
            CreateTime = now.AddHours(-1),
        }).ExecuteAffrows();

        raw.Insert(new SysAiChatTurn
        {
            Id = Id(),
            SessionPk = sessionPk,
            Seq = 1,
            ContextGeneration = 0,
            Role = SysAiChatTurn.RoleUser,
            Content = "问题",
            CreateTime = now.AddHours(-1),
        }).ExecuteAffrows();

        raw.Insert(new SysAiChatTurn
        {
            Id = Id(),
            SessionPk = sessionPk,
            Seq = 2,
            ContextGeneration = 0,
            Role = SysAiChatTurn.RoleAssistant,
            Content = new string('答', 250),
            ModelKey = "m-e2e",
            InputTokens = 80,
            OutputTokens = 20,
            DurationMs = 1500,
            CreateTime = now.AddMinutes(-30),
        }).ExecuteAffrows();
    }

    private static long Id() => Math.Abs(Guid.NewGuid().GetHashCode());

    private static async Task<JsonElement> PutFeedback(HttpClient client, string sessionId, int seq, object body)
    {
        using var response = await client.PutAsJsonAsync($"/ai/session/{sessionId}/turns/{seq}/feedback", body);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> DeleteFeedback(HttpClient client, string sessionId, int seq)
    {
        using var response = await client.DeleteAsync($"/ai/session/{sessionId}/turns/{seq}/feedback");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> GetJson(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static JsonElement Feedback(JsonElement root) => root.GetProperty("data");

    private static JsonElement Turn(JsonElement root, int seq)
        => root.GetProperty("data").GetProperty("turns").EnumerateArray()
            .Single(turn => turn.GetProperty("seq").GetInt32() == seq);

    private static int Code(JsonElement root) => root.GetProperty("code").GetInt32();

    /// <summary>全局序列化忽略 null，缺失与 JSON null 同义（清空反馈后历史不再回显）。</summary>
    private static bool IsMissingOrNull(JsonElement root, string property)
        => !root.TryGetProperty(property, out var value) || value.ValueKind == JsonValueKind.Null;

    private async Task CleanupAsync(params LoginUser[] users)
    {
        using var scope = factory.Services.CreateScope();
        var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
        foreach (var user in users)
        {
            if (!string.IsNullOrEmpty(user.Token))
            {
                await tokenService.RemoveSessionAsync(user.Token);
            }
        }
    }
}
