# 知识库召回评测样本集（FR-KB-09）

本目录是 AI 知识库召回评测的**版本化样本事实源**，供两处消费：

1. `tests/MudAdmin.Modules.AiKnowledge.Tests/Retrieval/RecallEvaluationTests.cs`——离线召回指标基线（命中率、引用准确率、误挂率、延迟）；
2. `AiEvalService` / `SysAiEvalSet/Case/Run`——需要人工录入评测集时，可按 `id` 逐条落库为 `SysAiEvalCase`（`question` → `input_json.query`，`expectedChunkIds` → 期望引用）。

## 文件与场景

| 文件 | 场景 | 条数 |
|---|---|---|
| `single-turn.jsonl` | 单库直查（含同义/变体问法） | 20 |
| `multi-kb-fusion.jsonl` | 多库融合（同一问句跨两个知识库取证据） | 8 |
| `no-hit.jsonl` | 无命中（语料中不存在答案，考察误挂抑制） | 6 |
| `multi-hop-long-doc.jsonl` | 多跳/长文档（长文 20 章，压 TopK 与相似块干扰） | 10 |

合计 44 条，覆盖 PRD 要求的四类场景。

## 字段约定

```json
{"id":"st-001","category":"single-turn","question":"默认的分块策略是什么",
 "variants":["默认切块策略"],"knowledgeIds":[100],
 "expectedDocs":["分块策略.md"],"expectedChunks":["分块策略.md#1"],
 "expectedKeyword":"递归分块","tags":["chunking","default"]}
```

- `id`：全局唯一，落库为 `SysAiEvalCase` 时的业务主键参照。
- `category`：四类场景之一；回归报告按类别分组。
- `question`：用户问句原文。
- `variants`：多查询扩展用的同义写法（`AlternativeQueries`），可为空数组。
- `knowledgeIds`：本次检索的知识库作用域；多库融合样本为 `[100,200]`。
- `expectedDocs` / `expectedChunks`：期望证据。`expectedChunks` 形如 `文件名#段号`，是命中率与引用准确率的判据。
- `expectedKeyword`：期望段落中的特征词，仅用于「样本与语料一致性」自检（语料改动后若不同步会被测试立刻发现）。
- `tags`：自由标签，便于按能力维度筛选回归。
- 无命中样本：`expectedDocs`/`expectedChunks` 为空数组，`expectNoHit` 为 `true`。

## 指标口径（与 baseline 对齐）

- **Recall@K / MRR**：仅在可答样本（`expectedChunks` 非空）上统计，命中 = 前 K 条引用中出现任期望分段。
- **引用准确率**：可答样本返回的引用中，落在期望分段集合内的比例。
- **误挂率**：可答样本中「有引用但零命中」的查询占比。
- **无命中样本**：只作场景覆盖与模式校验，不参与上述指标——代理哈希向量的相似度基线偏高，绝对得分阈值不可比；接入真实 embedding 后再补 abstention 口径。
- **P95 延迟**：由带 `Category=Performance`、需 `MUDADMIN_PERF_EVAL=1` 的基准用例产出（内置向量库 10 万分段扫描，20 次取 P95），落在 `tests/MudAdmin.Modules.AiKnowledge.Tests/Retrieval/Fixtures/perf-baseline.json`，不混入召回基线；判定允许 25% 环境噪声容差，超过即视为真实劣化。

## 基线

- 召回基线：`tests/MudAdmin.Modules.AiKnowledge.Tests/Retrieval/Fixtures/recall-baseline.json`（schema 2，含上述全部指标）。
- 性能基线：`tests/MudAdmin.Modules.AiKnowledge.Tests/Retrieval/Fixtures/perf-baseline.json`。
- 变更涉及召回/分块/融合时必须输出 diff 并经人工签核；基线只允许上调（棘轮）。

## RAGFlow 参考值（手工录入）

RAGFlow 论文/演示给出的召回收益为**量级参考**，非本仓库基线，禁止直接当作验收阈值：其官方文档宣称 DeepDoc + 模板切块相对朴素切分在多个基准上提升约 5%~35%（不同基准差异大）。本期所有数字结论以本仓库baseline diff 为准。
