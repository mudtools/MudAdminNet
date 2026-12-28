using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Domain.AI;
using MudAdmin.IntegrationTests.Testing;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.IntegrationTests.Ai;

/// <summary>
/// 声明过滤真实链路（Warning 档）：临时 SQLite 库 + 本机 Redis 会话 + 完整请求管道。
/// 覆盖无证据句的尾部提示、原文保留，以及核验计量的真实 token 归集。
/// </summary>
[Trait("Category", "E2E")]
[Trait("Requires", "Redis")]
public sealed class AiClaimFilterWarningEndToEndTests : IClassFixture<AiKnowledgeE2EHostFactory>
{
    private const long OwnerId = 984;
    private const string ChatPermission = "ai:chat:use";
    private const string DocumentText =
        "资料明确记载了该结论。该结论可以推广到所有场景。资料同时给出了对照数据。以上信息与检索片段一致。";

    private readonly AiKnowledgeE2EHostFactory _factory;

    public AiClaimFilterWarningEndToEndTests(AiKnowledgeE2EHostFactory factory)
    {
        _factory = factory;
        var raw = factory.Raw;
        AiKnowledgeE2ESeeding.SeedKnowledge(raw, OwnerId);
        AiKnowledgeE2ESeeding.SeedReadyDocument(raw, AiKnowledgeE2ESeeding.KnowledgeBaseOwnerId, OwnerId,
            910_000_600_001, (910_000_600_011, 1, 1_600));
        AiKnowledgeE2ESeeding.GrantRead(raw, AiKnowledgeE2ESeeding.KnowledgeBaseOwnerId, OwnerId);
        AiKnowledgeE2ESeeding.SeedLimitedRole(raw);
        AiKnowledgeE2ESeeding.SeedAgentAssets(raw);
    }

    [Fact(DisplayName = "AI-KB-E2E-CF01 无证据句提示与核验计量（Warning）")]
    public async Task ClaimFilter_WarningNoticeAndMetering()
    {
        var scripted = _factory.ScriptedClient;
        var ownerUser = AiKnowledgeE2EHostFactory.NewUser(OwnerId, 500,
            ChatPermission, "ai:agent:add", "ai:agent:publish");
        // 检索类工具需角色授权才挂载，登录态带上受限角色走真实授权分支
        AiKnowledgeE2ESeeding.AttachLimitedDataScope(ownerUser);
        var owner = await _factory.CreateClientForAsync(ownerUser);

        try
        {
            var agentId = await AiKnowledgeE2EHttp.CreateAndPublishAgentAsync(owner, "e2e_agent_claim_warning",
                new[] { AiKnowledgeE2ESeeding.KnowledgeBaseOwnerId }, [AiRetrievalToolNames.ReadChunk]);

            scripted.Reset();
            scripted.EnqueueTool("read_chunk", AiKnowledgeE2EHttp.ChunkArgs(910_000_600_001, 910_000_600_011));
            // 引用标记独立成句置于末尾，避免与待检论断句合并后被声明过滤整句剔除
            scripted.EnqueueAnswer(DocumentText + " [ID:1]");
            scripted.SetClaimReply(
                "{\"items\":[{\"index\":0,\"prob\":0.95},{\"index\":1,\"prob\":0.1}," +
                "{\"index\":2,\"prob\":0.9},{\"index\":3,\"prob\":0.85}]}");

            var reply = await AiKnowledgeE2EHttp.ChatAsync(owner, agentId, "依据资料回答");

            var answer = reply.GetProperty("content").GetString() ?? string.Empty;
            Assert.Contains("以下表述未在检索资料中找到充分依据，请谨慎参考：", answer);
            Assert.Contains("该结论可以推广到所有场景。", answer);
            Assert.True(reply.GetProperty("citations").GetArrayLength() >= 1);

            var usage = _factory.Raw.Select<SysAiUsage>()
                .Where(item => item.Scene == AiUsageScenes.ClaimReview && item.UserId == OwnerId)
                .ToList();
            Assert.NotEmpty(usage);
            Assert.All(usage, item => Assert.True(item.Success));
            Assert.All(usage, item =>
            {
                Assert.True(item.InputTokens > 0);
                Assert.True(item.OutputTokens > 0);
            });
        }
        finally
        {
            await CleanupAsync(ownerUser);
        }
    }

