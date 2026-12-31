import type {
  AiChatId,
  AiPendingAction,
  AiToolActionResult,
} from '@mud/contracts/ai';

import type { Ref } from 'vue';

import type { AiApi } from './client.js';

import { computed, ref } from 'vue';

export interface ChatPendingActionContext {
  api: AiApi;
  /** 读取当前请求代次：切换会话/作用域后迟到响应不得写入新状态 */
  getGeneration: () => number;
  notice: Ref<string>;
  sessionId: Ref<string>;
  streaming: Ref<boolean>;
}

/**
 * 挂起提案与编排待办状态机（提议 + 确认）：
 * - 文档生成提案：confirm/cancel 走工具动作端点；
 * - 编排挂起（runId 非空）：提交/驳回走 `runs/{runId}/resume`，填表类取消仅本地收起；
 * - 所有异步回写前校验会话与代次，避免切会话后旧响应覆盖新上下文。
 */
export function createChatPendingActions(ctx: ChatPendingActionContext) {
  const pendingAction = ref<AiPendingAction | null>(null);
  const pendingActionBusy = ref(false);
  const waitingDraft = ref<Record<string, unknown>>({});

  /** 当前挂起是否来自编排运行（runId 非空即走 `runs/{runId}/resume`） */
  const waitingRunId = computed<AiChatId | null>(
    () => pendingAction.value?.runId ?? null,
  );

  function clearPendingAction() {
    pendingAction.value = null;
    waitingDraft.value = {};
  }

  function isCurrent(sessionId: string, generation: number) {
    return (
      ctx.sessionId.value === sessionId && ctx.getGeneration() === generation
    );
  }

  /** 写入挂起表单草稿（user_fillup 卡片用） */
  function setWaitingDraft(values: Record<string, unknown>) {
    waitingDraft.value = { ...values };
  }

  /**
   * 恢复编排挂起：先按 runId 拉服务端快照取 runKey，再显式提交；
   * runKey 不落本地，避免断线重连后依赖过期内存态。CAS 未获取执行权时卡片同步收起。
   */
  async function submitWaitingAction(
    payload: Record<string, unknown>,
  ): Promise<AiToolActionResult | null> {
    const action = pendingAction.value;
    if (
      action?.runId === null ||
      action?.runId === undefined ||
      pendingActionBusy.value
    ) {
      return null;
    }
    const sid = ctx.sessionId.value;
    const generation = ctx.getGeneration();
    pendingActionBusy.value = true;
    try {
      if (
        typeof ctx.api.orchestrationPending !== 'function' ||
        typeof ctx.api.resumeOrchestration !== 'function'
      ) {
        throw new Error('当前端不支持编排恢复端点');
      }
      const snapshot = await ctx.api.orchestrationPending(action.runId);
      if (!isCurrent(sid, generation)) {
        return null;
      }
      if (!snapshot?.runKey) {
        throw new Error('编排挂起快照已失效，请刷新会话后重试');
      }
      const result = await ctx.api.resumeOrchestration(
        action.runId,
        snapshot.runKey,
        payload,
      );
      if (
        isCurrent(sid, generation) &&
        pendingAction.value?.id === action.id
      ) {
        clearPendingAction();
      }
      return {
        success: result.advanced,
        message: result.advanced
          ? '已提交，运行继续推进'
          : '该运行已被处理或状态已变更',
      };
    } finally {
      pendingActionBusy.value = false;
    }
  }

  /**
   * 按当前会话拉取最近 `WaitingForUser` 运行并重渲染待办卡片。
   * 无挂起、端点不可用或请求失败时静默返回 null，不影响对话主链。
   */
  async function restoreWaitingAction() {
    const sid = ctx.sessionId.value;
    if (!sid || ctx.streaming.value) {
      return null;
    }
    const generation = ctx.getGeneration();
    if (
      typeof ctx.api.listOrchestrationRuns !== 'function' ||
      typeof ctx.api.orchestrationPending !== 'function'
    ) {
      return null;
    }
    const stillCurrent = () =>
      isCurrent(sid, generation) && !ctx.streaming.value;
    try {
      const runs = await ctx.api.listOrchestrationRuns(sid, 20);
      if (!stillCurrent()) {
        return null;
      }
      const waiting = runs.find((item) => item.status === 'WaitingForUser');
      if (!waiting) {
        return null;
      }
      const snapshot = await ctx.api.orchestrationPending(waiting.runId);
      if (!stillCurrent()) {
        return null;
      }
      const restored = snapshot?.pendingAction ?? null;
      if (!restored) {
        return null;
      }
      pendingAction.value = restored;
      waitingDraft.value = {};
      ctx.notice.value = restored.summary || '编排运行正在等待人工处理';
      return snapshot;
    } catch {
      return null;
    }
  }

  /**
   * 确认 AI 提案：成功后返回执行结果（文档提案 billCode 为文档 id），失败抛出可读错误由视图提示。
   * 提案已处理/已过期时服务端会拒绝，本地同步清空卡片。
   * 编排挂起（runId 非空）走恢复端点：填表提交草稿，审批提交通过结论。
   */
  async function confirmPendingAction(): Promise<AiToolActionResult | null> {
    const action = pendingAction.value;
    if (!action || pendingActionBusy.value) {
      return null;
    }
    if (action.runId !== null && action.runId !== undefined) {
      const payload =
        action.actionKind === 'user_fillup'
          ? { ...waitingDraft.value }
          : { approved: true };
      return await submitWaitingAction(payload);
    }
    const sid = ctx.sessionId.value;
    const generation = ctx.getGeneration();
    pendingActionBusy.value = true;
    try {
      const result = await ctx.api.confirmToolAction(action.id);
      if (
        isCurrent(sid, generation) &&
        pendingAction.value?.id === action.id
      ) {
        pendingAction.value = null;
      }
      return result;
    } finally {
      pendingActionBusy.value = false;
    }
  }

  /** 取消文档提案：已取消视为成功；失败抛出可读错误由视图提示。 */
  async function cancelPendingAction(): Promise<boolean> {
    const action = pendingAction.value;
    if (!action || pendingActionBusy.value) {
      return false;
    }
    // 编排挂起无独立取消端点：审批类提交驳回结论继续运行；填表类仅本地收起卡片，
    // 运行保持挂起，可经断线重连再次取回（禁止超时自动继续）。
    if (action.runId !== null && action.runId !== undefined) {
      if (action.actionKind === 'user_fillup') {
        clearPendingAction();
        return true;
      }
      const result = await submitWaitingAction({ approved: false });
      return result !== null;
    }
    const sid = ctx.sessionId.value;
    const generation = ctx.getGeneration();
    pendingActionBusy.value = true;
    try {
      const cancelled = await ctx.api.cancelToolAction(action.id);
      if (
        isCurrent(sid, generation) &&
        pendingAction.value?.id === action.id
      ) {
        pendingAction.value = null;
      }
      return cancelled;
    } finally {
      pendingActionBusy.value = false;
    }
  }

  return {
    cancelPendingAction,
    clearPendingAction,
    confirmPendingAction,
    pendingAction,
    pendingActionBusy,
    restoreWaitingAction,
    setWaitingDraft,
    submitWaitingAction,
    waitingDraft,
    waitingRunId,
  };
}
