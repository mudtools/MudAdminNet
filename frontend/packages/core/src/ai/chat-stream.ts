import type {
  AiAgentModelParameters,
  AiChatCitationsFrame,
  AiChatId,
  AiChatStreamChunk,
  AiPendingAction,
} from '@mud/contracts/ai';

import type { Ref } from 'vue';

import type { SseEvent } from '../sse/index.js';
import type { AiChatBubble } from './chat.js';

import {
  AI_RETRIEVAL_TOOL_DISPLAY_NAMES,
  AI_RETRIEVAL_TOOL_PHASE_TEXTS,
} from '@mud/contracts/ai';

import { dedupeAiChatCitations } from './chat-citation.js';
import { resolveChatError } from './chat-error.js';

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

/** 流式事件归约所需的状态句柄（全部来自 useAiChat 当前轮的响应式状态） */
export interface ChatStreamContext {
  activeModelKey: Ref<string>;
  agentId: Ref<AiChatId | null>;
  assistant: AiChatBubble;
  chatAppendedCount: Ref<number>;
  chatRunId: Ref<AiChatId | null>;
  chatRunStatus: Ref<string>;
  degradedFrom: Ref<string>;
  effectiveParameters: Ref<AiAgentModelParameters | null>;
  knowledgeBaseId: Ref<AiChatId | null>;
  notice: Ref<string>;
  onStreamChunk?: (chunk: AiChatStreamChunk) => void;
  pendingAction: Ref<AiPendingAction | null>;
  phases: Ref<string[]>;
  pushRunId: Ref<AiChatId | null>;
  recommendedQuestions: Ref<string[]>;
  recommendationEnabled: Ref<boolean>;
  retrievalRound: { value: number };
  sessionId: Ref<string>;
  /** 记录收到 input_accepted 帧的次数：用于与 HTTP ack 去重，避免追加计数重复累加 */
  streamRevision: { value: number };
  waitingDraft: Ref<Record<string, unknown>>;
}

function pushPhase(phases: Ref<string[]>, text: string) {
  if (!text || phases.value.at(-1) === text) {
    return;
  }
  phases.value.push(text);
}

function phaseFallbackText(phase: string): string {
  switch (phase) {
    case 'context_reset':
      return '智能体、发布版本或模型已切换，本轮从新上下文开始';
    case 'no_hit':
      return '知识库未命中相关内容，以下为无召回回答';
    case 'preempt_applied':
      return '已应用运行纠偏';
    case 'retrieval_unavailable':
      return '知识检索服务暂不可用';
    case 'stopped':
      return '已按你的要求停止本轮运行';
    default:
      return '';
  }
}

function applyRunFrame(event: SseEvent, ctx: ChatStreamContext) {
  const frame = JSON.parse(event.data) as {
    runId?: null | number | string;
    sessionId?: null | string;
  };
  if (
    ctx.chatRunId.value === null &&
    frame.runId !== null &&
    frame.runId !== undefined
  ) {
    ctx.chatRunId.value = String(frame.runId);
  }
  if (frame.sessionId) {
    ctx.sessionId.value = frame.sessionId;
  }
  ctx.chatRunStatus.value = 'running';
}

function applyInputAccepted(event: SseEvent, ctx: ChatStreamContext) {
  const frame = JSON.parse(event.data) as {
    appendedCount?: number;
    runId?: null | number | string;
    status?: string;
  };
  if (
    ctx.chatRunId.value !== null &&
    String(frame.runId ?? '') === String(ctx.chatRunId.value)
  ) {
    if (typeof frame.appendedCount === 'number') {
      ctx.chatAppendedCount.value = frame.appendedCount;
      ctx.streamRevision.value += 1;
    }
    if (frame.status) {
      ctx.chatRunStatus.value = frame.status;
    }
    ctx.notice.value = `已接收追加输入（第 ${ctx.chatAppendedCount.value} 条）`;
  }
}

