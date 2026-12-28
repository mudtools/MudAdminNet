using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Domain.AI;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.AI.Tools;
using MudAdmin.IntegrationTests.Testing;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.IntegrationTests.Ai;

/// <summary>
/// Agentic 检索真实链路：临时 SQLite 库 + 本机 Redis 会话 + 完整请求管道。
/// 覆盖智能体绑定期的 ReadBit 校验、绑定集合与每轮 ReadBit 的可见性交集、精读/列举工具、
/// 低档字符预算耗尽信封，以及引用只回填本轮实际读到的可见分段。
/// </summary>
[Trait("Category", "E2E")]
[Trait("Requires", "Redis")]
public sealed class AiAgenticRetrievalEndToEndTests : IClassFixture<AiKnowledgeE2EHostFactory>
{
    private const long OwnerId = 980;
    private const long OtherId = 981;
    private const string ChatPermission = "ai:chat:use";

    private const long OwnerDocumentId = 910_000_300_001;
    private const long GrantedDocumentId = 910_000_300_002;
    private const long HiddenDocumentId = 910_000_300_003;
    private const long OwnerChunkOne = 910_000_400_001;
    private const long OwnerChunkTwo = 910_000_400_002;
    private const long GrantedChunk = 910_000_400_003;
    private const long HiddenChunk = 910_000_400_004;

    private static readonly long[] ExpectedGrantedDocuments = [GrantedDocumentId];
    private static readonly long[] ExpectedOwnerChunks = [OwnerChunkOne, OwnerChunkTwo];
    private static readonly string[] ExpectedScopedCalls = ["list_documents", "read_chunk", "read_chunk"];

    /// <summary>本用例编排实际发起的检索工具名，随草稿声明进发布快照白名单。</summary>
    private static readonly string[] RetrievalToolNames =
    [
        AiToolCatalog.CurrentUserToolName,
        AiToolCatalog.ServerTimeToolName,
        AiRetrievalToolNames.SearchKnowledge,
        AiRetrievalToolNames.ReadChunk,
        AiRetrievalToolNames.ListDocuments,
        AiRetrievalToolNames.GrepChunks,
        AiRetrievalToolNames.SearchMetadata,
    ];

    private readonly AiKnowledgeE2EHostFactory _factory;

    public AiAgenticRetrievalEndToEndTests(AiKnowledgeE2EHostFactory factory)
    {
        _factory = factory;
        var raw = factory.Raw;
        AiKnowledgeE2ESeeding.SeedLimitedRole(raw);
        AiKnowledgeE2ESeeding.SeedKnowledge(raw, OwnerId);
        AiKnowledgeE2ESeeding.SeedReadyDocument(raw, AiKnowledgeE2ESeeding.KnowledgeBaseOwnerId, OwnerId,
            OwnerDocumentId,
            (OwnerChunkOne, 1, AiKnowledgeE2ESeeding.BudgetChunkChars),
            (OwnerChunkTwo, 2, AiKnowledgeE2ESeeding.BudgetChunkChars));
        AiKnowledgeE2ESeeding.SeedReadyDocument(raw, AiKnowledgeE2ESeeding.KnowledgeBaseGrantedId,
            SystemConstants.SuperAdminUserId, GrantedDocumentId, (GrantedChunk, 1, 1_200));
        AiKnowledgeE2ESeeding.SeedReadyDocument(raw, AiKnowledgeE2ESeeding.KnowledgeBaseHiddenId,
            SystemConstants.SuperAdminUserId, HiddenDocumentId, (HiddenChunk, 1, AiKnowledgeE2ESeeding.BudgetChunkChars));
        AiKnowledgeE2ESeeding.GrantRead(raw, AiKnowledgeE2ESeeding.KnowledgeBaseGrantedId, OwnerId);
        AiKnowledgeE2ESeeding.GrantRead(raw, AiKnowledgeE2ESeeding.KnowledgeBaseGrantedId, OtherId);
        AiKnowledgeE2ESeeding.SeedAgentAssets(raw);
    }

