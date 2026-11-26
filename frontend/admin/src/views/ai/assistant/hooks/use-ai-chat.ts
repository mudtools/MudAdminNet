import type {
  AiChatAttachment,
  AiChatCitation,
  AiChatId,
  AiChatStreamChunk,
} from '@/api/ai/chat/model';

import { computed, ref } from 'vue';

import {
  deleteAiSession,
  rollbackAiSessionTurn,
  saveAiPreference,
} from '@/api/ai/chat';
import { handleUnauthorizedLogout } from '@/api/helper';
import { UNAUTHORIZED_CODE } from '@/constants';
import { useAppConfig } from '@/hooks/use-app-config';
import { useAccessStore } from '@/stores';
import { postSseStream, SseStreamError } from '@/utils/sse/post-stream';

import { dedupeAiChatCitations } from '../model/chat-citation';
import { resolveChatError, resolveTransportError } from '../model/chat-error';
import { buildChatRequest } from '../model/chat-request';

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

/**
 * AI 对话组合式函数（docs v2.0 §5.9 + ai-assistant-remediation-plan §6.3）：
 * - 流式走 POST + fetch，不复用推送 SSE（推送会自动重连，对话不能重放请求）；
 * - 历史唯一真相在服务端会话库：每轮只提交一条 user 消息（ADR-01），
 *   `regenerate()` 先回滚服务端最后一轮再重发，避免历史出现重复轮次；
 * - `stop()` 中止底层请求并保留已生成内容；
 * - `clear()` 删除服务端会话（逻辑删会话 + 物理删轮次）；
 * - `switchModel()` 切换模型即清空本地上下文并删除旧会话（跨模型复用历史会上下文超限/工具调用失败）；
 * - 登录失效交回全局 401 处理（不单独提示）。
 */
export function useAiChat() {
  const { apiURL, clientId } = useAppConfig(
    import.meta.env,
    import.meta.env.PROD,
  );
  const accessStore = useAccessStore();

  const messages = ref<AiChatBubble[]>([]);
  const streaming = ref(false);
  const sessionId = ref<string>('');
  const modelKey = ref<string>('');
  /** 当前已发布智能体；切换时保留 sessionId，让后端比较发布版本并重置上下文。 */
  const agentId = ref<AiChatId | null>(null);
  const error = ref<string>('');
  /** 本轮实际发生降级时的原模型标识（空 = 未降级），用于顶部提示 */
  const degradedFrom = ref<string>('');
  /** 本轮实际服务的模型标识（流式首帧回传；未降级时与所选一致） */
  const activeModelKey = ref<string>('');
  /** 一次性提示（上下文重置等阶段帧），发送下一轮时自动清除 */
  const notice = ref<string>('');
  /** 本轮处理时间线（消费 phase 帧；同一文案去重，一轮结束时保留供回看） */
  const phases = ref<string[]>([]);
  let controller: AbortController | null = null;
  /** 切换 Agent/会话时使旧流的迟到帧失效，避免把旧引用或旧 Agent 写回新上下文。 */
  let requestGeneration = 0;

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
    );
  }

  /**
   * 执行一轮对话；返回 false 表示"没有任何产出就失败了"（限流 / AI 未启用），
   * 页面据此把用户输入放回输入框（docs v2.0 §4.3：限流时保留已输入内容）。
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
        url: `${apiURL}/ai/chat/stream`,
        body,
        headers: {
          Authorization: `Bearer ${accessStore.accessToken ?? ''}`,
          ClientID: clientId ?? '',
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
        // 登录失效：交回全局 401 处理（登出 + 提示），页面不再重复提示
        try {
          handleUnauthorizedLogout();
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

    // 无任何增量就失败（限流 / AI 未启用 / 登录失效）：调用方应把输入还原
    return assistant.content.length > 0 || !assistant.error;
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
        await rollbackAiSessionTurn(sessionId.value);
      } catch {
        // 会话已过期/本轮未落库：服务端本来就没有可回滚的轮次
      }
    }
    await run(last.content, false, last.attachments ?? []);
  }

  /** 中止生成 */
  function stop() {
    controller?.abort();
  }

  /**
   * 编辑最后一条用户消息并重发（D-3）：服务端只支持回滚最后一轮，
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
        await rollbackAiSessionTurn(sessionId.value);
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
        await deleteAiSession(id);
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
  ) {
    requestGeneration += 1;
    controller?.abort();
    controller = null;
    streaming.value = false;
    messages.value = bubbles;
    sessionId.value = id;
    if (sessionAgentId !== undefined) {
      agentId.value = sessionAgentId;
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
    agentId.value = id;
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
    streaming.value = false;
    agentId.value = next;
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
      await saveAiPreference(key);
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
    error,
    notice,
    phases,
    degradedFrom,
    activeModelKey,
    canSend,
    send,
    stop,
    clear,
    setModel,
    setAgent,
    switchAgent,
    switchModel,
    regenerate,
    editResend,
    openSession,
    clearNotice,
  };
}
