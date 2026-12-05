import type {
  AiAgentQuestionRecommend,
  AiChatAttachment,
  AiChatCitation,
  AiChatId,
  AiChatStreamChunk,
} from '@mud/contracts/ai';

import type { AiApi } from './client.js';

import { computed, ref } from 'vue';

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
  onUnauthorized?(): void;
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
  /** no_hit 等检索阶段，用于在气泡内保留语义。 */
  retrievalPhase?: string;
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

const defaultQuestionRecommendPrompt =
  '根据最近一轮用户问题与助手回答，推荐 3 个用户可能继续追问的问题。';

/** 模型只需返回 JSON 数组；拒绝把说明文字或异常输出展示成问题按钮。 */
function parseRecommendedQuestions(content: string) {
  const text = content.trim();
  const start = text.indexOf('[');
  const end = text.lastIndexOf(']');
  if (start < 0 || end <= start) {
    return [];
  }
  try {
    const parsed: unknown = JSON.parse(text.slice(start, end + 1));
    if (!Array.isArray(parsed)) {
      return [];
    }
    return [
      ...new Set(
        parsed
          .filter((item): item is string => typeof item === 'string')
          .map((item) => item.trim())
          .filter((item) => item.length > 0),
      ),
    ].slice(0, 3);
  } catch {
    return [];
  }
}

function buildQuestionRecommendPrompt(
  config: AiAgentQuestionRecommend,
  userContent: string,
  assistantContent: string,
) {
  const instruction = config.prompt?.trim() || defaultQuestionRecommendPrompt;
  // 单条消息服务端上限 8000 字符，按提示词长度分配本轮上下文预算。
  const contextBudget = Math.max(0, 7600 - instruction.length - 120);
  const userContext = userContent.slice(-Math.min(2000, contextBudget));
  const assistantBudget = Math.max(0, contextBudget - userContext.length);
  const assistantContext =
    assistantBudget > 0 ? assistantContent.slice(-assistantBudget) : '';
  return [
    instruction,
    '',
    '请仅输出 JSON 字符串数组，不要输出解释、Markdown 或代码围栏。',
    `用户问题：${userContext || '（本轮仅发送附件）'}`,
    `助手回答：${assistantContext}`,
  ].join('\n');
}

