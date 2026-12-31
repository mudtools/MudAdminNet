import type {
  AiChatId,
  AiChatRunSnapshot,
  AiPushStopMode,
} from '@mud/contracts/ai';

import type { Ref } from 'vue';

import type { AiApi } from './client.js';

import { resolveTransportError } from './chat-error.js';

/** Push 信号错误码兜底文案（与服务端闭合错误码集合对齐；未知码给通用提示） */
function resolvePushErrorCode(code?: null | string): string {
  switch (code) {
    case 'conflict':
      return '已有同类信号在处理，请稍后再试';
    case 'invalid_mode':
      return '停止模式非法';
    case 'not_found':
      return '运行不存在或已结束';
    case 'not_running':
      return '运行当前不可接收信号，请稍后重试';
    case 'timeout':
      return '纠偏超时未被应用，请重试';
    default:
      return '操作失败，请稍后重试';
  }
}

/** 交互运行控制错误码文案（与后端 AiChatRunErrorCodes 同集合；未知码给通用提示） */
function resolveChatRunErrorCode(code?: null | string): string {
  switch (code) {
    case 'conflict':
      return '运行状态刚变更，请刷新后重试';
    case 'input_rejected':
      return '追加内容被拒绝，请修改后重试';
    case 'invalid_input':
      return '追加内容不符合要求，已忽略';
    case 'invalid_mode':
      return '停止模式非法';
    case 'not_found':
      return '运行不存在或已结束';
    case 'run_not_active':
      return '运行已不在生成中，无法执行该操作';
    default:
      return '操作失败，请稍后重试';
  }
}

export interface ChatRunControlContext {
  api: AiApi;
  chatAppendedCount: Ref<number>;
  chatRunId: Ref<AiChatId | null>;
  chatRunStatus: Ref<string>;
  error: Ref<string>;
  /** 读取当前请求代次：切换会话/智能体后旧响应不得写入新上下文 */
  getGeneration: () => number;
  notice: Ref<string>;
  phases: Ref<string[]>;
  pushRunId: Ref<AiChatId | null>;
  /** graceful 停止本地看门狗，缺省 15000ms（测试可注入短值） */
  pushStopTimeoutMs?: number;
  sessionId: Ref<string>;
  streaming: Ref<boolean>;
  /** 与 chat-stream 共享的 input_accepted 帧版本计数 */
  streamRevision: { value: number };
}

/**
 * 流式运行控制：持有本轮 AbortController 与停止看门狗，
 * 所有中止入口统一经 `cancelActiveStream` 清理定时器，避免旧看门狗误伤下一轮。
 */
