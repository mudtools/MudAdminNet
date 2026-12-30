import type {
  AiAgentModelParameters,
  AiAgentQuestionRecommend,
  AiChatAttachment,
  AiChatCitation,
  AiChatCitationsFrame,
  AiChatId,
  AiChatStreamChunk,
  AiCitationAuditSummary,
  AiContextUsage,
  AiPendingAction,
  AiPushStopMode,
  AiSamplingOverride,
  AiToolActionResult,
  AiTurnFeedback,
} from '@mud/contracts/ai';

import type { AiApi } from './client.js';

import { computed, reactive, ref } from 'vue';

import {
  AI_RETRIEVAL_TOOL_DISPLAY_NAMES,
  AI_RETRIEVAL_TOOL_PHASE_TEXTS,
} from '@mud/contracts/ai';
import { UNAUTHORIZED_CODE } from '@mud/foundation';

import { postSseStream, SseStreamError } from '../sse/index.js';
import { dedupeAiChatCitations } from './chat-citation.js';
import { resolveChatError, resolveTransportError } from './chat-error.js';
import { buildChatRequest } from './chat-request.js';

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

/**
 * 检索工具展示名集合：多数阶段帧只带展示名（不带工具名），据此识别 Agentic 检索轮次。
 * 导航类工具按 FR-13.1 直接下发固定阶段文案（无「」包裹），需并入第二阶段文案集合。
 */
const retrievalToolDisplayNames = new Set<string>(
  AI_RETRIEVAL_TOOL_DISPLAY_NAMES,
);
const retrievalToolPhaseTexts = new Set<string>(AI_RETRIEVAL_TOOL_PHASE_TEXTS);

/** 从 tool_call 阶段文案中取「」内的工具展示名；无包裹时回退原文。 */
function resolveToolDisplayName(phaseText: string) {
  return phaseText.match(/「([^」]+)」/)?.[1] ?? phaseText;
}