function applyStoppedFrame(event: SseEvent, ctx: ChatStreamContext) {
  const frame = JSON.parse(event.data) as {
    runId?: null | number | string;
    status?: string;
  };
  if (
    ctx.chatRunId.value !== null &&
    String(frame.runId ?? '') === String(ctx.chatRunId.value) &&
    frame.status
  ) {
    ctx.chatRunStatus.value = frame.status;
  }
}

function applyMessageChunk(event: SseEvent, ctx: ChatStreamContext) {
  const chunk = JSON.parse(event.data) as AiChatStreamChunk;
  ctx.onStreamChunk?.(chunk);
  if (chunk.sessionId) {
    ctx.sessionId.value = chunk.sessionId;
  }
  // Push 运行标识：首次非空即记录（同一轮后续帧重复携带，不覆盖）
  if (
    ctx.pushRunId.value === null &&
    chunk.pushRunId !== null &&
    chunk.pushRunId !== undefined
  ) {
    ctx.pushRunId.value = chunk.pushRunId;
  }
  if (chunk.degradedFrom) {
    ctx.degradedFrom.value = chunk.degradedFrom;
  }
  if (chunk.modelKey) {
    ctx.activeModelKey.value = chunk.modelKey;
  }
  // 本轮生效参数：服务端按「覆盖后终值」回显，供调试入口核对
  if (chunk.effectiveParameters) {
    ctx.effectiveParameters.value = chunk.effectiveParameters;
  }
  if (chunk.agentId !== null && chunk.agentId !== undefined) {
    ctx.agentId.value = chunk.agentId;
  }
  // 作用域以服务端回传为准：库内问答不携带 agentId（避免下一轮误带两个作用域）
  if (
    chunk.scopeKind === 'knowledge' &&
    chunk.scopeId !== null &&
    chunk.scopeId !== undefined
  ) {
    ctx.knowledgeBaseId.value = chunk.scopeId;
    ctx.agentId.value = null;
  } else if (chunk.scopeKind === 'agent') {
    ctx.knowledgeBaseId.value = null;
  }

  if (chunk.done) {
    // 引用只认 done 帧：绑定裁决发生在服务端流结束之后，done 帧携带的才是最终引用集合
    ctx.assistant.citations = chunk.citations?.length
      ? dedupeAiChatCitations(chunk.citations)
      : [];
    ctx.assistant.citationAudit = chunk.audit ?? null;
    // done 帧携带本轮落库后的轮次元信息（seq/耗时/token），
    // 失败与用户中止不会走到这里，天然不带反馈入口。
    if (typeof chunk.assistantSeq === 'number') {
      ctx.assistant.seq = chunk.assistantSeq;
    }
    if (chunk.completedAt) {
      ctx.assistant.completedAt = chunk.completedAt;
    }
    if (typeof chunk.inputTokens === 'number') {
      ctx.assistant.inputTokens = chunk.inputTokens;
    }
    if (typeof chunk.outputTokens === 'number') {
      ctx.assistant.outputTokens = chunk.outputTokens;
    }
    if (typeof chunk.durationMs === 'number') {
      ctx.assistant.durationMs = chunk.durationMs;
    }
    if (ctx.activeModelKey.value) {
      ctx.assistant.modelKey = ctx.activeModelKey.value;
    }
    if (ctx.degradedFrom.value) {
      ctx.assistant.degradedFrom = ctx.degradedFrom.value;
    }
  }
  // 文档生成提案：模型只提议，等待用户确认后才写入；
  // graph 挂起帧（phase=waiting_user）复用同一字段并额外携带 runId/nodeId/表单 schema。
  if (chunk.pendingAction) {
    ctx.pendingAction.value = chunk.pendingAction;
    ctx.waitingDraft.value = {};
  }

  if (chunk.phase === 'reasoning') {
    // 思考增量独立通道：不进正文、不进阶段时间线
    if (chunk.reasoningDelta) {
      ctx.assistant.reasoning =
        (ctx.assistant.reasoning ?? '') + chunk.reasoningDelta;
    }
  } else if (chunk.phase === 'recommendations') {
    // 服务端一次性下发推荐追问（done 之前）；Agent 关闭时不展示
    ctx.recommendedQuestions.value = ctx.recommendationEnabled.value
      ? (chunk.recommendations ?? [])
      : [];
  } else if (chunk.phase && chunk.phase !== 'answer_final') {
    // 阶段帧（Agent/版本切换、无命中、检索故障）：本轮不带历史，需显式告知用户
    if (chunk.phase === 'retrieval_unavailable') {
      ctx.assistant.retrievalPhase = chunk.phase;
      ctx.assistant.error = resolveChatError({
        code: 'retrieval_unavailable',
      });
    }
    if (chunk.phase === 'no_hit') {
      ctx.assistant.retrievalPhase = chunk.phase;
    }
    const text = chunk.phaseText || phaseFallbackText(chunk.phase);
    pushPhase(ctx.phases, text);
    // Agentic 检索轮次：tool_call 帧只带展示名，按已知检索工具识别后累加
    // 实时计数器并叠加「检索中（第 N 轮）」；同一文案写 notice，供无阶段条端复用。
    if (chunk.phase === 'tool_call' && isRetrievalToolCall(text)) {
      ctx.retrievalRound.value += 1;
      const roundText = `检索中（第 ${ctx.retrievalRound.value} 轮）`;
      pushPhase(ctx.phases, roundText);
      ctx.notice.value = roundText;
    } else if (
      // 工具调用阶段只进时间线；放进一次性提示会让横幅一直挂着上一轮的工具文案
      chunk.phase !== 'tool_call' &&
      chunk.phase !== 'tool_result'
    ) {
      ctx.notice.value = text;
    }
  }
  // 兼容不带 phase 的推荐帧
  if (chunk.recommendations?.length && ctx.recommendationEnabled.value) {
    ctx.recommendedQuestions.value = chunk.recommendations;
  }
  // 引用重写终帧：服务端已把 [ID:n] 替换为正式引用标记，
  // 必须整体替换而非追加，否则流式增量会与重写后的文本重复；
  // 空 delta（如紧随后的 done 帧）不得清空已重写的正文。
  if (chunk.phase === 'answer_final') {
    if (chunk.delta) {
      ctx.assistant.content = chunk.delta;
    }
  } else {
    ctx.assistant.content += chunk.delta ?? '';
  }
}

