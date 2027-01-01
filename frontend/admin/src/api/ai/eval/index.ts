import type { PageResult } from '@/api/common';
import type {
  AiCheckpointSummary,
  AiEvalBatchRunRequestPayload,
  AiEvalFromRunRequestPayload,
  AiEvalId,
  AiEvalRunOpsFilter,
  AiEvalRunOpsItem,
  AiEvalRunView,
  AiEvalSetCreateRequestPayload,
  AiEvalSetDetail,
  AiEvalSetView,
  AiEvalSourceRunQuery,
  AiExecutionEventRow,
  AiReplayDiffReport,
  AiReplayForkPayload,
  AiReplayForkResult,
  AiWorkflowRunSummary,
} from '@mud/contracts/ai';

import { runtime } from '@/runtime';

enum Api {
  root = '/ai/orchestration/eval',
  sets = '/ai/orchestration/eval/sets',
}

/** 列表默认与最大条数（与后端 ResolveLimit 一致，避免前端静默截断） */
export const AI_EVAL_SET_LIMIT = 100;

/**
 * 评测集列表：仅本人（超管全部），按创建时间倒序。
 * 权限码 ai:eval:list。
 */
export function aiEvalSets(limit: number = AI_EVAL_SET_LIMIT) {
  return runtime.http.get<AiEvalSetView[]>(Api.sets, { params: { limit } });
}

/** 评测集详情（含用例明细）：非归属人且非超管不可见。权限码 ai:eval:list。 */
export function aiEvalSetDetail(setId: AiEvalId) {
  return runtime.http.get<AiEvalSetDetail>(`${Api.sets}/${setId}`);
}

/**
 * 由生产轨迹创建评测集：逐条轨迹提取 query + 初始变量与终端输出作为期望。
 * 归属人恒取当前登录用户；权限码 ai:eval:manage。
 */
export function aiEvalCreateFromRuns(data: AiEvalSetCreateRequestPayload) {
  return runtime.http.postWithMsg<AiEvalSetDetail>(
    `${Api.sets}/from-runs`,
    data,
  );
}

/**
 * 由单条生产轨迹创建评测集（POST sets/from-run）：
 * 仅成功/停止终态可作数据源；期望缺省以该 run 实际输出为基线。权限码 ai:eval:manage。
 */
export function aiEvalCreateFromRun(data: AiEvalFromRunRequestPayload) {
  return runtime.http.postWithMsg<AiEvalSetDetail>(
    `${Api.sets}/from-run`,
    data,
  );
}

/** 按多个策略批量执行评测集并返回回归报告；权限码 ai:eval:manage。 */
export function aiEvalBatchRun(
  setId: AiEvalId,
  data: AiEvalBatchRunRequestPayload,
) {
  return runtime.http.postWithMsg<AiEvalRunView>(
    `${Api.sets}/${setId}/runs`,
    data,
  );
}

/**
 * 评测集的运行记录：供「运行报告」入口回看历史批跑，按创建时间倒序。
 * 归属校验复用评测集口径；权限码 ai:eval:list。
 */
export function aiEvalSetRuns(setId: AiEvalId, limit?: number) {
  return runtime.http.get<AiEvalRunView[]>(`${Api.sets}/${setId}/runs`, {
    params: limit ? { limit } : undefined,
  });
}

/** 评测运行详情与回归报告：经评测集归属校验后可见。权限码 ai:eval:list。 */
export function aiEvalRunDetail(runId: AiEvalId) {
  return runtime.http.get<AiEvalRunView>(`${Api.root}/runs/${runId}`);
}

/** 评测运行运维分页（跨评测集；非超管仅本人评测集；权限码 ai:eval:list） */
export function aiEvalRunOpsPage(params: AiEvalRunOpsFilter) {
  return runtime.http.get<PageResult<AiEvalRunOpsItem>>(
    `${Api.root}/runs/ops/page`,
    { params },
  );
}

/**
 * 生产运行的事件时间线：afterSeq 为空时全量拉取，非空时增量拉取，供前端轮询渲染。
 * 只读事件表，无副作用；权限码 ai:eval:list。
 */
export function aiEvalTimeline(runId: AiEvalId, afterSeq?: null | number) {
  return runtime.http.get<AiExecutionEventRow[]>(
    `${Api.root}/replay/timeline`,
    {
      params: afterSeq && afterSeq > 0 ? { runId, afterSeq } : { runId },
    },
  );
}

/** 两次运行的节点级 diff（输出正文、命中路由、工具序列与错误码差异）；权限码 ai:eval:list。 */
export function aiEvalDiff(leftRunId: AiEvalId, rightRunId: AiEvalId) {
  return runtime.http.get<AiReplayDiffReport>(`${Api.root}/replay/diff`, {
    params: { leftRunId, rightRunId },
  });
}

/** 运行检查点摘要列表（不含 StateJson）；权限码 ai:eval:list。 */
export function aiEvalCheckpoints(runId: AiEvalId) {
  return runtime.http.get<AiCheckpointSummary[]>(
    `${Api.root}/replay/checkpoints`,
    { params: { runId } },
  );
}

/** 从检查点分叉新运行（原运行与检查点不变，写审计事件）；权限码 ai:eval:manage。 */
export function aiEvalForkCheckpoint(data: AiReplayForkPayload) {
  return runtime.http.postWithMsg<AiReplayForkResult>(
    `${Api.root}/replay/fork`,
    data,
  );
}

/**
 * 生产编排运行候选：供「由轨迹建集」与回放时间线选择运行。
 * 只读；权限码 ai:eval:list。
 */
export function aiEvalSourceRuns(query: AiEvalSourceRunQuery) {
  return runtime.http.get<AiWorkflowRunSummary[]>(`${Api.root}/source-runs`, {
    params: query,
  });
}