export function createChatRunControl(ctx: ChatRunControlContext) {
  let controller: AbortController | null = null;
  let pushStopTimer: null | ReturnType<typeof setTimeout> = null;
  let pushStopInFlight = false;

  function clearPushStopTimer() {
    if (pushStopTimer !== null) {
      clearTimeout(pushStopTimer);
      pushStopTimer = null;
    }
  }

  /** 开启新的一轮：重置上一轮残留的停止计时器与在途标记，返回本轮控制器 */
  function beginRun(): AbortController {
    clearPushStopTimer();
    pushStopInFlight = false;
    controller = new AbortController();
    return controller;
  }

  /** 本轮正常收尾（仅当代次未变更时由调用方调用） */
  function releaseRun() {
    clearPushStopTimer();
    pushStopInFlight = false;
    controller = null;
  }

  /** 切换会话/作用域等场景统一取消在途流：中止请求并清理看门狗，避免误伤后续新流 */
  function cancelActiveStream() {
    clearPushStopTimer();
    pushStopInFlight = false;
    controller?.abort();
    controller = null;
  }

  /**
   * 分级停止：优先走交互运行（SSE `run` 帧下发的 chatRunId），其次 Push 运行；
   * 两者都没有（请求-响应轮次）直接本地中止。graceful 带看门狗，信号丢失时不会一直"生成中"。
   */
  function stop(mode: AiPushStopMode = 'graceful') {
    if (!ctx.streaming.value || pushStopInFlight) {
      return;
    }
    const chatRun = ctx.chatRunId.value;
    const pushRun = ctx.pushRunId.value;
    const activeController = controller;
    // 交互运行的 runId 与 Push 的 pushRunId 语义不同，必须分流到各自端点
    if (chatRun === null && pushRun === null) {
      cancelActiveStream();
      return;
    }
    pushStopInFlight = true;
    void (async () => {
      try {
        if (chatRun !== null) {
          await ctx.api.stopChat(chatRun, mode);
        } else if (pushRun !== null) {
          await ctx.api.pushStop(pushRun, { mode });
        }
      } catch {
        // 信号下发失败：本地兜底中止，避免无限生成
        activeController?.abort();
      }
    })();
    if (mode === 'immediate') {
      pushStopInFlight = false;
      clearPushStopTimer();
      activeController?.abort();
      return;
    }
    // graceful：等服务端在安全边界收尾；超时未见结束则本地中止本轮（只捕获当前控制器）
    clearPushStopTimer();
    pushStopTimer = setTimeout(() => {
      pushStopTimer = null;
      activeController?.abort();
    }, ctx.pushStopTimeoutMs ?? 15000);
  }

  /**
   * 追加输入：把消息交给正在生成的交互运行，在下一模型步安全边界合并（历史保留、不新开轮次）。
   * 仅在 chatRunId 存在时可用；applied=true 时回执计数并提示，否则写入 errorCode 文案。
   */
  async function appendInput(message: string): Promise<boolean> {
    const runId = ctx.chatRunId.value;
    if (!ctx.streaming.value || runId === null) {
      return false;
    }
    const text = message.trim();
    if (!text) {
      return false;
    }
    const generation = ctx.getGeneration();
    const frameRevision = ctx.streamRevision.value;
    try {
      const ack = await ctx.api.appendChatInput(runId, text);
      if (generation !== ctx.getGeneration()) {
        return false;
      }
      if (ack.applied) {
        // input_accepted 帧仍未来到时先本地累加；帧已到的场景由帧的绝对计数为准，避免重复加一
        if (ctx.streamRevision.value === frameRevision) {
          ctx.chatAppendedCount.value += 1;
        }
        ctx.notice.value = `已接收追加输入（第 ${ctx.chatAppendedCount.value} 条）`;
        return true;
      }
      ctx.error.value = resolveChatRunErrorCode(ack.errorCode);
      return false;
    } catch (caught) {
      if (generation === ctx.getGeneration()) {
        ctx.error.value = resolveTransportError(caught);
      }
      return false;
    }
  }

  /**
   * 运行中纠偏：把用户指令交给服务端，在安全边界注入并续跑（历史保留、不新建轮次）。
   * 仅在 Push 运行活跃时可用；applied=false 或失败时写入可读原因，返回 false。
   */
  async function preempt(message: string): Promise<boolean> {
    const runId = ctx.pushRunId.value;
    if (!ctx.streaming.value || runId === null) {
      return false;
    }
    const text = message.trim();
    if (!text) {
      return false;
    }
    const generation = ctx.getGeneration();
    try {
      const result = await ctx.api.pushPreempt(runId, { message: text });
      if (generation !== ctx.getGeneration()) {
        return false;
      }
      if (result.applied) {
        if (ctx.phases.value.at(-1) !== '已应用运行纠偏') {
          ctx.phases.value.push('已应用运行纠偏');
        }
        ctx.notice.value = '已应用运行纠偏';
        return true;
      }
      ctx.error.value = resolvePushErrorCode(result.errorCode);
      return false;
    } catch (caught) {
      if (generation === ctx.getGeneration()) {
        ctx.error.value = resolveTransportError(caught);
      }
      return false;
    }
  }

  /**
   * 回源交互运行快照（GET /ai/chat/runs/{runId}）：断线重连/刷新后恢复控件状态。
   * 仅当运行仍处于 running/stopping 时回填本轮 runId 与状态；已结束或不存在返回 null。
   * 切换会话或发起新一轮（代次变化 / streaming）后迟到响应不得覆盖当前状态。
   */
  async function refreshChatRunState(
    runId: number | string,
  ): Promise<AiChatRunSnapshot | null> {
    const key = String(runId);
    const sid = ctx.sessionId.value;
    const generation = ctx.getGeneration();
    try {
      const snapshot = await ctx.api.chatRunState(key);
      if (
        generation !== ctx.getGeneration() ||
        ctx.sessionId.value !== sid ||
        ctx.streaming.value
      ) {
        return snapshot;
      }
      if (!snapshot || String(snapshot.runId) !== key) {
        return snapshot;
      }
      if (snapshot.status === 'running' || snapshot.status === 'stopping') {
        ctx.chatRunId.value = key;
        ctx.chatRunStatus.value = snapshot.status;
      }
      if (typeof snapshot.appendedCount === 'number') {
        ctx.chatAppendedCount.value = snapshot.appendedCount;
      }
      return snapshot;
    } catch {
      return null;
    }
  }

  return {
    appendInput,
    beginRun,
    cancelActiveStream,
    preempt,
    refreshChatRunState,
    releaseRun,
    stop,
  };
}
