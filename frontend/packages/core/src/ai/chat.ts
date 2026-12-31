import type {
  AiAgentModelParameters,
  AiAgentQuestionRecommend,
  AiChatAttachment,
  AiChatCitation,
  AiChatId,
  AiChatStreamChunk,
  AiCitationAuditSummary,
  AiContextUsage,
  AiPushStopMode,
  AiSamplingOverride,
  AiTurnFeedback,
} from '@mud/contracts/ai';

import type { ChatStreamContext } from './chat-stream.js';
import type { AiApi } from './client.js';

import { computed, reactive, ref } from 'vue';

import { UNAUTHORIZED_CODE } from '@mud/foundation';

import { postSseStream, SseStreamError } from '../sse/index.js';
import { resolveTransportError } from './chat-error.js';
import { createChatPendingActions } from './chat-pending-action.js';
import { buildChatRequest } from './chat-request.js';
import { createChatRunControl } from './chat-run-control.js';
import { applyChatStreamEvent } from './chat-stream.js';

/**
 * 对话状态机的平台依赖（工厂注入，禁止在共享包内读取应用单例）：
 * - `api`：会话/偏好/同意/上传的 HTTP 客户端（`createAiApi`）
 * - `streamUrl`：对话流完整地址（各端 baseURL 不同）
 * - `getAccessToken` / `getClientId`：SSE 走 fetch，必须自带鉴权头
 * - `onUnauthorized`：登录失效交回各端全局处理（默认忽略）
 */
export interface AiChatDeps {
  api: AiApi;
  streamUrl: string;
  getAccessToken(): null | string;
  getClientId(): null | string;
  /** 草稿预览通道：返回草稿版本 ID 时，本轮请求走不落库的预览端点 */
  getPreviewAgentVersionId?(): AiChatId | null;
  /** 原始 message 帧透传（编排试跑画布高亮等扩展消费）；不参与对话正文与阶段状态机 */
  onStreamChunk?(chunk: AiChatStreamChunk): void;
  onUnauthorized?(): void;
  /**
   * graceful 停止的本地看门狗毫秒数：服务端未在该时限内收口时中止本地流，
   * 避免信号丢失导致无限生成；缺省 15000，测试可注入短值。
   */
  pushStopTimeoutMs?: number;
}

/** 页面级消息（不回写 store：会话随页面生命周期销毁） */
export interface AiChatBubble {
  id: string;
  role: 'assistant' | 'user';
  content: string;
  /** 失败原因（保留已生成内容，允许重试） */
  error?: string;
  /** 本轮附件元数据（仅 user 消息；用于气泡回显与"重新生成"原样重发） */
  attachments?: AiChatAttachment[];
  /** 本轮知识引用，已按 chunkId 去重。 */
  citations?: AiChatCitation[];
  /**
   * 引用审计摘要（SSE `citations` 帧 / message done 帧同口径）：
   * total/verified/unverified/mode；strict 已剔除未核实项，UI 只做可信度角标，不展示逐条明细。
   */
  citationAudit?: AiCitationAuditSummary | null;
  /** no_hit 等检索阶段，用于在气泡内保留语义。 */
  retrievalPhase?: string;
  /** 思考过程（仅推理模型；流式增量累积，正式回答不包含它） */
  reasoning?: string;
  /** 用户在本轮产出任何内容前主动停止（保留占位以便重新生成） */
  stopped?: boolean;
  /**
   * 会话内轮次序号（来自服务端）；
   * 供压缩记录定位与反馈提交寻址（无 seq 即未落库，不展示反馈入口）。
   */
  seq?: number;
  /** 本轮实际服务模型标识（仅助手行；done 帧/历史轮次回填） */
  modelKey?: string;
  /** 降级来源模型（非空表示本轮发生过降级，用于气泡角标提示） */
  degradedFrom?: string;
  /** 回答完成时间（ISO；仅成功完成的助手行有值） */
  completedAt?: string;
  /** 输入 / 输出 Token（仅助手行；缺失或 0 视为未采集，UI 走缺失态） */
  inputTokens?: number;
  outputTokens?: number;
  /** 端到端耗时毫秒（仅助手行；同上缺失态） */
  durationMs?: number;
  /** 本会话归属人可见的本轮反馈（乐观更新由 useAiFeedback 写入并回滚） */
  feedback?: AiTurnFeedback | null;
}

