/**
 * 回归评测与回放共享契约（三端唯一类型来源）。
 *
 * 与后端对应关系：
 * - `AiEvalSetView/AiEvalCaseView/AiEvalSetDetail` → `MudAdmin.Modules.AiOrchestration.Models.AiEvalDtos`
 *   （GET ai/orchestration/eval/sets、/sets/{setId}）
 * - `AiEvalSetCreateRequestPayload/AiEvalBatchRunRequestPayload` → 同名请求体
 *   （POST sets/from-runs、sets/{setId}/runs）
 * - `AiEvalRunView/AiEvalReport/AiEvalStrategyReport/AiEvalCaseScore`
 *   → `AiEvalModels` / `AiEvalDtos`（GET runs/{runId}；report 为 camelCase 落库 JSON 的解析结果）
 * - `AiExecutionEventRow` → `MudAdmin.Api.Contracts.AI`（GET replay/timeline）
 * - `AiReplayDiffReport/AiReplayNodeDiff` → `AiReplayContracts`（GET replay/diff）
 * - `AiWorkflowRunSummary` → `AiOrchestrationContracts`（GET eval/source-runs，生产轨迹候选）
 *
 * 该文件禁止引入任何运行时依赖：只用 type/interface。雪花 ID 在全局 JSON 管线中
 * 按字符串返回，这里保持内联联合，避免子路径产物耦合。
 */

/** 评测运行主键（超 JS 安全整数，按字符串口径）。 */
export type AiEvalId = number | string;

/**
 * 评测运行状态（与后端 `AiEvalRunStatuses` 对齐）：
 * Pending → Running → Succeeded/Failed，终态不可逆。
 */
export type AiEvalRunStatus = 'Failed' | 'Pending' | 'Running' | 'Succeeded';

/** 评测集列表项：不含用例明细，列表页只展示用例数。 */
export interface AiEvalSetView {
  id: AiEvalId;
  name: string;
  description?: null | string;
  ownerUserId?: null | number | string;
  agentId: number | string;
  agentVersionId: number | string;
  casesCount: number;
  createTime?: null | string;
}

/** 评测用例明细：输入/期望为 JSON 字符串（建集时由服务端从生产轨迹提取）。 */
export interface AiEvalCaseView {
  id: AiEvalId;
  title: string;
  inputJson: string;
  expectationJson: string;
  /** 来源生产轨迹；服务端从事件时间线提取后期望与该轨迹一致 */
  sourceRunId?: null | number | string;
  /** 达标阈值：分数 ≥ 阈值即通过 */
  threshold: number;
}

/** 评测集详情：集合信息 + 全部用例（按主键升序，执行顺序稳定）。 */
export interface AiEvalSetDetail {
  set: AiEvalSetView;
  cases: AiEvalCaseView[];
}

/**
 * 由生产轨迹创建评测集的入参。
 * 归属人恒取当前登录用户（服务端忽略客户端传入），防止越权挂名。
 */
export interface AiEvalSetCreateRequestPayload {
  name: string;
  description?: null | string;
  agentId: number | string;
  agentVersionId: number | string;
  /** 来源生产轨迹（sys_ai_workflow_run 主键），至少一条 */
  sourceRunIds: Array<number | string>;
  /** 达标阈值，0~1，缺省 0.6 */
  threshold?: number;
}

/**
 * 由单条生产轨迹创建评测集的入参（POST sets/from-run）：
 * 仅成功（completed）/停止（stopped）终态可作数据源；期望缺省以该 run 实际输出为基线。
 */
export interface AiEvalFromRunRequestPayload {
  runId: number | string;
  label: string;
  expectation?: null | string;
}

/** 评测执行模式：live 真实模型执行 / recorded 按来源轨迹录制载荷确定性回放。 */
export type AiEvalReplayMode = 'live' | 'recorded';

/** 单个评测策略入参：模型键必填；replayMode 默认 live。 */
export interface AiEvalStrategyRequestPayload {
  label: string;
  modelKey: string;
  replayMode?: AiEvalReplayMode;
  citationFocused?: boolean;
}

/** 批跑入参：至少一个策略；执行总数为「用例数 × 策略数」。 */
export interface AiEvalBatchRunRequestPayload {
  strategies: AiEvalStrategyRequestPayload[];
}

/** 一次「用例 × 策略」的评分：passed 按该用例阈值判定。 */
export interface AiEvalCaseScore {
  caseId: AiEvalId;
  strategyLabel: string;
  modelKey: string;
  score: number;
  passed: boolean;
  reason: string;
  status: string;
  inputTokens: number;
  outputTokens: number;
  /** 引用准确率（仅策略声明关注引用时由裁判给出） */
  citationAccuracy?: null | number;
  replayMode?: null | string;
}