    private async Task CleanupAsync(params LoginUser[] users)
    {
        using var scope = _factory.Services.CreateScope();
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

/// <summary>
/// 声明过滤真实链路（Strict 档）：低置信句被改写为「根据资料无法确认」，高置信句保留。
/// </summary>
[Trait("Category", "E2E")]
[Trait("Requires", "Redis")]
public sealed class AiClaimFilterStrictEndToEndTests
{
    private const long OwnerId = 985;
    private const string ChatPermission = "ai:chat:use";
    private const string DocumentText =
        "资料明确记载了该结论。该结论可以推广到所有场景。资料同时给出了对照数据。以上信息与检索片段一致。";

    [Fact(DisplayName = "AI-KB-E2E-CF02 无证据句改写（Strict）")]
    public async Task ClaimFilter_StrictRewritesUnsupportedClaims()
    {
        await using var factory = new AiKnowledgeE2EHostFactory { ClaimFilterMode = AiRagOptions.ClaimFilterModeStrict };
        var raw = factory.Raw;
        AiKnowledgeE2ESeeding.SeedKnowledge(raw, OwnerId);
        AiKnowledgeE2ESeeding.SeedReadyDocument(raw, AiKnowledgeE2ESeeding.KnowledgeBaseOwnerId, OwnerId,
            910_000_600_101, (910_000_600_111, 1, 1_600));
        AiKnowledgeE2ESeeding.GrantRead(raw, AiKnowledgeE2ESeeding.KnowledgeBaseOwnerId, OwnerId);
        AiKnowledgeE2ESeeding.SeedLimitedRole(raw);
        AiKnowledgeE2ESeeding.SeedAgentAssets(raw);

        var scripted = factory.ScriptedClient;
        var ownerUser = AiKnowledgeE2EHostFactory.NewUser(OwnerId, 500,
            ChatPermission, "ai:agent:add", "ai:agent:publish");
        AiKnowledgeE2ESeeding.AttachLimitedDataScope(ownerUser);
        var owner = await factory.CreateClientForAsync(ownerUser);

        try
        {
            var agentId = await AiKnowledgeE2EHttp.CreateAndPublishAgentAsync(owner, "e2e_agent_claim_strict",
                new[] { AiKnowledgeE2ESeeding.KnowledgeBaseOwnerId }, [AiRetrievalToolNames.ReadChunk]);

            scripted.Reset();
            scripted.EnqueueTool("read_chunk", AiKnowledgeE2EHttp.ChunkArgs(910_000_600_101, 910_000_600_111));
            scripted.EnqueueAnswer(DocumentText);
            scripted.SetClaimReply(
                "{\"items\":[{\"index\":0,\"prob\":0.95},{\"index\":1,\"prob\":0.1}," +
                "{\"index\":2,\"prob\":0.9},{\"index\":3,\"prob\":0.85}]}");

            var reply = await AiKnowledgeE2EHttp.ChatAsync(owner, agentId, "依据资料回答");

            var answer = reply.GetProperty("content").GetString() ?? string.Empty;
            Assert.Contains("根据资料无法确认", answer);
            Assert.DoesNotContain("该结论可以推广到所有场景。", answer);
            Assert.Contains("资料明确记载了该结论。", answer);

            var usage = raw.Select<SysAiUsage>()
                .Where(item => item.Scene == AiUsageScenes.ClaimReview && item.UserId == OwnerId)
                .ToList();
            Assert.NotEmpty(usage);
            Assert.All(usage, item => Assert.True(item.Success));
        }
        finally
        {
            using var scope = factory.Services.CreateScope();
            var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
            if (!string.IsNullOrEmpty(ownerUser.Token))
            {
                await tokenService.RemoveSessionAsync(ownerUser.Token);
            }
        }
    }
}
