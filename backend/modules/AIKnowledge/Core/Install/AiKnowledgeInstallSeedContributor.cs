using MudAdmin.Infrastructure.Abstractions.Install;

namespace MudAdmin.Modules.AiKnowledge.Install;

/// <summary>
/// AI 知识库安装种子：只声明模块字典（文档处理状态、向量同步状态、解析档位、OCR 失败分类）。
/// 菜单与按钮仍在核心种子内，本贡献者不重复声明；显式登记主键段后安装向导不再告警。
/// </summary>
public sealed class AiKnowledgeInstallSeedContributor : IInstallSeedContributor
{
    public string ModuleName => "AiKnowledge";

    public int Order => 130;

    /// <summary>
    /// AI 知识库主键段：菜单段为模块预留（当前菜单沿用核心种子 ID）；
    /// 字典段从模块字典基线 +2000 起独立成块，避开文档中心占用的 [基线, 基线+1000)。
    /// </summary>
    public SeedIdRange? IdRange => new(
        1761400000000030000L,
        1761400000000031000L,
        InstallSeedIdRanges.ModuleDictStart + 2000L,
        InstallSeedIdRanges.ModuleDictStart + 3000L);

    public ModuleSeedData GetSeedData() =>
        new([], BuildDictTypes(), BuildDictData(), [], []);

    private static List<DictTypeSeed> BuildDictTypes() =>
    [
        new(InstallSeedIdRanges.ModuleDictStart + 2000L, "AI 知识库文档状态", "ai_knowledge_doc_status"),
        new(InstallSeedIdRanges.ModuleDictStart + 2001L, "AI 知识库向量同步状态", "ai_knowledge_vector_sync_status"),
        new(InstallSeedIdRanges.ModuleDictStart + 2002L, "AI 知识库解析档位", "ai_knowledge_ocr_mode"),
        new(InstallSeedIdRanges.ModuleDictStart + 2003L, "AI 知识库 OCR 失败分类", "ai_knowledge_ocr_failure_kind")
    ];

    // 取值与后端常量保持一致：AiKnowledgeDocumentStatus / AiKnowledgeVectorSyncStatus /
    // AiKnowledgeOcrMode / DocumentOcrFailureKind（None 表示无失败，不作为展示项）。
    private static List<DictDataSeed> BuildDictData() =>
    [
        new(InstallSeedIdRanges.ModuleDictStart + 2100L, "ai_knowledge_doc_status", "待处理", "Pending", 1, "info"),
        new(InstallSeedIdRanges.ModuleDictStart + 2101L, "ai_knowledge_doc_status", "处理中", "Processing", 2, "primary"),
        new(InstallSeedIdRanges.ModuleDictStart + 2102L, "ai_knowledge_doc_status", "已就绪", "Ready", 3, "success"),
        new(InstallSeedIdRanges.ModuleDictStart + 2103L, "ai_knowledge_doc_status", "失败", "Failed", 4, "danger"),
        new(InstallSeedIdRanges.ModuleDictStart + 2104L, "ai_knowledge_doc_status", "已取消", "Cancelled", 5, "default"),

        new(InstallSeedIdRanges.ModuleDictStart + 2200L, "ai_knowledge_vector_sync_status", "待同步", "Pending", 1, "info"),
        new(InstallSeedIdRanges.ModuleDictStart + 2201L, "ai_knowledge_vector_sync_status", "同步中", "Syncing", 2, "primary"),
        new(InstallSeedIdRanges.ModuleDictStart + 2202L, "ai_knowledge_vector_sync_status", "已同步", "Synced", 3, "success"),
        new(InstallSeedIdRanges.ModuleDictStart + 2203L, "ai_knowledge_vector_sync_status", "同步失败", "Failed", 4, "danger"),

        new(InstallSeedIdRanges.ModuleDictStart + 2300L, "ai_knowledge_ocr_mode", "基础", "Basic", 1),
        new(InstallSeedIdRanges.ModuleDictStart + 2301L, "ai_knowledge_ocr_mode", "增强", "Enhanced", 2),
        new(InstallSeedIdRanges.ModuleDictStart + 2302L, "ai_knowledge_ocr_mode", "视觉", "Vision", 3),

        new(InstallSeedIdRanges.ModuleDictStart + 2400L, "ai_knowledge_ocr_failure_kind", "OCR 引擎不可用", "EngineUnavailable", 1, "danger"),
        new(InstallSeedIdRanges.ModuleDictStart + 2401L, "ai_knowledge_ocr_failure_kind", "OCR 预算耗尽", "BudgetExhausted", 2, "danger"),
        new(InstallSeedIdRanges.ModuleDictStart + 2402L, "ai_knowledge_ocr_failure_kind", "未识别到文本", "NoTextFound", 3, "danger"),
        new(InstallSeedIdRanges.ModuleDictStart + 2403L, "ai_knowledge_ocr_failure_kind", "文件格式不支持", "Unsupported", 4, "danger"),
        new(InstallSeedIdRanges.ModuleDictStart + 2404L, "ai_knowledge_ocr_failure_kind", "文件损坏", "Corrupted", 5, "danger"),
        new(InstallSeedIdRanges.ModuleDictStart + 2405L, "ai_knowledge_ocr_failure_kind", "单页处理超时", "PageTimeout", 6, "danger")
    ];

    public Task<string?> SeedAsync(ISeedDataAccess seed, CancellationToken cancellationToken) =>
        Task.FromResult<string?>(null);
}