/** 按策略聚合的回归指标。 */
export interface AiEvalStrategyReport {
  label: string;
  modelKey: string;
  total: number;
  passed: number;
  avgScore: number;
  inputTokens: number;
  outputTokens: number;
  /** 有值用例的均值 */
  avgCitationAccuracy?: null | number;
  replayMode?: null | string;
}

/**
 * 单条用例相对基线的回归结论：Drift = 基线分 − 当前分，仅漂移达到阈值时登记。
 * 与后端 `AiEvalRegression` 同名字段。
 */
export interface AiEvalRegression {
  caseId: AiEvalId;
  strategyLabel: string;
  baselineScore: number;
  currentScore: number;
  drift: number;
  replayMode?: null | string;
}

/** 图谱收益评测结论（仅图谱收益评测写入，普通批跑为 null）。 */
export interface AiEvalGraphBenefitSummary {
  baselineLabel: string;
  graphLabel: string;
  totalCases: number;
  multiHopCases: number;
  multiHopRatio: number;
  baselineAnswerQuality: number;
  graphAnswerQuality: number;
  answerQualityLift: number;
  graphCitationAccuracy?: null | number;
  recommended: boolean;
  verdictReason: string;
}

/** 评测回归报告：report_json 的 camelCase 解析结果；未完成时为 null。 */
export interface AiEvalReport {
  evalSetId: AiEvalId;
  finishedAtUtc: string;
  strategies: AiEvalStrategyReport[];
  cases: AiEvalCaseScore[];
  graphBenefit?: AiEvalGraphBenefitSummary | null;
  /** 有可用基线且漂移达阈值时非空；告警口径与 Ai:Eval:AutoRegression:DriftThreshold 一致 */
  regressions?: AiEvalRegression[] | null;
}

/** 评测运行详情：聚合指标 + 解析后的回归报告。 */
export interface AiEvalRunView {
  id: AiEvalId;
  evalSetId: AiEvalId;
  strategyLabel: string;
  status: AiEvalRunStatus | string;
  totalCases: number;
  passedCases: number;
  avgScore: number;
  errorCode?: null | string;
  errorMessage?: null | string;
  startedAt?: null | string;
  finishedAt?: null | string;
  report?: AiEvalReport | null;
}

/** 生产编排运行摘要：评测集来源轨迹与回放时间线的候选选择器数据源。 */
export interface AiWorkflowRunSummary {
  runId: AiEvalId;
  runKey: string;
  /** chat 交互对话 / automation 自动运行 */
  source: string;
  agentId: number | string;
  agentVersionId: number | string;
  /** config / graph；只有 graph 运行才有节点级事件时间线 */
  orchestrationMode: string;
  status: string;
  currentNodeId?: null | string;
  usedNodes: number;
  budgetNodes: number;
  usedTokens: number;
  budgetTokens: number;
  startedAt: string;
  finishedAt?: null | string;
  errorCode?: null | string;
  forkedFromCheckpointId?: null | number | string;
}

/** 来源轨迹查询条件（GET eval/source-runs）。 */
export interface AiEvalSourceRunQuery {
  agentId: number | string;
  limit?: number;
}

/**
 * append-only 执行事件行（回放/时间线读取口径）：
 * seq 为单调逻辑时钟，payloadJson 的结构随 eventType 变化，前端只做原样展示。
 */
export interface AiExecutionEventRow {
  eventId: AiEvalId;
  seq: number;
  parentEventId?: null | number | string;
  eventType: string;
  nodeId?: null | string;
  payloadJson: string;
  createdAt: string;
}

/** 两次运行的单节点差异：输出正文、命中路由与可选工具序列/错误码对比。 */
export interface AiReplayNodeDiff {
  nodeId: string;
  leftContent?: null | string;
  rightContent?: null | string;
  leftNextNodeId?: null | string;
  rightNextNodeId?: null | string;
  contentChanged: boolean;
  routeChanged: boolean;
  toolSequenceDiff?: boolean | null;
  errorCodeLeft?: null | string;
  errorCodeRight?: null | string;
}

/** 检查点摘要：不含画布正文 StateJson。 */
export interface AiCheckpointSummary {
  checkpointId: AiEvalId;
  runId: AiEvalId;
  nodeId?: null | string;
  cursor: number;
  createTime?: null | string;
  usedNodes: number;
  status?: null | string;
}

/** 从检查点分叉新运行请求。 */
export interface AiReplayForkPayload {
  runId: AiEvalId;
  checkpointId: AiEvalId;
  variables?: Record<string, unknown>;
  nodeOutputs?: Record<string, { content?: null | string }>;
  runKey?: string;
}

/** 分叉新运行结果。 */
export interface AiReplayForkResult {
  newRunId: AiEvalId;
  newRunKey: string;
}

/** 两次运行的 diff 汇总：一致节点数 + 逐节点差异。 */
export interface AiReplayDiffReport {
  leftRunId: AiEvalId;
  rightRunId: AiEvalId;
  equalNodes: number;
  differences: AiReplayNodeDiff[];
}
