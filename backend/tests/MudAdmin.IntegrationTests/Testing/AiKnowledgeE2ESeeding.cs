using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.IntegrationTests.Testing;

/// <summary>
/// AI 知识库端到端种子：知识库、就绪文档与可见分段、资源授权、智能体草稿引用的提示词/模型资产。
/// 全部经 <see cref="WorkflowE2EHostFactory.Raw"/> 直落 SQLite，不触发索引管线（端到端只验证检索/编译/声明过滤链路）。
/// </summary>
internal static class AiKnowledgeE2ESeeding
{
    /// <summary>字符预算用例使用的分段正文字符数（超过单条账本上限 8000，保证两次精读即耗尽低档预算）。</summary>
    public const int BudgetChunkChars = 8_400;

    public static void SeedKnowledge(IFreeSql raw, long ownerId)
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        raw.Insert(new AiKnowledgeBase
        {
            Id = KnowledgeBaseOwnerId,
            Code = "e2e_kb_owner",
            Name = "端到端归属库",
            Description = "属主可见的可检索库",
            EmbeddingModelKey = EmbeddingModelKey,
            Status = AiKnowledgeStatus.Enabled,
            OwnerId = ownerId,
            GraphEnabled = true,
            OntologyEnabled = false,
            ClaimFilterEnabled = true,
            Version = 1,
        }).ExecuteAffrows();
        raw.Insert(new AiKnowledgeBase
        {
            Id = KnowledgeBaseGrantedId,
            Code = "e2e_kb_granted",
            Name = "端到端授权库",
            Description = "经资源授权对他用户可读的库",
            EmbeddingModelKey = EmbeddingModelKey,
            Status = AiKnowledgeStatus.Enabled,
            OwnerId = SystemConstants.SuperAdminUserId,
            GraphEnabled = false,
            OntologyEnabled = false,
            ClaimFilterEnabled = false,
            Version = 1,
        }).ExecuteAffrows();
        raw.Insert(new AiKnowledgeBase
        {
            Id = KnowledgeBaseHiddenId,
            Code = "e2e_kb_hidden",
            Name = "端到端隔离库",
            Description = "未授权用户不得读取的库",
            EmbeddingModelKey = EmbeddingModelKey,
            Status = AiKnowledgeStatus.Enabled,
            OwnerId = SystemConstants.SuperAdminUserId,
            CreateDept = HiddenDepartmentId,
            GraphEnabled = false,
            OntologyEnabled = false,
            ClaimFilterEnabled = false,
            Version = 1,
        }).ExecuteAffrows();
    }

    /// <summary>受限角色的部门数据范围（自定义）：只覆盖该部门，用于让未授权库在数据范围兜底下仍不可见。</summary>
    public const long ScopedDepartmentId = 500;
    public const long LimitedRoleId = 991;

    /// <summary>隔离库归属的部门：不在任何测试用户的自定义范围内。</summary>
    public const long HiddenDepartmentId = 999_999;

    public const long KnowledgeBaseOwnerId = 910_000_000_001;
    public const long KnowledgeBaseGrantedId = 910_000_000_002;
    public const long KnowledgeBaseHiddenId = 910_000_000_003;
    public const string EmbeddingModelKey = "e2e-embedding";

    /// <summary>写入一篇就绪文档与若干可见分段，返回文档与分段主键。</summary>
    public static (long DocumentId, long[] ChunkIds) SeedReadyDocument(IFreeSql raw, long knowledgeId,
        long ownerId, long documentId, params (long ChunkId, int ChunkNo, int Chars)[] chunks)
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var document = AiKnowledgeDocument.Create(knowledgeId, 9_000_000_000_000 + documentId,
            $"端到端文档{documentId}.txt", "text/plain", 1_024, ownerId, $"e2e_doc_{documentId}");
        document.Id = documentId;
        document.Status = AiKnowledgeDocumentStatus.Ready;
        document.ChunkCount = chunks.Length;
        document.IndexedAt = now;
        raw.Insert(document).ExecuteAffrows();

        var ids = new List<long>();
        foreach (var (chunkId, chunkNo, chars) in chunks)
        {
            var content = BuildContent(chars);
            var chunk = AiKnowledgeChunk.Create(documentId, knowledgeId, chunkNo, content, content.Length / 2,
                new byte[8], isVisible: true);
            chunk.Id = chunkId;
            raw.Insert(chunk).ExecuteAffrows();
            ids.Add(chunkId);
        }
        return (documentId, [.. ids]);
    }

    /// <summary>
    /// 写入受限数据范围角色：自定范围仅含 <see cref="ScopedDepartmentId"/>，并授予检索类工具。
    /// 无该角色时数据范围谓词退化为 null、AccessGuard 全员放行，且工具授权为空会裁掉全部需授权工具，
    /// 两者都会让权限与可见性断言失真。
    /// </summary>
    public static void SeedLimitedRole(IFreeSql raw)
    {
        raw.Insert(new SysRoleDept { RoleId = LimitedRoleId, DeptId = ScopedDepartmentId })
            .ExecuteAffrows();

        string[] toolKeys =
        [
            AiToolKeys.Retrieval(AiRetrievalToolNames.SearchKnowledge),
            AiToolKeys.Retrieval(AiRetrievalToolNames.ReadChunk),
            AiToolKeys.Retrieval(AiRetrievalToolNames.ListDocuments),
            AiToolKeys.Retrieval(AiRetrievalToolNames.GrepChunks),
            AiToolKeys.Retrieval(AiRetrievalToolNames.SearchMetadata),
        ];
        for (var index = 0; index < toolKeys.Length; index++)
        {
            var grant = SysAiToolGrant.Create(toolKeys[index], LimitedRoleId, 910_000_700_001 + index);
            raw.Insert(grant).ExecuteAffrows();
        }
    }

    /// <summary>给构造登录态附加受限角色，使可见性断言走真实的数据范围分支。</summary>
    public static void AttachLimitedDataScope(LoginUser user)
    {
        user.Roles.Add(new RoleDto(LimitedRoleId, "端到端受限角色", "e2e_limited_role",
            ((int)DataScopeType.Custom).ToString(System.Globalization.CultureInfo.InvariantCulture), null));
    }

    /// <summary>授予指定用户对单个知识库的读取位（与属主绕过互为补充）。</summary>
    public static void GrantRead(IFreeSql raw, long knowledgeId, long userId)
    {
        raw.Insert(new ResourceGrant
        {
            Id = 910_000_100_000 + knowledgeId * 10 + userId % 1000,
            ResourceType = AiKnowledgeResourceAccess.ResourceType,
            ResourceId = knowledgeId,
            SubjectType = ResourceGrantSubjects.User,
            SubjectId = userId,
            Actions = AiKnowledgeResourceAccess.ReadBit,
            CreateBy = SystemConstants.SuperAdminUserId,
            CreateTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        }).ExecuteAffrows();
    }

    /// <summary>写入智能体草稿引用所需的提示词与脚本化 Chat 模型资产。</summary>
    public static void SeedAgentAssets(IFreeSql raw)
    {
        var prompt = SysAiPrompt.Create("e2e_prompt", "端到端提示词",
            "你是知识库问答助手，只依据检索到的资料回答。", "端到端种子");
        prompt.Id = 910_000_200_001;
        prompt.Version = 1;
        raw.Insert(prompt).ExecuteAffrows();

        var model = SysAiModel.Create(ModelKey, SysAiModel.ChatModelType, "端到端脚本模型", "scripted",
            "http://127.0.0.1:1/v1", null, "scripted", 30, 12, null, SystemConstants.Yes,
            SystemConstants.Normal, SystemConstants.No, "端到端种子");
        model.Id = 910_000_200_002;
        raw.Insert(model).ExecuteAffrows();

        // 发布体检要求知识库声明的 Embedding 模型处于启用态，否则草稿不允许发布
        var embedding = SysAiModel.Create(EmbeddingModelKey, SysAiModel.EmbeddingModelType, "端到端向量模型",
            "scripted", "http://127.0.0.1:1/v1", null, "scripted", 30, 12, null, SystemConstants.No,
            SystemConstants.Normal, SystemConstants.No, "端到端种子", dimension: 2);
        embedding.Id = 910_000_200_003;
        raw.Insert(embedding).ExecuteAffrows();
    }

    public const string ModelKey = "e2e-chat-model";

    private static string BuildContent(int chars)
    {
        const string unit = "知识库证据文本";
        return string.Concat(Enumerable.Repeat(unit, Math.Max(1, chars / unit.Length + 1)))[..chars];
    }
}