    [Fact(DisplayName = "AI-KB-E2E-AG01 绑定权限、可见性交集、字符预算与引用回填全链路")]
    public async Task AgenticRetrieval_BindingVisibilityBudgetAndCitations()
    {
        var scripted = _factory.ScriptedClient;
        var ownerUser = AiKnowledgeE2EHostFactory.NewUser(OwnerId, 500, ChatPermission, "ai:agent:add", "ai:agent:publish");
        var otherUser = AiKnowledgeE2EHostFactory.NewUser(OtherId, 500, ChatPermission);
        AiKnowledgeE2ESeeding.AttachLimitedDataScope(ownerUser);
        AiKnowledgeE2ESeeding.AttachLimitedDataScope(otherUser);
        var owner = await _factory.CreateClientForAsync(ownerUser);
        var other = await _factory.CreateClientForAsync(otherUser);

        try
        {
            // 1) 绑定期权：无 ReadBit 的隔离库不得进入绑定集合
            var rejected = await AiKnowledgeE2EHttp.PostJson(owner, "ai/agent/draft", new
            {
                agentKey = "e2e_agent_rejected",
                name = "越权绑定助手",
                config = new
                {
                    mode = "single",
                    modelKey = AiKnowledgeE2ESeeding.ModelKey,
                    prompt = new { promptKey = "e2e_prompt", version = 1 },
                    knowledge = new
                    {
                        recallEnabled = true,
                        retrievalMode = "agentic",
                        ids = new[] { AiKnowledgeE2ESeeding.KnowledgeBaseHiddenId },
                    },
                },
            });
            Assert.NotEqual(200, AiKnowledgeE2EHttp.Code(rejected));

            // 2) 属主绑定自有库与授权库并发布
            var agentId = await AiKnowledgeE2EHttp.CreateAndPublishAgentAsync(owner, "e2e_agent_agentic",
            [
                AiKnowledgeE2ESeeding.KnowledgeBaseOwnerId,
                AiKnowledgeE2ESeeding.KnowledgeBaseGrantedId,
            ], RetrievalToolNames, AiAgenticDepths.Low);

            // 3) 仅授权库可见的用户：清单只出现授权库文档，绑定外/无权限分段一律 not_found
            scripted.Reset();
            scripted.EnqueueTool("list_documents");
            scripted.EnqueueTool("read_chunk", AiKnowledgeE2EHttp.ChunkArgs(HiddenDocumentId, HiddenChunk));
            scripted.EnqueueTool("read_chunk", AiKnowledgeE2EHttp.ChunkArgs(GrantedDocumentId, GrantedChunk));
            scripted.EnqueueAnswer("已核对授权范围内的资料。");

            var scoped = await AiKnowledgeE2EHttp.ChatAsync(other, agentId, "列出你可见的资料并读取授权分段");

            var results = scripted.ToolResults;
            Assert.Equal(ExpectedScopedCalls, scripted.CallNames);
            Assert.True(results[1].Contains("not_found"),
                string.Join("\n---\n", results) + "\nTOOLS=" + string.Join(",", scripted.SeenToolNames));
            Assert.DoesNotContain("not_found", results[2]);
            using (var documents = JsonDocument.Parse(results[0]))
            {
                var ids = documents.RootElement.GetProperty("documents").EnumerateArray()
                    .Select(node => node.GetProperty("documentId").GetInt64()).ToArray();
                Assert.Equal(ExpectedGrantedDocuments, ids);
            }

            // 4) 属主多轮精读：两次精读耗尽低档字符预算，第三次检索工具被预算信封拦截
            scripted.Reset();
            scripted.EnqueueTool("read_chunk", AiKnowledgeE2EHttp.ChunkArgs(OwnerDocumentId, OwnerChunkOne));
            scripted.EnqueueTool("read_chunk", AiKnowledgeE2EHttp.ChunkArgs(OwnerDocumentId, OwnerChunkTwo));
            scripted.EnqueueTool("list_documents");
            // 收口回答按提示词规范标注 [ID:n]：引用绑定只保留回答真正引用的片段
            scripted.EnqueueAnswer("根据 [ID:1] 与 [ID:2] 两段资料，结论如下。");

            var budgeted = await AiKnowledgeE2EHttp.ChatAsync(owner, agentId, "精读两段资料后给出结论");

            var budgetResults = scripted.ToolResults;
            Assert.DoesNotContain("budget_exhausted", budgetResults[0]);
            Assert.DoesNotContain("budget_exhausted", budgetResults[1]);
            Assert.Contains("retrieval_budget_exhausted", budgetResults[2]);

            // 5) 引用只回填本轮实际读到且被回答引用的可见分段；主键类字段对外为字符串
            var citations = budgeted.GetProperty("citations").EnumerateArray().ToArray();
            Assert.Equal(2, citations.Length);
            Assert.All(citations, citation =>
                Assert.Equal(AiKnowledgeE2ESeeding.KnowledgeBaseOwnerId,
                    ParseId(citation.GetProperty("knowledgeId"))));
            Assert.Equal(ExpectedOwnerChunks,
                citations.Select(citation => ParseId(citation.GetProperty("chunkId"))).Order());
        }
        finally
        {
            await CleanupAsync(ownerUser, otherUser);
        }
    }

    private static long ParseId(JsonElement element)
        => long.Parse(element.GetString()!, System.Globalization.CultureInfo.InvariantCulture);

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
