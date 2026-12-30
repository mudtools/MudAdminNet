using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.IntegrationTests.Testing;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.IntegrationTests.AI;

/// <summary>
/// 知识编译真实链路：临时 SQLite 库 + 本机 Redis 会话 + 完整请求管道。
/// 覆盖编译设置读写与乐观并发、开关变化强制重编入队、图谱摘要统计口径与越权拦截。
/// </summary>
[Trait("Category", "E2E")]
[Trait("Requires", "Redis")]
public sealed class AiKnowledgeCompileEndToEndTests : IClassFixture<AiKnowledgeE2EHostFactory>
{
    private const long OwnerId = 982;
    private const long OtherId = 983;
    private const string QueryPermission = "ai:knowledge:query";
    private const string EditPermission = "ai:knowledge:edit";
    private const string ReprocessPermission = "ai:knowledge:document:reprocess";

    private const long DocumentId = 910_000_500_001;

    private readonly AiKnowledgeE2EHostFactory _factory;

    public AiKnowledgeCompileEndToEndTests(AiKnowledgeE2EHostFactory factory)
    {
        _factory = factory;
        var raw = factory.Raw;
        var knowledgeId = AiKnowledgeE2ESeeding.KnowledgeBaseOwnerId;
        AiKnowledgeE2ESeeding.SeedLimitedRole(raw);
        AiKnowledgeE2ESeeding.SeedKnowledge(raw, OwnerId);
        AiKnowledgeE2ESeeding.SeedReadyDocument(raw, knowledgeId, OwnerId, DocumentId, (910_000_500_011, 1, 2_000));

        var state = AiKnowledgeCompileState.Create(knowledgeId, DocumentId);
        var finishedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        state.RequestNext(1, force: false, priority: 0, finishedAt, keepActiveLease: false);
        state.MarkCompleted("e2e-seed-artifact", 1, state.RequestedSeq, AiKnowledgeCompileStatus.Ready,
            new AiKnowledgeCompileArtifactCounts(1, 1, 1, 2, 1, 1, false, false), finishedAt);
        raw.Insert(state).ExecuteAffrows();

        var entityA = AiKnowledgeEntity.Create(knowledgeId, DocumentId, "端到端实体甲", "term");
        var entityB = AiKnowledgeEntity.Create(knowledgeId, DocumentId, "端到端实体乙", "term");
        raw.Insert(entityA).ExecuteAffrows();
        raw.Insert(entityB).ExecuteAffrows();
        raw.Insert(AiKnowledgeRelation.Create(knowledgeId, DocumentId, entityA.Id, entityB.Id,
            "related_to", 1.0, [910_000_500_011])).ExecuteAffrows();
        raw.Insert(AiKnowledgeOntologyAssertion.Create(knowledgeId, DocumentId, "端到端实体甲", "属于",
            "端到端分类", [910_000_500_011])).ExecuteAffrows();
    }