/**
 * AI 对话组合式函数（docs/需求说明-01-系统基础设施.md + docs/需求说明-05-AI.md）：
 * - 流式走 POST + fetch，不复用推送 SSE（推送会自动重连，对话不能重放请求）；
 * - 历史唯一真相在服务端会话库：每轮只提交一条 user 消息，
 *   `regenerate()` 先回滚服务端最后一轮再重发，避免历史出现重复轮次；
 * - `stop()` 中止底层请求并保留已生成内容；
 * - `clear()` 删除服务端会话（逻辑删会话 + 物理删轮次）；
 * - `switchModel()` 切换模型即清空本地上下文并删除旧会话（跨模型复用历史会上下文超限/工具调用失败）；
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
  /** 一次性提示（上下文重置等阶段帧），发送下一轮时自动清除 */
  const notice = ref<string>('');
  /** 本轮处理时间线（消费 phase 帧；同一文案去重，一轮结束时保留供回看） */
  const phases = ref<string[]>([]);
  /** 已选择 Agent 的追问推荐配置；缺省保持旧版单轮链路。 */
  const questionRecommend = ref<AiAgentQuestionRecommend | null>(null);
  const recommendedQuestions = ref<string[]>([]);
  let controller: AbortController | null = null;
  let recommendationController: AbortController | null = null;
  /** 切换 Agent/会话时使旧流的迟到帧失效，避免把旧引用或旧 Agent 写回新上下文。 */
  let requestGeneration = 0;

  function cancelQuestionRecommendation() {
    recommendationController?.abort();
    recommendationController = null;
    recommendedQuestions.value = [];
  }

  function pushPhase(text: string) {
    if (!text || phases.value.at(-1) === text) {
      return;
    }
    phases.value.push(text);
  }

  const canSend = computed(() => !streaming.value);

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
    );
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
    cancelQuestionRecommendation();
    if (appendUser) {
      messages.value.push({
        id: nextId(),
        role: 'user',
        content: text,
        ...(attachments.length > 0 ? { attachments } : {}),
      });
    }
    const body = buildRequest(text, attachments);

    const assistant: AiChatBubble = {
      id: nextId(),
      role: 'assistant',
      content: '',
    };
    messages.value.push(assistant);
    streaming.value = true;
    error.value = '';
    notice.value = '';
    phases.value = [];
    degradedFrom.value = '';
    activeModelKey.value = modelKey.value;
    controller = new AbortController();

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
          if (event.event === 'message') {
            const chunk = JSON.parse(event.data) as AiChatStreamChunk;
            if (chunk.sessionId) {
              sessionId.value = chunk.sessionId;
            }
            if (chunk.degradedFrom) {
              degradedFrom.value = chunk.degradedFrom;
            }
            if (chunk.modelKey) {
              activeModelKey.value = chunk.modelKey;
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
            if (chunk.citations?.length) {
              assistant.citations = dedupeAiChatCitations([
                ...(assistant.citations ?? []),
                ...chunk.citations,
              ]);
            }
            // 阶段帧（Agent/版本切换、无命中、检索故障）：本轮不带历史，需显式告知用户
            if (chunk.phase) {
              if (chunk.phase === 'retrieval_unavailable') {
                assistant.retrievalPhase = chunk.phase;
                assistant.error = resolveChatError({
                  code: 'retrieval_unavailable',
                });
                error.value = assistant.error;
              }
              const text =
                chunk.phaseText ||
                (chunk.phase === 'context_reset'
                  ? '智能体、发布版本或模型已切换，本轮从新上下文开始'
                  : chunk.phase === 'no_hit'
                    ? '知识库未命中相关内容，以下为无召回回答'
                    : chunk.phase === 'retrieval_unavailable'
                      ? '知识检索服务暂不可用'
                      : '');
              if (chunk.phase === 'no_hit') {
                assistant.retrievalPhase = chunk.phase;
              }
              notice.value = text;
              pushPhase(text);
            }
            assistant.content += chunk.delta ?? '';
          } else if (event.event === 'error') {
            const payload = JSON.parse(event.data) as {
              code?: string;
              message?: string;
            };
            assistant.error = resolveChatError(payload);
            error.value = assistant.error;
          }
        },
      });
    } catch (caught) {
      if (generation !== requestGeneration) {
        return false;
      }
      if (isAbort(caught)) {
        // 用户主动停止：保留已生成内容，不视为错误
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
        const message = resolveTransportError(caught);
        assistant.error = message;
        error.value = message;
      }
    } finally {
      if (generation === requestGeneration) {
        streaming.value = false;
        controller = null;
        if (!assistant.content) {
          // 没有产出：清掉占位气泡，避免空白消息残留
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
        }
      }
    }

    if (
      generation === requestGeneration &&
      assistant.content.length > 0 &&
      !assistant.error
    ) {
      await generateQuestionRecommendations(generation, assistant.content);
    }

    // 无任何增量就失败（限流 / AI 未启用 / 登录失效）：调用方应把输入还原
    return assistant.content.length > 0 || !assistant.error;
  }

  /** 使用独立临时会话生成追问，失败只影响推荐，不改变主对话错误态。 */
  async function generateQuestionRecommendations(
    generation: number,
    assistantContent: string,
  ) {
    const config = questionRecommend.value;
    if (
      !config ||
      config.enabled === false ||
      generation !== requestGeneration
    ) {
      return;
    }
    const prompt = buildQuestionRecommendPrompt(
      config,
      lastUserMessage()?.content ?? '',
      assistantContent,
    );
    const requestController = new AbortController();
    recommendationController = requestController;
    // 推荐生成期间仍占用本轮发送锁，避免下一轮清掉尚未投递的附件。
    streaming.value = true;
    let temporarySessionId = '';
    let recommendationContent = '';
    try {
      await postSseStream({
        url: deps.streamUrl,
        // 辅助生成不走选中 Agent 的强制召回/工具链，避免无命中时无法产出推荐。
        body: buildChatRequest(prompt, '', modelKey.value),
        headers: {
          Authorization: `Bearer ${deps.getAccessToken() ?? ''}`,
          ClientID: deps.getClientId() ?? '',
        },
        signal: requestController.signal,
        onEvent: (event) => {
          if (generation !== requestGeneration || event.event !== 'message') {
            return;
          }
          const chunk = JSON.parse(event.data) as AiChatStreamChunk;
          if (chunk.sessionId) {
            temporarySessionId = chunk.sessionId;
          }
          recommendationContent += chunk.delta ?? '';
        },
      });
      if (generation === requestGeneration) {
        recommendedQuestions.value = parseRecommendedQuestions(
          recommendationContent,
        );
      }
    } catch {
      // 推荐失败不回退到启用状态，也不污染主对话；下一次发送可重新生成。
    } finally {
      if (recommendationController === requestController) {
        recommendationController = null;
      }
      if (generation === requestGeneration) {
        streaming.value = false;
      }
      if (temporarySessionId) {
        try {
          await api.deleteSession(temporarySessionId);
        } catch {
          // 临时会话可能已过期：清理失败不影响推荐结果与主对话。
        }
      }
    }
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

  /** 中止生成 */
  function stop() {
    const recommending = recommendationController !== null;
    controller?.abort();
    cancelQuestionRecommendation();
    if (recommending) {
      streaming.value = false;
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

  /** 清空页面上下文并删除服务端会话 */
  async function clear() {
    const id = sessionId.value;
    requestGeneration += 1;
    controller?.abort();
    controller = null;
    cancelQuestionRecommendation();
    streaming.value = false;
    messages.value = [];
    error.value = '';
    notice.value = '';
    phases.value = [];
    sessionId.value = '';
    degradedFrom.value = '';
    activeModelKey.value = '';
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
    cancelQuestionRecommendation();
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
    cancelQuestionRecommendation();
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
  }

  /** 更新所选 Agent 的推荐配置；缺省或关闭时清理旧推荐并中止在途生成。 */
  function setQuestionRecommend(config?: AiAgentQuestionRecommend | null) {
    questionRecommend.value = config ? { ...config } : null;
    cancelQuestionRecommendation();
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
    cancelQuestionRecommendation();
    streaming.value = false;
    agentId.value = next;
    // 切换智能体即离开知识库作用域：两个作用域同时存在会被服务端拒绝
    knowledgeBaseId.value = null;
    messages.value = [];
    error.value = '';
    phases.value = [];
    degradedFrom.value = '';
    activeModelKey.value = '';
    notice.value = '已切换智能体，下一轮将按该智能体的发布版本重新开始';
  }

  /** 切换模型：先清空本地上下文与服务端快照，再换模型（避免跨模型复用历史），并记住用户偏好 */
  async function switchModel(key: string) {
    if (!key || key === modelKey.value) {
      return;
    }
    await clear();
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
    degradedFrom,
    activeModelKey,
    recommendedQuestions,
    canSend,
    send,
    stop,
    clear,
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
  };
}