/**
 * 将一条 SSE 帧归约到当前轮状态。未知事件忽略；单帧解析失败由调用方流式层处理。
 */
export function applyChatStreamEvent(event: SseEvent, ctx: ChatStreamContext) {
  if (event.event === 'run') {
    applyRunFrame(event, ctx);
  } else if (event.event === 'input_accepted') {
    applyInputAccepted(event, ctx);
  } else if (event.event === 'stopped' || event.event === 'end') {
    applyStoppedFrame(event, ctx);
  } else if (event.event === 'message') {
    applyMessageChunk(event, ctx);
  } else if (event.event === 'citations') {
    // 引用补帧：正文与重写帧之后下发，仅刷新引用面板；
    // delta 恒为空，不参与正文拼接。仍按 chunkId 去重，兼容重复补帧。
    const frame = JSON.parse(event.data) as AiChatCitationsFrame;
    if (frame.sessionId) {
      ctx.sessionId.value = frame.sessionId;
    }
    ctx.assistant.citations = dedupeAiChatCitations(frame.citations);
    ctx.assistant.citationAudit = frame.audit ?? null;
  } else if (event.event === 'error') {
    const payload = JSON.parse(event.data) as {
      code?: string;
      message?: string;
    };
    ctx.assistant.error = resolveChatError(payload);
  }
}
