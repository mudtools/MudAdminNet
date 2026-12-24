# 图谱召回收益评测留档（R3）

本文档是《PRD-35-AI智能体与RAG高阶能力增强方案》中「图谱召回收益量化」项的落地留档：载体、指标口径、阈值、运行方式与结论归档位置。

## 1. 载体与边界

不新建独立评测工具，直接复用既有回归评测链 `AiEvalService`：新增 `RunGraphBenefitAsync(evalSetId, baseline, graph, multiHopCaseIds)`，在同一个评测集上对「基线策略（无图谱）」与「图谱策略（带图谱工具）」各跑一遍，单次运行覆盖 `用例数 × 2` 个执行组合，共用 `SemaphoreSlim(MaxEvalParallel)` 并发闸与事件落库。

评测策略用契约里的 `AiEvalStrategy.CitationFocused` 标记：仅图谱策略在裁判提示词中追加引用准确率口径（`citationAccuracy`），基线不注入该口径；非 JSON 或字段缺失时按缺省处理并计入不达标理由。

前置闸门：`Ai:Replay:Enabled`（总闸）与 `Ai:Replay:GraphBenefit:Enabled`（收益闸）必须同时为 true，否则拒绝发起且不落运行记录；标签相同直接拒绝。执行权走 `TryStartAsync` CAS，未命中时返回「不推荐」结论而不抛错（避免并发重复提交互相覆盖）。

## 2. 指标定义

多跳问题占比：调用方传入的 `multiHopCaseIds` 中落在评测集内的去重数量 ÷ 评测集用例总数。落在集外的 id 不计入，避免虚增样本结构占比。

答案质量增益：图谱策略平均分 − 基线策略平均分。平均分取裁判给出的归一化分数（0~1），单策略内按用例算术平均。

引用准确率：图谱策略侧 `citationAccuracy` 的均值；基线侧不采集，全部缺失时视为不达标。

## 3. 默认阈值

配置节 `Ai:Replay:GraphBenefit`（登记于 `backend/config.manifest.json`）：

| 键 | 默认值 | 含义 |
| --- | --- | --- |
| Enabled | true | 收益评测总闸；关闭时拒绝发起 |
| MinMultiHopRatio | 0.2 | 多跳问题占比下限，样本结构不足不推荐 |
| MinAnswerQualityLift | 0.1 | 答案质量增益下限 |
| MinCitationAccuracy | 0.6 | 图谱侧引用准确率下限 |

三项须同时达标才置 `Recommended=true`（允许默认推荐开启图谱抽取）；任一不达标则保持默认关闭，并在结论中逐条列出失败原因。阈值支持按部署调整，改动需重启 Api。

## 4. 运行方式

评测集先用生产轨迹经 `CreateSetFromRunAsync` 生成（查询、变量、终端期望自动提取），再准备两份策略：基线使用普通模型键，图谱策略在其上声明 `CitationFocused = true`，且标签必须不同。随后调用 `RunGraphBenefitAsync`，传入基线策略、图谱策略与多跳用例主键列表。

典型调用形态（服务端编排/API 层封装后暴露为管理端入口）：

```csharp
var summary = await evalService.RunGraphBenefitAsync(
    evalSetId,
    new AiEvalStrategy("基线", "model-a"),
    new AiEvalStrategy("图谱", "model-b", CitationFocused: true),
    multiHopCaseIds: [11, 12]);
```

单元测试位于 `backend/tests/MudAdmin.Modules.AiOrchestration.Tests/Runtime/AiGraphBenefitEvalTests.cs`，覆盖达标推荐、质量增益不足、引用准确率缺失、多跳样本不足与双闸关闭拒绝五类场景。

## 5. 结论归档

结论写入本次运行的 `sys_ai_eval_run.report_json`，节点名 `graphBenefit`，含以下字段：`baselineLabel`、`graphLabel`、`totalCases`、`multiHopCases`、`multiHopRatio`、`baselineAnswerQuality`、`graphAnswerQuality`、`answerQualityLift`、`graphCitationAccuracy`、`recommended`、`verdictReason`。运行终态为 Succeeded 或 Failed（失败时错误码 `GRAPH_BENEFIT_FAILED`），CAS 未命中时不产生终态报告。

样例结论（达标）：

```json
{
  "graphBenefit": {
    "baselineLabel": "基线",
    "graphLabel": "图谱",
    "totalCases": 2,
    "multiHopCases": 1,
    "multiHopRatio": 0.5,
    "baselineAnswerQuality": 0.5,
    "graphAnswerQuality": 0.9,
    "answerQualityLift": 0.4,
    "graphCitationAccuracy": 0.8,
    "recommended": true,
    "verdictReason": "三项指标均达阈值，可默认推荐开启图谱"
  }
}
```

样例结论（不达标）：`recommended=false`，`verdictReason` 形如「多跳问题占比 0.1000 低于阈值 0.2000；引用准确率缺失或低于阈值 0.6000」，逐项可追溯。

## 6. 与方案正文的关系

PRD §FR-D.7 规定：图谱能力在入库主干前须量化收益，达阈值方可默认推荐开启；未达标保持默认关闭。本留档即该条款的执行口径——评测在部署级闸门保护下进行（默认不改变任何线上行为），结论以运行报告为准留档，后续如需调整默认开启策略，只依据 `graphBenefit.recommended` 与阈值配置决策。
