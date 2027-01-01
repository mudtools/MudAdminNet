import type { AiAgentDraftPrefill } from '@/api/ai/agent/model';
import type { PageResult } from '@/api/common';
import type {
  AiAgentTemplateApplyRequest,
  AiAgentTemplateDto,
  AiExecutionEventRow,
  AiNodeComponentDescriptor,
  AiOrchestrationCompileResult,
  AiOrchestrationPendingSnapshot,
  AiOrchestrationResumeResult,
  AiRunRecordId,
  AiWorkflowDsl,
  AiWorkflowRunOpsFilter,
  AiWorkflowRunOpsItem,
  AiWorkflowRunSummary,
} from '@mud/contracts/ai';

import { runtime } from '@/runtime';

enum Api {
  compile = '/ai/orchestration/compile',
  components = '/ai/orchestration/components',
  runs = '/ai/orchestration/runs',
  templateRoot = '/ai/orchestration/templates',
}

/** 组件描述符清单：调色板分组、paramSchema 与输出契约的单一事实来源（禁止前端硬编码节点清单） */
export function aiOrchestrationComponents() {
  return runtime.http.get<AiNodeComponentDescriptor[]>(Api.components);
}

/**
 * 编译校验 DSL：保存/发布体检与前端即时镜像共用同一后端编译器。
 * 失败时 issues 携带 nodeId + field，由编排面板按二元组回显定位。
 */
export function aiOrchestrationCompile(dsl: AiWorkflowDsl) {
  return runtime.http.post<AiOrchestrationCompileResult>(Api.compile, { dsl });
}

/**
 * 会话维度「我的运行」时间线（交互链路 graph 运行列表）。
 * sessionId 为空时后端返回空列表而非报错。
 */
export function aiOrchestrationRuns(sessionId: string, limit?: number) {
  return runtime.http.get<AiWorkflowRunSummary[]>(Api.runs, {
    params: {
      sessionId,
      ...(limit !== undefined && limit > 0 ? { limit } : {}),
    },
  });
}

/** 编排图运行运维分页（跨来源全量视图；权限码 ai:workflow-run:list） */
export function aiOrchestrationRunOpsPage(params: AiWorkflowRunOpsFilter) {
  return runtime.http.get<PageResult<AiWorkflowRunOpsItem>>(
    `${Api.runs}/ops/page`,
    { params },
  );
}

/** 编排图运行事件时间线（只读事件表；权限码 ai:workflow-run:list） */
export function aiOrchestrationRunTimeline(runId: AiRunRecordId) {
  return runtime.http.get<AiExecutionEventRow[]>(
    `${Api.runs}/${runId}/timeline`,
  );
}

/** 按 runId 拉取挂起快照（断线重连重渲染待办卡片）；非挂起态返回 null。 */
export function aiOrchestrationPending(runId: number | string) {
  return runtime.http.get<AiOrchestrationPendingSnapshot | null>(
    `${Api.runs}/${runId}/pending`,
  );
}

/** 恢复挂起运行：注入用户填写内容或审批结论，CAS + 租约单飞推进一次。 */
export function aiOrchestrationResume(
  runId: number | string,
  runKey: string,
  payload: Record<string, unknown>,
) {
  return runtime.http.post<AiOrchestrationResumeResult>(
    `${Api.runs}/${runId}/resume`,
    { runKey, payload },
  );
}

/** 内置模板库列表：可按画布分类筛选，按主键升序 */
export function aiAgentTemplates(canvasCategory?: string) {
  return runtime.http.get<AiAgentTemplateDto[]>(Api.templateRoot, {
    params: canvasCategory ? { canvasCategory } : undefined,
  });
}

/** 模板详情（含完整编排图），供只读预览 */
export function aiAgentTemplatePreview(templateKey: string) {
  return runtime.http.get<AiAgentTemplateDto>(
    `${Api.templateRoot}/${templateKey}`,
  );
}

/**
 * 套用为草稿预填载荷：服务端不落库，返回既有 POST ai/agent/draft 的入参。
 * 知识库选择同时替换 DSL 检索节点占位并作为草稿知识引用。
 */
export function aiAgentTemplateApply(
  templateKey: string,
  data?: AiAgentTemplateApplyRequest,
) {
  return runtime.http.post<AiAgentDraftPrefill>(
    `${Api.templateRoot}/${templateKey}/apply`,
    data ?? {},
  );
}