let fallbackId = 0;
function nextId() {
  fallbackId += 1;
  return `ai-${Date.now()}-${fallbackId}`;
}

/** 中止（用户点"停止生成"）不是错误，保留已生成内容即可 */
function isAbort(error: unknown) {
  return error instanceof DOMException && error.name === 'AbortError';
}

/**
 * AI 对话组合式函数（docs/需求说明-01-系统基础设施.md + docs/需求说明-05-AI.md）：
 * - 流式走 POST + fetch，不复用推送 SSE（推送会自动重连，对话不能重放请求）；
 * - 历史唯一真相在服务端会话库：每轮只提交一条 user 消息，
 *   `regenerate()` 先回滚服务端最后一轮再重发，避免历史出现重复轮次；
 * - `stop()` 中止底层请求并保留已生成内容；
 * - `newSession()` 只丢弃本地上下文与当前会话引用，保留服务端历史（侧栏仍可回看）；
 * - `clear()` 删除服务端会话（逻辑删会话 + 物理删轮次），调用方必须先二次确认；
 * - `switchModel()` 切换模型即开始新会话（保留旧会话，便于按原模型回看），
 *   避免跨模型复用历史造成上下文超限/工具调用失败；
 * - 登录失效交回全局 401 处理（不单独提示）。
 *
 * 帧归约、运行控制（停止/纠偏/追加/看门狗）与挂起提案状态机分别拆在同目录
 * `chat-stream.ts` / `chat-run-control.ts` / `chat-pending-action.ts`。
 */