function isRetrievalToolCall(text: string) {
  return (
    retrievalToolDisplayNames.has(resolveToolDisplayName(text)) ||
    retrievalToolPhaseTexts.has(text)
  );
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
  let retrievalRound = 0;
  /** 文档生成提案（提议 + 确认）：流式 pendingAction 帧下发，确认/取消后清空 */
  const pendingAction = ref<AiPendingAction | null>(null);
  /** 提案确认/取消进行中（防重复点击） */
  const pendingActionBusy = ref(false);
  /**
   * 编排挂起表单草稿（`user_fillup`）：由待办卡片写入，
   * 提交时作为 `runs/{runId}/resume` 的 payload。
   */
  const waitingDraft = ref<Record<string, unknown>>({});
  /** 服务端推荐问题开关（由 Agent 配置同步；实际生成在服务端完成）。 */
  const recommendationEnabled = ref(true);
  const recommendedQuestions = ref<string[]>([]);
  /** 会话上下文用量（服务端裁剪口径；空表示尚未加载或会话不存在）。 */
  const contextUsage = ref<AiContextUsage | null>(null);
  let contextUsageRequestSeq = 0;
  let controller: AbortController | null = null;
  /** graceful 停止等待服务端收口的看门狗（信号丢失时兜底中止，避免无限生成） */
  let pushStopTimer: null | ReturnType<typeof setTimeout> = null;
  /** 停止信号在途标记：避免同一轮被重复下发 */
  let pushStopInFlight = false;
  /** 切换 Agent/会话时使旧流的迟到帧失效，避免把旧引用或旧 Agent 写回新上下文。 */
  let requestGeneration = 0;

  function clearPushStopTimer() {
    if (pushStopTimer !== null) {
      clearTimeout(pushStopTimer);
      pushStopTimer = null;
    }
  }

  function resetRecommendations() {
    recommendedQuestions.value = [];
  }

  function pushPhase(text: string) {
    if (!text || phases.value.at(-1) === text) {
      return;
    }
    phases.value.push(text);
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

  /** 当前挂起是否来自编排运行（runId 非空即走 `runs/{runId}/resume`） */
  const waitingRunId = computed<AiChatId | null>(
    () => pendingAction.value?.runId ?? null,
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
    retrievalRound = 0;
    waitingDraft.value = {};
    effectiveParameters.value = null;
    degradedFrom.value = '';
    activeModelKey.value = modelKey.value;
    // 上一轮的 Push 运行标识与停止看门狗不得带入本轮
    pushRunId.value = null;
    pushStopInFlight = false;
    clearPushStopTimer();
    // 上一轮的交互运行控制态同样清空：断线重连/下一轮不得复用旧 runId
    chatRunId.value = null;
    chatRunStatus.value = '';
    chatAppendedCount.value = 0;
    controller = new AbortController();
    /** 本轮是否由用户主动停止（零产出时据此保留可重试占位） */
    let aborted = false;

    try {
      await postSseStream({
        url: deps.streamUrl,
        body,
        headers: {
          Authorization: `Bearer ${deps.getAccessToken() ?? ''}`,
          ClientID: deps.getClientId() ?? '',
        },
        signal: controller.signal,
        onEvent: (event) => {
          if (generation !== requestGeneration) {
            return;
          }
          if (event.event === 'run') {
            // 交互运行首帧：稳定 runId（同一轮重复帧不覆盖）；sessionId 可能为空（已建会话）
            const frame = JSON.parse(event.data) as {
              runId?: null | number | string;
              sessionId?: null | string;
            };
            if (
              chatRunId.value === null &&
              frame.runId !== null &&
              frame.runId !== undefined
            ) {
              chatRunId.value = String(frame.runId);
            }
            if (frame.sessionId) {
              sessionId.value = frame.sessionId;
            }
            chatRunStatus.value = 'running';
          } else if (event.event === 'input_accepted') {
            // 追加入队回执：仅当属于本轮 chatRun 时累加并提示；status 同步快照态
            const frame = JSON.parse(event.data) as {
              appendedCount?: number;
              runId?: null | number | string;
              status?: string;
            };
            if (
              chatRunId.value !== null &&
              String(frame.runId ?? '') === String(chatRunId.value)
            ) {
              if (typeof frame.appendedCount === 'number') {
                chatAppendedCount.value = frame.appendedCount;
              }
              if (frame.status) {
                chatRunStatus.value = frame.status;
              }
              notice.value = `已接收追加输入（第 ${chatAppendedCount.value} 条）`;
            }
          } else if (event.event === 'stopped' || event.event === 'end') {
            // 停止/终态控制帧：只更新本地镜像状态，不伪造结束（流仍由服务端收尾）
            const frame = JSON.parse(event.data) as {
              runId?: null | number | string;
              status?: string;
            };
            if (
              chatRunId.value !== null &&
              String(frame.runId ?? '') === String(chatRunId.value) &&
              frame.status
            ) {
              chatRunStatus.value = frame.status;
            }
          } else if (event.event === 'message') {
            const chunk = JSON.parse(event.data) as AiChatStreamChunk;
            deps.onStreamChunk?.(chunk);
            if (chunk.sessionId) {
              sessionId.value = chunk.sessionId;
            }
            // Push 运行标识：首次非空即记录（同一轮后续帧重复携带，不覆盖）
            if (
              pushRunId.value === null &&
              chunk.pushRunId !== null &&
              chunk.pushRunId !== undefined
            ) {
              pushRunId.value = chunk.pushRunId;
            }
            if (chunk.degradedFrom) {
              degradedFrom.value = chunk.degradedFrom;
            }
            if (chunk.modelKey) {
              activeModelKey.value = chunk.modelKey;
            }
            // 本轮生效参数：服务端按「覆盖后终值」回显，供调试入口核对
            if (chunk.effectiveParameters) {
              effectiveParameters.value = chunk.effectiveParameters;
            }
            if (chunk.agentId !== null && chunk.agentId !== undefined) {
              agentId.value = chunk.agentId;
            }
            // 作用域以服务端回传为准：库内问答不携带 agentId（避免下一轮误带两个作用域）
            if (
              chunk.scopeKind === 'knowledge' &&
              chunk.scopeId !== null &&
              chunk.scopeId !== undefined
            ) {
              knowledgeBaseId.value = chunk.scopeId;
              agentId.value = null;
            } else if (chunk.scopeKind === 'agent') {
              knowledgeBaseId.value = null;
            }
            // 引用只认 done 帧：绑定裁决发生在服务端流结束之后，done 帧携带
            // 的才是最终被引用的集合（覆盖语义，空集清空）；中间帧即使带了
            // citations 也只是「注入的检索片段」，直接忽略，避免未引用的
            // 片段被挂进引用来源。
            if (chunk.done) {
              assistant.citations = chunk.citations?.length
                ? dedupeAiChatCitations(chunk.citations)
                : [];
              // 引用审计摘要与引用同帧下发（strict 已剔除未核实项）：
              // UI 只做可信度角标，不展示逐条 verified/unverified 明细。
              assistant.citationAudit = chunk.audit ?? null;
              //    ：done 帧携带本轮落库后的轮次元信息（seq/耗时/token），
              // 失败与用户中止不会走到这里，天然不带反馈入口。
              if (typeof chunk.assistantSeq === 'number') {
                assistant.seq = chunk.assistantSeq;
              }
              if (chunk.completedAt) {
                assistant.completedAt = chunk.completedAt;
              }
              if (typeof chunk.inputTokens === 'number') {
                assistant.inputTokens = chunk.inputTokens;
              }
              if (typeof chunk.outputTokens === 'number') {
                assistant.outputTokens = chunk.outputTokens;
              }
              if (typeof chunk.durationMs === 'number') {
                assistant.durationMs = chunk.durationMs;
              }
              // 模型/降级取本轮最终值（流内可能被多帧刷新）
              if (activeModelKey.value) {
                assistant.modelKey = activeModelKey.value;
              }
              if (degradedFrom.value) {
                assistant.degradedFrom = degradedFrom.value;
              }
            }
            // 文档生成提案：模型只提议，等待用户确认后才写入；
            // graph 挂起帧（phase=waiting_user）复用同一字段并额外携带 runId/nodeId/表单 schema。
            if (chunk.pendingAction) {
              pendingAction.value = chunk.pendingAction;
              waitingDraft.value = {};
            }
            // 思考增量独立通道：不进正文、不进阶段时间线
            if (chunk.phase === 'reasoning') {
              if (chunk.reasoningDelta) {
                assistant.reasoning =
                  (assistant.reasoning ?? '') + chunk.reasoningDelta;
              }
            } else if (chunk.phase === 'recommendations') {
              // 服务端一次性下发推荐追问（done 之前）；Agent 关闭时不展示
              recommendedQuestions.value = recommendationEnabled.value
                ? (chunk.recommendations ?? [])
                : [];
            } else if (chunk.phase && chunk.phase !== 'answer_final') {
              // 阶段帧（Agent/版本切换、无命中、检索故障）：本轮不带历史，需显式告知用户
              // answer_final 是引用重写终帧，不进阶段时间线（由下方整体替换正文）
              if (chunk.phase === 'retrieval_unavailable') {
                assistant.retrievalPhase = chunk.phase;
                assistant.error = resolveChatError({
                  code: 'retrieval_unavailable',
                });
              }
              const text =
                chunk.phaseText ||
                (chunk.phase === 'context_reset'
                  ? '智能体、发布版本或模型已切换，本轮从新上下文开始'
                  : chunk.phase === 'no_hit'
                    ? '知识库未命中相关内容，以下为无召回回答'
                    : chunk.phase === 'retrieval_unavailable'
                      ? '知识检索服务暂不可用'
                      : chunk.phase === 'preempt_applied'
                        ? '已应用运行纠偏'
                        : chunk.phase === 'stopped'
                          ? '已按你的要求停止本轮运行'
                          : '');
              if (chunk.phase === 'no_hit') {
                assistant.retrievalPhase = chunk.phase;
              }
              pushPhase(text);
              // Agentic 检索轮次：tool_call 帧只带展示名，按已知检索工具识别后累加
              // 实时计数器并叠加「检索中（第 N 轮）」；同一文案写 notice，供无阶段条
              // 的 app 端复用（不新增私有字段）。耗时由后续 tool_result 帧携带。
              if (chunk.phase === 'tool_call' && isRetrievalToolCall(text)) {
                retrievalRound += 1;
                const roundText = `检索中（第 ${retrievalRound} 轮）`;
                pushPhase(roundText);
                notice.value = roundText;
              } else if (
                // 工具调用阶段只进时间线；放进一次性提示会让横幅一直挂着上一轮的工具文案
                chunk.phase !== 'tool_call' &&
                chunk.phase !== 'tool_result'
              ) {
                notice.value = text;
              }
            }
            // 兼容不带 phase 的推荐帧
            if (chunk.recommendations?.length && recommendationEnabled.value) {
              recommendedQuestions.value = chunk.recommendations;
            }
            // 引用重写终帧：服务端已把 [ID:n] 替换为正式引用标记，
            // 必须整体替换而非追加，否则流式增量会与重写后的文本重复；
            // 空 delta（如紧随后的 done 帧）不得清空已重写的正文。
            if (chunk.phase === 'answer_final') {
              if (chunk.delta) {
                assistant.content = chunk.delta;
              }
            } else {
              assistant.content += chunk.delta ?? '';
            }
          } else if (event.event === 'citations') {
            // 引用补帧：正文与重写帧之后下发，仅刷新引用面板；
            // delta 恒为空，不参与正文拼接。仍按 chunkId 去重，兼容重复补帧。
            const frame = JSON.parse(event.data) as AiChatCitationsFrame;
            if (frame.sessionId) {
              sessionId.value = frame.sessionId;
            }
            assistant.citations = dedupeAiChatCitations(frame.citations);
            // 补帧同口径携带审计摘要（旧宿主无 audit 字段时为 null）
            assistant.citationAudit = frame.audit ?? null;
          } else if (event.event === 'error') {
            const payload = JSON.parse(event.data) as {
              code?: string;
              message?: string;
            };
            assistant.error = resolveChatError(payload);
          }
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
        // 传输中断时若服务端已挂起编排运行，按 runId 拉回快照重渲染待办卡片
        if (
          pendingAction.value?.runId !== null &&
          pendingAction.value?.runId !== undefined
        ) {
          void restoreWaitingAction();
        }
        // 断线后回源交互运行快照：服务端可能仍在生成，避免把「传输失败」当成运行结束
        const disconnectedRunId = chatRunId.value;
        if (disconnectedRunId !== null) {
          void refreshChatRunState(disconnectedRunId);
        }
      }
    } finally {
      if (generation === requestGeneration) {
        streaming.value = false;
        controller = null;
        clearPushStopTimer();
        pushStopInFlight = false;
        // 运行标识与覆盖一样只作用于本轮：无论成功、失败还是中止都清空，
        // 否则会把上一轮的 runId 误用于下一轮信号。
        pushRunId.value = null;
        chatRunId.value = null;
        chatAppendedCount.value = 0;
        // 覆盖只作用于本轮：无论成功、失败还是中止都清空，避免误带到下一轮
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

    // 无任何增量就失败（限流 / AI 未启用 / 登录失效）：调用方应把输入还原
    if (sessionId.value && !assistant.error) {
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
    if ((!content && attachments.length === 0) || streaming.value) {
      return true;
    }
    return await run(content, true, attachments);
  }

  /** 重新生成最后一条用户消息（连同附件原样重发） */
  async function regenerate() {
    const last = lastUserMessage();
    if (streaming.value || !last) {
      return;
    }
    if (!last.content && !last.attachments?.length) {
      return;
    }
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
    await run(last.content, false, last.attachments ?? []);
  }

  /** 纯本地中止（离开页面 / 组件卸载）：立即断流，不下发服务端信号 */
  function abort() {
    clearPushStopTimer();
    pushStopInFlight = false;
    controller?.abort();
    resetRecommendations();
  }

  /**
   * 分级停止：优先走交互运行（SSE `run` 帧下发的 chatRunId），其次 Push 运行；
   * 两者都没有（请求-响应轮次）直接本地中止。graceful 带看门狗，信号丢失时不会一直"生成中"。
   */
  function stop(mode: AiPushStopMode = 'graceful') {
    if (!streaming.value || pushStopInFlight) {
      return;
    }
    const chatRun = chatRunId.value;
    const pushRun = pushRunId.value;
    // 交互运行的 runId 与 Push 的 pushRunId 语义不同，必须分流到各自端点
    if (chatRun === null && pushRun === null) {
      abort();
      return;
    }
    pushStopInFlight = true;
    void (async () => {
      try {
        if (chatRun !== null) {
          await api.stopChat(chatRun, mode);
        } else if (pushRun !== null) {
          await api.pushStop(pushRun, { mode });
        }
      } catch {
        // 信号下发失败：本地兜底中止，避免无限生成
        controller?.abort();
      }
    })();
    if (mode === 'immediate') {
      pushStopInFlight = false;
      clearPushStopTimer();
      controller?.abort();
      return;
    }
    // graceful：等服务端在安全边界收尾；超时未见结束则本地中止
    clearPushStopTimer();
    pushStopTimer = setTimeout(() => {
      pushStopTimer = null;
      controller?.abort();
    }, deps.pushStopTimeoutMs ?? 15000);
  }

  /**
   * 追加输入：把消息交给正在生成的交互运行，在下一模型步安全边界合并（历史保留、不新开轮次）。
   * 仅在 chatRunId 存在时可用；applied=true 时回执计数并提示，否则写入 errorCode 文案。
   */
  async function appendInput(message: string): Promise<boolean> {
    const runId = chatRunId.value;
    if (!streaming.value || runId === null) {
      return false;
    }
    const text = message.trim();
    if (!text) {
      return false;
    }
    try {
      const ack = await api.appendChatInput(runId, text);
      if (ack.applied) {
        chatAppendedCount.value += 1;
        notice.value = `已接收追加输入（第 ${chatAppendedCount.value} 条）`;
        return true;
      }
      error.value = resolveChatRunErrorCode(ack.errorCode);
      return false;
    } catch (caught) {
      error.value = resolveTransportError(caught);
      return false;
    }
  }

  /**
   * 运行中纠偏：把用户指令交给服务端，在安全边界注入并续跑（历史保留、不新建轮次）。
   * 仅在 Push 运行活跃时可用；applied=false 或失败时写入可读原因，返回 false。
   */
  async function preempt(message: string): Promise<boolean> {
    const runId = pushRunId.value;
    if (!streaming.value || runId === null) {
      return false;
    }
    const text = message.trim();
    if (!text) {
      return false;
    }
    try {
      const result = await api.pushPreempt(runId, { message: text });
      if (result.applied) {
        pushPhase('已应用运行纠偏');
        notice.value = '已应用运行纠偏';
        return true;
      }
      error.value = resolvePushErrorCode(result.errorCode);
      return false;
    } catch (caught) {
      error.value = resolveTransportError(caught);
      return false;
    }
  }

  /**
   * 编辑最后一条用户消息并重发：服务端只支持回滚最后一轮，
   * 所以仅当目标就是最后一条 user 消息时可用；非最后一条忽略。
   */
  async function editResend(messageId: string, content: string) {
    if (streaming.value) {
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
    await run(text, false, last.attachments ?? []);
  }

  /** 丢弃本地上下文与当前 sessionId；返回被丢弃的会话 ID（可能为空） */
  function resetLocal(): string {
    const id = sessionId.value;
    requestGeneration += 1;
    controller?.abort();
    controller = null;
    resetRecommendations();
    clearContextUsage();
    streaming.value = false;
    messages.value = [];
    error.value = '';
    notice.value = '';
    phases.value = [];
    sessionId.value = '';
    degradedFrom.value = '';
    // 切换/重置即作废旧运行标识：迟到帧或迟到的停止信号不得再命中已中止的 runId
    pushRunId.value = null;
    chatRunId.value = null;
    chatRunStatus.value = '';
    chatAppendedCount.value = 0;
    activeModelKey.value = '';
    pendingAction.value = null;
    waitingDraft.value = {};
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
    controller?.abort();
    controller = null;
    resetRecommendations();
    clearContextUsage();
    streaming.value = false;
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
    error.value = '';
    notice.value = '';
    phases.value = [];
    degradedFrom.value = '';
    activeModelKey.value = modelKey.value;
    pushRunId.value = null;
    chatRunId.value = null;
    chatRunStatus.value = '';
    chatAppendedCount.value = 0;
    // 切换会话即丢弃上一会话的未确认提案卡片（提案仍可在有效期内用原入口确认）
    pendingAction.value = null;
    waitingDraft.value = {};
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
    controller?.abort();
    controller = null;
    resetRecommendations();
    clearContextUsage();
    streaming.value = false;
    knowledgeBaseId.value = next;
    agentId.value = null;
    sessionId.value = '';
    messages.value = [];
    error.value = '';
    notice.value = '';
    phases.value = [];
    degradedFrom.value = '';
    activeModelKey.value = '';
    pushRunId.value = null;
    chatRunId.value = null;
    chatRunStatus.value = '';
    chatAppendedCount.value = 0;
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
    controller?.abort();
    controller = null;
    resetRecommendations();
    clearContextUsage();
    streaming.value = false;
    agentId.value = next;
    // 切换智能体即离开知识库作用域：两个作用域同时存在会被服务端拒绝
    knowledgeBaseId.value = null;
    messages.value = [];
    error.value = '';
    phases.value = [];
    degradedFrom.value = '';
    activeModelKey.value = '';
    pushRunId.value = null;
    chatRunId.value = null;
    chatRunStatus.value = '';
    chatAppendedCount.value = 0;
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
    pendingActionBusy.value = true;
    try {
      if (
        typeof api.orchestrationPending !== 'function' ||
        typeof api.resumeOrchestration !== 'function'
      ) {
        throw new Error('当前端不支持编排恢复端点');
      }
      const snapshot = await api.orchestrationPending(action.runId);
      if (!snapshot?.runKey) {
        throw new Error('编排挂起快照已失效，请刷新会话后重试');
      }
      const result = await api.resumeOrchestration(
        action.runId,
        snapshot.runKey,
        payload,
      );
      pendingAction.value = null;
      waitingDraft.value = {};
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

  /** 写入挂起表单草稿（user_fillup 卡片用） */
  function setWaitingDraft(values: Record<string, unknown>) {
    waitingDraft.value = { ...values };
  }

  /**
   * 按当前会话拉取最近 `WaitingForUser` 运行并重渲染待办卡片。
   * 无挂起、端点不可用或请求失败时静默返回 null，不影响对话主链。
   */
  async function restoreWaitingAction() {
    const sid = sessionId.value;
    if (!sid || streaming.value) {
      return null;
    }
    if (
      typeof api.listOrchestrationRuns !== 'function' ||
      typeof api.orchestrationPending !== 'function'
    ) {
      return null;
    }
    try {
      const runs = await api.listOrchestrationRuns(sid, 20);
      const waiting = runs.find((item) => item.status === 'WaitingForUser');
      if (!waiting) {
        return null;
      }
      const snapshot = await api.orchestrationPending(waiting.runId);
      const restored = snapshot?.pendingAction ?? null;
      if (!restored) {
        return null;
      }
      pendingAction.value = restored;
      waitingDraft.value = {};
      notice.value = restored.summary || '编排运行正在等待人工处理';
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
    pendingActionBusy.value = true;
    try {
      const result = await api.confirmToolAction(action.id);
      pendingAction.value = null;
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
        pendingAction.value = null;
        waitingDraft.value = {};
        return true;
      }
      const result = await submitWaitingAction({ approved: false });
      return result !== null;
    }
    pendingActionBusy.value = true;
    try {
      const cancelled = await api.cancelToolAction(action.id);
      pendingAction.value = null;
      return cancelled;
    } finally {
      pendingActionBusy.value = false;
    }
  }

  /**
   * 回源交互运行快照（GET /ai/chat/runs/{runId}）：断线重连/刷新后恢复控件状态。
   * 仅当运行仍处于 running/stopping 时回填本轮 runId 与状态；已结束或不存在返回 null。
   */
  async function refreshChatRunState(runId: number | string) {
    const key = String(runId);
    try {
      const snapshot = await api.chatRunState(key);
      if (!snapshot || String(snapshot.runId) !== key) {
        return null;
      }
      if (snapshot.status === 'running' || snapshot.status === 'stopping') {
        chatRunId.value = key;
        chatRunStatus.value = snapshot.status;
      }
      if (typeof snapshot.appendedCount === 'number') {
        chatAppendedCount.value = snapshot.appendedCount;
      }
      return snapshot;
    } catch {
      return null;
    }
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
    refreshChatRunState,
    submitWaitingAction,
    confirmPendingAction,
    cancelPendingAction,
    canSend,
    send,
    stop,
    abort,
    preempt,
    appendInput,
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
