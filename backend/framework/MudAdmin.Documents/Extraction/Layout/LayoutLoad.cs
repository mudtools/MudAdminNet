using Sdcb.SimdPaddleOCR;
using Sdcb.SimdPaddleOCR.Models.DocLayoutV4;
using Sdcb.SimdPaddleOCR.Models.TableClassification;
using Sdcb.SimdPaddleOCR.Models.TableStructure;

namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>
/// 版面模型加载结果：layout 失败即整体不可用；table / classifier 失败只降级对应能力（结构缺失→区域文本，分类缺失→Unknown）。
/// </summary>
internal sealed record LayoutLoad(PaddleOcrLayoutDetector? Layout,
    PaddleOcrTableStructureRecognizer? Table,
    PaddleOcrTableClassifier? Classifier,
    string? Reason);