export function useAiChat(deps: AiChatDeps) {
  const { api } = deps;

  const messages = ref<AiChatBubble[]>([]);
  const streaming = ref(false);
  const sessionId = ref<string>('');
  const modelKey = ref<string>('');
  /** 当前已发布智能体；切换时保留 sessionId，让后端比较发布版本并重置上下文。 */
  const agentId = ref<AiChatId | null>(null);
  /**
   * 知识库作用域会话的知识库 ID（空 = 智能体作用域）。
   * 由页面注入并锁定：库内问答面板打开期间不允许切换智能体。
   */
  const knowledgeBaseId = ref<AiChatId | null>(null);
  const error = ref<string>('');
  /** 本轮实际发生降级时的原模型标识（空 = 未降级），用于顶部提示 */
  const degradedFrom = ref<string>('');
  /** 本轮实际服务的模型标识（流式首帧回传；未降级时与所选一致） */
  const activeModelKey = ref<string>('');
  /**
   * 本轮临时采样覆盖：仅当轮生效、不落库，一轮结束后自动清空；
   * 页面调试入口通过 setSamplingOverride 注入。
   */
  const samplingOverride = ref<AiSamplingOverride | null>(null);
  /** 本轮实际生效的采样参数快照（服务端回显，用于调试提示与回溯） */
  const effectiveParameters = ref<AiAgentModelParameters | null>(null);
  /**
   * 本轮 Push 运行 ID（长任务 / 自动运行才有；普通请求-响应轮次为 null）。
   * 由 SSE 帧首次携带时记录，一轮结束清空；非空即代表该轮可运行中纠偏 / 分级停止。
   */
  const pushRunId = ref<AiChatId | null>(null);
  /**
   * 本轮交互运行 ID（SSE `event: run` 帧下发；与 Push 的 pushRunId 无关，禁止混用）：
   * 仅交互对话才有，命中后才可执行停止/追加；一轮结束清空。
   */
  const chatRunId = ref<AiChatId | null>(null);
  /** 交互运行快照状态（running/stopping/stopped/completed/failed） */
  const chatRunStatus = ref('');
  /** 本轮已接收的追加输入条数（input_accepted 控制帧回执累加） */
  const chatAppendedCount = ref(0);
  /** 一次性提示（上下文重置等阶段帧），发送下一轮时自动清除 */
  const notice = ref<string>('');
  /** 本轮处理时间线（消费 phase 帧；同一文案去重，一轮结束时保留供回看） */
  const phases = ref<string[]>([]);
  /**
   * 本轮 Agentic 检索轮次（实时计数器，每轮重置）；由检索工具调用帧累加，
   * 供状态条展示「检索中（第 N 轮）」，不暴露内部工具入参。
   */
  const retrievalRound = { value: 0 };
  /** 收到 input_accepted 帧的版本计数，与 HTTP ack 去重 */
  const streamRevision = { value: 0 };
  /** 服务端推荐问题开关（由 Agent 配置同步；实际生成在服务端完成）。 */
  const recommendationEnabled = ref(true);
  const recommendedQuestions = ref<string[]>([]);
  /** 会话上下文用量（服务端裁剪口径；空表示尚未加载或会话不存在）。 */
  const contextUsage = ref<AiContextUsage | null>(null);
  let contextUsageRequestSeq = 0;
  /** 切换 Agent/会话时使旧流的迟到帧失效，避免把旧引用或旧 Agent 写回新上下文。 */
  let requestGeneration = 0;
  /** regenerate / editResend 回滚服务端的在途标记：避免并发双击重复回滚与重发 */
  let sendingPreparation = false;

  const {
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
  } = createChatPendingActions({
    api,
    getGeneration: () => requestGeneration,
    notice,
    sessionId,
    streaming,
  });

  const runControl = createChatRunControl({
    api,
    chatAppendedCount,
    chatRunId,
    chatRunStatus,
    error,
    getGeneration: () => requestGeneration,
    notice,
    phases,
    pushRunId,
    pushStopTimeoutMs: deps.pushStopTimeoutMs,
    sessionId,
    streaming,
    streamRevision,
  });

  function resetRecommendations() {
    recommendedQuestions.value = [];
  }

  const canSend = computed(() => !streaming.value);
  /** 运行中可推入纠偏：仅本轮流式且服务端已回传 Push 运行 ID 时成立 */
  const pushActive = computed(
    () => streaming.value && pushRunId.value !== null,
  );
  /**
   * 交互运行可停止/追加：以 SSE `run` 帧下发的 chatRunId 为准（不能把 pushRunId 当交互运行，
   * 否则会误打到 `/ai/orchestration/runs/{runId}/*`）。
   */
  const chatRunActive = computed(
    () => streaming.value && chatRunId.value !== null,
  );

  function lastUserMessage() {
    return [...messages.value].reverse().find((item) => item.role === 'user');
  }

  function buildRequest(text: string, attachments: AiChatAttachment[] = []) {
    return buildChatRequest(
      text,
      sessionId.value,
      modelKey.value,
      attachments,
      agentId.value,
      knowledgeBaseId.value,
      samplingOverride.value,
      deps.getPreviewAgentVersionId?.() ?? null,
    );
  }

  /** 设置/清除本轮采样覆盖（null 表示清除）；仅影响后续轮次，不清空已回显的生效参数 */
  function setSamplingOverride(value: AiSamplingOverride | null) {
    samplingOverride.value = value;
  }

  /**
   * 执行一轮对话；返回 false 表示"没有任何产出就失败了"（限流 / AI 未启用），
   * 页面据此把用户输入放回输入框（docs/需求说明-01-系统基础设施.md：限流时保留已输入内容）。
   */
  async function run(
    text: string,
    appendUser: boolean,
    attachments: AiChatAttachment[] = [],
  ): Promise<boolean> {
    if (streaming.value) {
      return true;
    }

    const generation = ++requestGeneration;
    resetRecommendations();
    if (appendUser) {
      messages.value.push({
        id: nextId(),
        role: 'user',
        content: text,
        ...(attachments.length > 0 ? { attachments } : {}),
      });
    }
    const body = buildRequest(text, attachments);

    // 必须是响应式代理：流式回调直接改这个对象，裸对象写入数组后
    // 模板读的是代理、回调改的是原始对象，增量不会触发重新渲染（表现为"没有流式输出"）。
    const assistant = reactive<AiChatBubble>({
      id: nextId(),
      role: 'assistant',
      content: '',
    });
    messages.value.push(assistant);
    streaming.value = true;
    error.value = '';
    notice.value = '';
    phases.value = [];
    retrievalRound.value = 0;
    waitingDraft.value = {};
    effectiveParameters.value = null;
    degradedFrom.value = '';
    activeModelKey.value = modelKey.value;
    // 上一轮的运行标识与控制态不得带入本轮
    pushRunId.value = null;
    chatRunId.value = null;
    chatRunStatus.value = '';
    chatAppendedCount.value = 0;
    const activeController = runControl.beginRun();
    /** 本轮是否由用户主动停止（零产出时据此保留可重试占位） */
    let aborted = false;
    let transportFailed = false;
    let shouldRestoreWaiting = false;
    let disconnectedRunId: AiChatId | null = null;

    const streamContext: ChatStreamContext = {
      activeModelKey,
      agentId,
      assistant,
      chatAppendedCount,
      chatRunId,
      chatRunStatus,
      degradedFrom,
      effectiveParameters,
      knowledgeBaseId,
      notice,
      onStreamChunk: deps.onStreamChunk,
      pendingAction,
      phases,
      pushRunId,
      recommendedQuestions,
      recommendationEnabled,
      retrievalRound,
      sessionId,
      streamRevision,
      waitingDraft,
    };

    try {
      await postSseStream({
        url: deps.streamUrl,
        body,
        headers: {
          Authorization: `Bearer ${deps.getAccessToken() ?? ''}`,
          ClientID: deps.getClientId() ?? '',
        },
        signal: activeController.signal,
        onEvent: (event) => {
          if (generation !== requestGeneration) {
            return;
          }
          applyChatStreamEvent(event, streamContext);
        },
      });
    } catch (caught) {
      if (generation !== requestGeneration) {
        return false;
      }
      if (isAbort(caught)) {
        // 用户主动停止：保留已生成内容，不视为错误
        aborted = true;
      } else if (
        caught instanceof SseStreamError &&
        caught.code === UNAUTHORIZED_CODE
      ) {
        // 登录失效：交回各端全局 401 处理（登出 + 提示），页面不再重复提示
        try {
          deps.onUnauthorized?.();
        } catch {
          // 全局登出已处理提示与跳转
        }
      } else {
        assistant.error = resolveTransportError(caught);
        transportFailed = true;
        // 传输中断时若服务端已挂起编排运行，按 runId 拉回快照重渲染待办卡片
        shouldRestoreWaiting =
          pendingAction.value?.runId !== null &&
          pendingAction.value?.runId !== undefined;
        // 断线后回源交互运行快照：服务端可能仍在生成，避免把「传输失败」当成运行结束
        disconnectedRunId = chatRunId.value;
      }
    } finally {
      if (generation === requestGeneration) {
        streaming.value = false;
        runControl.releaseRun();
        // 运行标识与覆盖一样只作用于本轮：无论成功、失败还是中止都清空，
        // 否则会把上一轮的 runId 误用于下一轮信号。
        pushRunId.value = null;
        chatRunId.value = null;
        chatAppendedCount.value = 0;
        samplingOverride.value = null;
        if (!assistant.content && !assistant.reasoning) {
          if (aborted) {
            // 用户主动停止且尚无任何产出：保留可重新生成的占位，
            // 避免留下一条既没有回答、也没有重试入口的孤立提问。
            assistant.stopped = true;
          } else {
            // 没有产出（正文与思考都为空白）：清掉占位气泡，避免空白消息残留。
            messages.value = messages.value.filter(
              (item) => item.id !== assistant.id,
            );
            // 首字未产出就失败（限流 / AI 未启用）：连同本轮用户消息一起回滚，
            // 由页面把输入放回输入框（否则重发时同一句问题会出现在历史里两次）
            if (assistant.error && appendUser) {
              const last = [...messages.value]
                .reverse()
                .find((item) => item.role === 'user');
              if (last) {
                messages.value = messages.value.filter(
                  (item) => item.id !== last.id,
                );
              }
            }
            // 气泡已被移除：失败原因改由页面级横幅承载，避免用户只看到输入被还原
            if (assistant.error) {
              error.value = assistant.error;
            }
          }
        }
      }
    }

    // 传输失败后的补偿查询放在流状态落定之后（streaming 已复位），
    // 否则会被"运行中不恢复待办"的守卫直接跳过。
    if (
      transportFailed &&
      generation === requestGeneration
    ) {
      if (shouldRestoreWaiting) {
        void restoreWaitingAction();
      }
      if (disconnectedRunId !== null) {
        void runControl.refreshChatRunState(disconnectedRunId);
      }
    }

    // 无任何增量就失败（限流 / AI 未启用 / 登录失效）：调用方应把输入还原
    if (
      generation === requestGeneration &&
      sessionId.value &&
      !assistant.error
    ) {
      // 用量是旁路信息：异步刷新，不阻塞发送结束
      void loadContextUsage();
    }
    return assistant.content.length > 0 || !assistant.error;
  }

  function clearContextUsage() {
    contextUsageRequestSeq += 1;
    contextUsage.value = null;
  }

  /** 加载当前会话的上下文用量（推荐在每轮结束后与打开会话时调用）。 */
  async function loadContextUsage() {
    const targetSessionId = sessionId.value;
    const seq = ++contextUsageRequestSeq;
    if (!targetSessionId) {
      contextUsage.value = null;
      return null;
    }
    try {
      const usage = await api.contextUsage(targetSessionId);
      if (
        seq === contextUsageRequestSeq &&
        sessionId.value === targetSessionId
      ) {
        contextUsage.value = usage;
      }
    } catch {
      // 用量是旁路可观测信息：失败不影响对话，且不得覆盖更新请求的迟到结果
      if (
        seq === contextUsageRequestSeq &&
        sessionId.value === targetSessionId
      ) {
        contextUsage.value = null;
      }
    }
    return contextUsage.value;
  }

  /** 发送新消息；返回 false 表示首字未产出即失败（输入内容需要还原） */
  async function send(text: string, attachments: AiChatAttachment[] = []) {
    const content = text.trim();
    if (
      (!content && attachments.length === 0) ||
      streaming.value ||
      sendingPreparation
    ) {
      return true;
    }
    return await run(content, true, attachments);
  }

  /** 重新生成最后一条用户消息（连同附件原样重发） */
  async function regenerate() {
    const last = lastUserMessage();
    if (streaming.value || sendingPreparation || !last) {
      return;
    }
    if (!last.content && !last.attachments?.length) {
      return;
    }
    sendingPreparation = true;
    try {
      // 去掉末尾助手消息（含失败的），复用原用户消息（不重复追加）
      while (
        messages.value.length > 0 &&
        messages.value.at(-1)?.role === 'assistant'
      ) {
        messages.value.pop();
      }
      // 服务端丢弃最后一轮，避免重发后历史里出现重复的 user/assistant 对
      if (sessionId.value) {
        try {
          await api.rollbackTurn(sessionId.value);
        } catch {
          // 会话已过期/本轮未落库：服务端本来就没有可回滚的轮次
        }
      }
    } finally {
      sendingPreparation = false;
    }
    await run(last.content, false, last.attachments ?? []);
  }

  /** 纯本地中止（离开页面 / 组件卸载）：立即断流，不下发服务端信号 */
  function abort() {
    runControl.cancelActiveStream();
    resetRecommendations();
  }

  /** 分级停止：交互运行 / Push 运行 / 请求-响应直停；见 chat-run-control.ts */
  function stop(mode: AiPushStopMode = 'graceful') {
    runControl.stop(mode);
  }

  /**
   * 编辑最后一条用户消息并重发：服务端只支持回滚最后一轮，
   * 所以仅当目标就是最后一条 user 消息时可用；非最后一条忽略。
   */
  async function editResend(messageId: string, content: string) {
    if (streaming.value || sendingPreparation) {
      return;
    }
    const last = lastUserMessage();
    if (!last || last.id !== messageId) {
      return;
    }
    const text = content.trim();
    if (!text && !last.attachments?.length) {
      return;
    }
    sendingPreparation = true;
    try {
      last.content = text;
      while (
        messages.value.length > 0 &&
        messages.value.at(-1)?.role === 'assistant'
      ) {
        messages.value.pop();
      }
      if (sessionId.value) {
        try {
          await api.rollbackTurn(sessionId.value);
        } catch {
          // 本轮尚未落库：无需回滚
        }
      }
    } finally {
      sendingPreparation = false;
    }
    await run(text, false, last.attachments ?? []);
  }

  /**
   * 重置会话瞬态：清空气泡、错误、提示、运行标识、提案与覆盖，保留作用域/模型配置。
   * `preserveSession` 供切换智能体使用：保留 sessionId 让后端按发布版本重置上下文。
   */
  function resetConversationState(options: { preserveSession?: boolean } = {}) {
    resetRecommendations();
    clearContextUsage();
    streaming.value = false;
    messages.value = [];
    error.value = '';
    notice.value = '';
    phases.value = [];
    if (!options.preserveSession) {
      sessionId.value = '';
    }
    degradedFrom.value = '';
    activeModelKey.value = '';
    // 切换/重置即作废旧运行标识：迟到帧或迟到的停止信号不得再命中已中止的 runId
    pushRunId.value = null;
    chatRunId.value = null;
    chatRunStatus.value = '';
    chatAppendedCount.value = 0;
    effectiveParameters.value = null;
    samplingOverride.value = null;
    clearPendingAction();
  }

  /** 丢弃本地上下文与当前 sessionId；返回被丢弃的会话 ID（可能为空） */
  function resetLocal(): string {
    const id = sessionId.value;
    requestGeneration += 1;
    runControl.cancelActiveStream();
    resetConversationState();
    return id;
  }

  /**
   * 开始新会话：只丢弃本地上下文与当前会话引用，**不删除**服务端会话。
   * 历史仍保留在侧栏可回看（与服务端"历史唯一真相"一致），
   * 避免用户点「新会话」时误删刚打开的历史会话。
   */
  function newSession() {
    resetLocal();
  }

  /** 清空对话：丢弃本地上下文并删除服务端会话（不可恢复，调用方必须先二次确认） */
  async function clear() {
    const id = resetLocal();
    if (id) {
      try {
        await api.deleteSession(id);
      } catch {
        // 会话可能已过期：清理失败不影响前端重开
      }
    }
  }

  /**
   * 打开历史会话：用服务端轮次重建消息列表，并沿用会话绑定的模型
   * （否则下一轮会被判定为"模型变更"而重置上下文）。
   */
  function openSession(
    id: string,
    sessionModelKey: string,
    bubbles: AiChatBubble[],
    sessionAgentId?: AiChatId | null,
    sessionScopeKind?: null | string,
    sessionScopeId?: AiChatId | null,
  ) {
    requestGeneration += 1;
    runControl.cancelActiveStream();
    resetConversationState();
    messages.value = bubbles;
    sessionId.value = id;
    if (
      sessionScopeKind === 'knowledge' &&
      sessionScopeId !== null &&
      sessionScopeId !== undefined
    ) {
      knowledgeBaseId.value = sessionScopeId;
      agentId.value = null;
    } else {
      knowledgeBaseId.value = null;
      if (sessionAgentId !== undefined) {
        agentId.value = sessionAgentId;
      }
    }
    if (sessionModelKey) {
      modelKey.value = sessionModelKey;
    }
    activeModelKey.value = modelKey.value;
    // 断线重连：若该会话存在 WaitingForUser 运行，按 runId 拉快照重渲染待办卡片。
    // 本地内存态仅作即时展示，唯一真相始终是服务端快照。
    void restoreWaitingAction();
  }

  /** 设置当前模型（引导态初始化默认模型用，不清会话） */
  function setModel(key: string) {
    modelKey.value = key;
  }

  /** 初始化已发布智能体，不改变现有历史绑定。 */
  function setAgent(id: AiChatId | null) {
    // 库内问答锁定为知识库作用域：忽略外部注入的智能体，避免同时两个作用域被服务端拒绝
    if (knowledgeBaseId.value !== null) {
      agentId.value = null;
      return;
    }
    agentId.value = id;
  }

  /**
   * 切换/进入知识库作用域（后台切换库时调用）。
   * 与 `switchAgent` 一致：只清本地上下文并丢弃当前 sessionId，
   * <b>不</b>删除服务端会话——旧库的历史仍应保留在侧栏可回看。
   */
  function switchScope(id: AiChatId | null) {
    const next = id ?? null;
    if (String(knowledgeBaseId.value ?? '') === String(next ?? '')) {
      return;
    }
    requestGeneration += 1;
    runControl.cancelActiveStream();
    resetConversationState();
    knowledgeBaseId.value = next;
    agentId.value = null;
  }

  /** 同步所选 Agent 的推荐开关；实际生成在服务端完成，关闭时清理旧推荐。 */
  function setQuestionRecommend(config?: AiAgentQuestionRecommend | null) {
    recommendationEnabled.value = config?.enabled !== false;
    resetRecommendations();
  }

  /**
   * 切换智能体：立即中止在途流并清空本地气泡，但保留 sessionId。
   * 下一轮由后端比较 AgentId/AgentVersionId，按发布版本重置历史并返回 context_reset。
   */
  function switchAgent(id: AiChatId | null) {
    const next = id ?? null;
    if (
      (agentId.value === null && next === null) ||
      String(agentId.value) === String(next)
    ) {
      return;
    }
    requestGeneration += 1;
    runControl.cancelActiveStream();
    // 保留 sessionId：下一轮由后端比较 AgentId/AgentVersionId 并按发布版本重置上下文
    resetConversationState({ preserveSession: true });
    agentId.value = next;
    // 切换智能体即离开知识库作用域：两个作用域同时存在会被服务端拒绝
    knowledgeBaseId.value = null;
    notice.value = '已切换智能体，下一轮将按该智能体的发布版本重新开始';
  }

  /**
   * 切换模型：开始新会话后再换模型（避免跨模型复用历史），并记住用户偏好。
   * 旧会话按原模型仍可从侧栏回看，因此这里只丢弃会话引用、不删除服务端历史。
   */
  async function switchModel(key: string) {
    if (!key || key === modelKey.value) {
      return;
    }
    newSession();
    modelKey.value = key;
    try {
      // 偏好只是"下次进入时的初始选中项"：保存失败不影响本次使用，也不打断对话
      await api.savePreference(key);
    } catch {
      // 静默：后端不可用/权限不足时由对话本身报错
    }
  }

  /** 关闭一次性提示（阶段帧提示） */
  function clearNotice() {
    notice.value = '';
  }

  /** 关闭页面级错误横幅 */
  function clearError() {
    error.value = '';
  }

  return {
    messages,
    streaming,
    sessionId,
    modelKey,
    agentId,
    knowledgeBaseId,
    error,
    notice,
    phases,
    pushRunId,
    pushActive,
    chatRunId,
    chatRunActive,
    chatRunStatus,
    chatAppendedCount,
    degradedFrom,
    activeModelKey,
    samplingOverride,
    setSamplingOverride,
    effectiveParameters,
    recommendedQuestions,
    contextUsage,
    pendingAction,
    pendingActionBusy,
    waitingRunId,
    waitingDraft,
    setWaitingDraft,
    loadContextUsage,
    restoreWaitingAction,
    refreshChatRunState: runControl.refreshChatRunState,
    submitWaitingAction,
    confirmPendingAction,
    cancelPendingAction,
    canSend,
    send,
    stop,
    abort,
    preempt: runControl.preempt,
    appendInput: runControl.appendInput,
    clear,
    newSession,
    setModel,
    setAgent,
    setQuestionRecommend,
    switchAgent,
    switchScope,
    switchModel,
    regenerate,
    editResend,
    openSession,
    clearNotice,
    clearError,
  };
}