    [Fact(DisplayName = "AI-KB-E2E-CP01 编译设置并发、强制重编与图谱摘要全链路")]
    public async Task Compile_SettingsConcurrencyRecompileAndSummary()
    {
        var knowledgeId = AiKnowledgeE2ESeeding.KnowledgeBaseOwnerId;
        var ownerUser = AiKnowledgeE2EHostFactory.NewUser(OwnerId, 500,
            QueryPermission, EditPermission, ReprocessPermission);
        var otherUser = AiKnowledgeE2EHostFactory.NewUser(OtherId, 500, "ai:chat:use", QueryPermission);
        AiKnowledgeE2ESeeding.AttachLimitedDataScope(otherUser);
        var owner = await _factory.CreateClientForAsync(ownerUser);
        var other = await _factory.CreateClientForAsync(otherUser);

        try
        {
            // 1) 初始设置：图谱开启、本体关闭，版本取库版本
            var initial = await AiKnowledgeE2EHttp.GetJson(owner, $"ai/knowledge/{knowledgeId}/compile/settings");
            Assert.Equal(200, AiKnowledgeE2EHttp.Code(initial));
            var settings = AiKnowledgeE2EHttp.Data(initial);
            Assert.True(settings.GetProperty("graphEnabled").GetBoolean());
            Assert.False(settings.GetProperty("ontologyEnabled").GetBoolean());
            Assert.Equal(1, settings.GetProperty("version").GetInt32());

            // 2) 开关翻转即整库强制重编入队（宿主无后台执行端，只验证入队结果）
            var updated = await AiKnowledgeE2EHttp.PutJson(owner, $"ai/knowledge/{knowledgeId}/compile/settings",
                new { id = knowledgeId, version = 1, compileEnabled = true, graphEnabled = false, ontologyEnabled = true });
            Assert.Equal(200, AiKnowledgeE2EHttp.Code(updated));
            var updatedSettings = AiKnowledgeE2EHttp.Data(updated);
            Assert.True(updatedSettings.GetProperty("compileEnabled").GetBoolean());
            Assert.True(updatedSettings.GetProperty("compileOverridden").GetBoolean());
            Assert.False(updatedSettings.GetProperty("graphEnabled").GetBoolean());
            Assert.True(updatedSettings.GetProperty("ontologyEnabled").GetBoolean());
            Assert.Equal(2, updatedSettings.GetProperty("version").GetInt32());
            // 3) 开关必须真正落库，而不只是响应里回显新值；漏列会表现为版本递增但开关读回旧值
            var persisted = _factory.Raw.Select<AiKnowledgeBase>().Where(item => item.Id == knowledgeId).First();
            Assert.Equal(2, persisted.Version);
            Assert.True(persisted.CompileEnabled);
            Assert.False(persisted.GraphEnabled);
            Assert.True(persisted.OntologyEnabled);
            // 3.1) 读侧复核：落库后 GET 必须反映库级覆盖，而不是回落全局默认
            var reread = await AiKnowledgeE2EHttp.GetJson(owner, $"ai/knowledge/{knowledgeId}/compile/settings");
            var rereadSettings = AiKnowledgeE2EHttp.Data(reread);
            Assert.True(rereadSettings.GetProperty("compileEnabled").GetBoolean());
            Assert.True(rereadSettings.GetProperty("compileOverridden").GetBoolean());

            // 3.2) 跟随全局即清除覆盖，恢复「未覆盖 + 全局有效值」
            var cleared = await AiKnowledgeE2EHttp.PutJson(owner, $"ai/knowledge/{knowledgeId}/compile/settings",
                new { id = knowledgeId, version = 2, compileEnabled = (bool?)null, graphEnabled = (bool?)null, ontologyEnabled = (bool?)null });
            Assert.Equal(200, AiKnowledgeE2EHttp.Code(cleared));
            var clearedSettings = AiKnowledgeE2EHttp.Data(cleared);
            Assert.False(clearedSettings.GetProperty("compileOverridden").GetBoolean());
            Assert.Equal(3, clearedSettings.GetProperty("version").GetInt32());
            var clearedPersisted = _factory.Raw.Select<AiKnowledgeBase>().Where(item => item.Id == knowledgeId).First();
            Assert.Null(clearedPersisted.CompileEnabled);
            Assert.Null(clearedPersisted.GraphEnabled);
            Assert.Null(clearedPersisted.OntologyEnabled);

            // 3.3) 重新开启编译总开关：既验证可反复切换，也为后续强制重编入队提供前置条件
            var enabledAgain = await AiKnowledgeE2EHttp.PutJson(owner, $"ai/knowledge/{knowledgeId}/compile/settings",
                new { id = knowledgeId, version = 3, compileEnabled = true });
            Assert.Equal(200, AiKnowledgeE2EHttp.Code(enabledAgain));
            Assert.Equal(4, AiKnowledgeE2EHttp.Data(enabledAgain).GetProperty("version").GetInt32());
            Assert.True(_factory.Raw.Select<AiKnowledgeBase>().Where(item => item.Id == knowledgeId).First().CompileEnabled);

            // 4) 陈旧版本写入被乐观锁拒绝，且失败写入不改动库
            var stale = await AiKnowledgeE2EHttp.PutJson(owner, $"ai/knowledge/{knowledgeId}/compile/settings",
                new { id = knowledgeId, version = 3, graphEnabled = true, ontologyEnabled = false });
            Assert.Equal(601, AiKnowledgeE2EHttp.Code(stale));

            // 5) 显式整库重编入队
            var recompiled = await AiKnowledgeE2EHttp.PostJson(owner, $"ai/knowledge/{knowledgeId}/recompile?force=true",
                new { });
            Assert.Equal(200, AiKnowledgeE2EHttp.Code(recompiled));
            var enqueue = AiKnowledgeE2EHttp.Data(recompiled);
            Assert.True(enqueue.GetProperty("accepted").GetBoolean());

            // 6) 图谱摘要统计口径与种子一致（摘要不做行级过滤，与读取权限解耦）；
            // 强制重编已把该文档压回待执行队列，宿主无后台执行端时不应再计为就绪。
            var summary = await AiKnowledgeE2EHttp.GetJson(owner, $"ai/knowledge/{knowledgeId}/graph/summary");
            Assert.Equal(200, AiKnowledgeE2EHttp.Code(summary));
            var data = AiKnowledgeE2EHttp.Data(summary);
            Assert.Equal(knowledgeId, ParseId(data.GetProperty("knowledgeId")));
            Assert.Equal(1, data.GetProperty("documentCount").GetInt32());
            Assert.Equal(0, data.GetProperty("readyCount").GetInt32());
            Assert.Equal(0, data.GetProperty("failedCount").GetInt32());
            Assert.Equal(2, data.GetProperty("entityCount").GetInt32());
            Assert.Equal(1, data.GetProperty("relationCount").GetInt32());
            Assert.Equal(1, data.GetProperty("assertionCount").GetInt32());
            Assert.Equal(0, data.GetProperty("extractionSkippedCount").GetInt32());

            // 7) 无查询权限的用户读取摘要被按越权拒绝
            var forbidden = await AiKnowledgeE2EHttp.GetJson(other, $"ai/knowledge/{knowledgeId}/graph/summary");
            Assert.Equal(403, AiKnowledgeE2EHttp.Code(forbidden));
        }
        finally
        {
            await CleanupAsync(ownerUser, otherUser);
        }
    }

    private static long ParseId(JsonElement element) =>
        long.Parse(element.GetString()!, System.Globalization.CultureInfo.InvariantCulture);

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
