using MudAdmin.Api.Contracts.Documents;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Hosting.Configuration.Consistency.Rules;

/// <summary>
/// AI 知识库 OCR 模型规格与执行档位护栏。
/// </summary>
internal sealed class AiKnowledgeOcrConfigRules : IConfigConsistencyRule
{
    public IReadOnlyList<ConfigIssue> Evaluate(ConfigCheckContext context)
    {
        var issues = new List<ConfigIssue>();

        var rag = context.GetSection("Ai:Rag");
        var ragDefaults = new AiRagOptions();

        // OCR 模型规格（docs/需求说明-06-AI知识库.md）：非法值会让抽取静默落回 Small 并在 digest 里产生
        // “配置改了但摘要没变”的错觉，因此启动期直接拒绝。
        var ocrModelSize = rag.GetValue("OcrModelSize", ragDefaults.OcrModelSize);
        if (!DocumentOcrModelSizeParser.IsValid(ocrModelSize))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:OcrModelSize 仅支持 Tiny、Small、Medium"));
        }
        // OCR 执行档位：非法值一律 Error 拒绝启动，与 OcrModelSize 同口径。
        var ocr = context.GetSection("Ai:Rag:Ocr");
        var ocrDefaults = new AiRagOcrOptions();
        var backend = ocr.GetValue("Backend", ocrDefaults.Backend);
        if (!OcrBackendKindParser.IsValid(backend))
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:Ocr:Backend 仅支持 Cpu、Auto、Vulkan、Metal"));
        }
        else if (string.Equals(backend, "Metal", StringComparison.OrdinalIgnoreCase) && !OperatingSystem.IsMacOS())
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Warning,
                "Ai:Rag:Ocr:Backend=Metal 仅在 macOS 上可用，非 mac 平台将回退 CPU；如无 Mac 部署请改为 Cpu/Auto"));
        }
        var ocrConcurrency = ocr.GetValue("Concurrency", ocrDefaults.Concurrency);
        var lineWorkerCount = ocr.GetValue("LineWorkerCount", ocrDefaults.LineWorkerCount);
        var detIntraOpThreads = ocr.GetValue("DetIntraOpThreads", ocrDefaults.DetIntraOpThreads);
        var preprocessWorkerCount = ocr.GetValue("PreprocessWorkerCount", ocrDefaults.PreprocessWorkerCount);
        var detLimitSideLength = ocr.GetValue("DetLimitSideLength", ocrDefaults.DetLimitSideLength);
        var detBoxThreshold = ocr.GetValue("DetBoxThreshold", ocrDefaults.DetBoxThreshold);
        var detUnclipRatio = ocr.GetValue("DetUnclipRatio", ocrDefaults.DetUnclipRatio);
        var detMaxCandidates = ocr.GetValue("DetMaxCandidates", ocrDefaults.DetMaxCandidates);
        var recBatchLines = ocr.GetValue("RecBatchLines", ocrDefaults.RecBatchLines);
        var spaceGapRatio = ocr.GetValue("SpaceGapRatio", ocrDefaults.SpaceGapRatio);
        var pageTimeoutSeconds = ocr.GetValue("PageTimeoutSeconds", ocrDefaults.PageTimeoutSeconds);
        var lowConfidenceThreshold = ocr.GetValue("LowConfidenceThreshold", ocrDefaults.LowConfidenceThreshold);
        if (ocrConcurrency is < 1 or > 16 || lineWorkerCount is < 0 || detIntraOpThreads is < 0
            || preprocessWorkerCount is < 0 || preprocessWorkerCount > 16)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:Ocr:Concurrency 必须为 1..16；LineWorkerCount/DetIntraOpThreads 不能为负；PreprocessWorkerCount 为 0..16"));
        }
        if (detLimitSideLength is < 32 or > 4096 || detBoxThreshold is < 0 or > 1
            || detUnclipRatio is < 1 or > 3 || detMaxCandidates is < 1 or > 10_000)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:Ocr 的 Det* 参数越界：DetLimitSideLength 32..4096、DetBoxThreshold 0..1、DetUnclipRatio 1..3、DetMaxCandidates 1..10000"));
        }
        // RecBatchLines 显式 0 会被组件构造直接抛 ArgumentOutOfRangeException，启动期拒绝而不是首次识别时崩。
        if (recBatchLines < 0)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:Ocr:RecBatchLines 不能为负；0 表示不显式设置（CPU 逐行 / GPU 自动 16）"));
        }
        if (spaceGapRatio is < 0 or > 10)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:Ocr:SpaceGapRatio 必须在 0..10 之间"));
        }
        if (pageTimeoutSeconds is < 5 or > 600)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:Ocr:PageTimeoutSeconds 必须在 5..600 之间"));
        }
        if (lowConfidenceThreshold is < 0 or > 1)
        {
            issues.Add(new ConfigIssue(ConfigIssueLevel.Error,
                "Ai:Rag:Ocr:LowConfidenceThreshold 必须在 0..1 之间"));
        }

        return issues;
    }
}
