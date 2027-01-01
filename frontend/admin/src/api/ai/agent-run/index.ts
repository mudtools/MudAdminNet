import type { ID, PageResult } from '@/api/common';
import type {
  AiAgentRunDetails,
  AiAgentRunId,
  AiAgentRunListFilter,
  AiAgentRunListItem,
  AiAgentRunTrailResult,
  AiChatSessionOpsDetail,
  AiChatSessionOpsFilter,
  AiChatSessionOpsItem,
} from '@mud/contracts/ai';

import { runtime } from '@/runtime';

enum Api {
  page = '/ai/agent-run/page',
  root = '/ai/agent-run',
  sessionOpsPage = '/ai/session/ops/page',
  sessionOpsRoot = '/ai/session/ops',
}

/** 运行记录分页（按任务 / 状态 / 时间筛选；权限码 ai:agent-run:list） */
export function aiAgentRunPage(params: AiAgentRunListFilter) {
  return runtime.http.get<PageResult<AiAgentRunListItem>>(Api.page, {
    params,
  });
}

/** 运行详情（权限码 ai:agent-run:list） */
export function aiAgentRunInfo(id: ID) {
  return runtime.http.get<AiAgentRunDetails>(`${Api.root}/${id}`);
}

/** 运行轨迹：轮次 / 工具调用 / 提案 / 用量（权限码 ai:agent-run:list） */
export function aiAgentRunTrail(id: ID) {
  return runtime.http.get<AiAgentRunTrailResult>(`${Api.root}/${id}/trail`);
}

/** 人工重跑：仅失败或需人工处理的运行可重跑，返回新运行主键（权限码 ai:agent-run:retry） */
export function aiAgentRunRetry(id: ID) {
  return runtime.http.postWithMsg<AiAgentRunId>(`${Api.root}/${id}/retry`);
}

/** 投递失败重投：仅终态且投递失败的运行可用（权限码 ai:agent-run:redeliver） */
export function aiAgentRunRedeliver(id: ID) {
  return runtime.http.postWithMsg<boolean>(`${Api.root}/${id}/redeliver`);
}

/** 取消运行（仅 Pending / Running 可取消，终态不可逆；权限码 ai:agent-run:cancel） */
export function aiAgentRunCancel(id: ID) {
  return runtime.http.postWithMsg<boolean>(`${Api.root}/${id}/cancel`);
}

/** 删除运行记录（物理删除；权限码 ai:agent-run:remove） */
export function aiAgentRunRemove(id: ID) {
  return runtime.http.deleteWithMsg<void>(`${Api.root}/${id}`);
}

/** 对话记录分页（跨用户会话运维视图；权限码 ai:chat-session:list） */
export function aiChatSessionOpsPage(params: AiChatSessionOpsFilter) {
  return runtime.http.get<PageResult<AiChatSessionOpsItem>>(
    Api.sessionOpsPage,
    { params },
  );
}

/** 对话记录详情：会话头部 + 当前上下文代际轮次消息（权限码 ai:chat-session:list） */
export function aiChatSessionOpsDetail(sessionId: string, turnLimit = 100) {
  return runtime.http.get<AiChatSessionOpsDetail>(
    `${Api.sessionOpsRoot}/${encodeURIComponent(sessionId)}`,
    { params: { turnLimit } },
  );
}
