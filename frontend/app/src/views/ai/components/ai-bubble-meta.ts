import type { AiAgentModelParameters } from '@mud/contracts/ai';
import type { AiChatBubble } from '@mud/core/ai';

import type { ComputedRef } from 'vue';

import { computed } from 'vue';

import { $t as t } from '@/locales';
import {
  formatDuration,
  formatFullTime,
  formatRelativeTime,
  formatTokenSummary,
} from '@mud/core/ai';

/** 采样参数的展示名（未知键回退到通用前缀） */
const PARAMETER_LABEL_KEYS: Record<string, string> = {
  temperature: 'pages.app.ai.message.paramTemperature',
  topP: 'pages.app.ai.message.paramTopP',
  maxOutputTokens: 'pages.app.ai.message.paramMaxOutputTokens',
  reasoningEffort: 'pages.app.ai.message.paramReasoningEffort',
  reasoningOutput: 'pages.app.ai.message.paramReasoningOutput',
};

export interface AiBubbleMetaDeps {
  debugSampling?: () => boolean | undefined;
  effectiveParameters?: () => AiAgentModelParameters | null | undefined;
  messages: () => AiChatBubble[];
  resolveModelName?: () => ((modelKey?: null | string) => string) | undefined;
}

export interface AiBubbleDetailRow {
  label: string;
  value: string;
}

/**
 * 移动端气泡元信息与「消息详情」的计算（FR-5 / FR-5.3）。
 * 全部为纯函数 + 一个「最后一轮助手」标记，模板与弹层共用，避免重复实现。
 */
export function createAiBubbleMeta(deps: AiBubbleMetaDeps) {
  /** 采样参数属「本轮」粒度：仅最后一轮助手消息携带 */
  const lastAssistantId: ComputedRef<string> = computed(() => {
    const list = deps.messages().filter((item) => item.role === 'assistant');
    return list.at(-1)?.id ?? '';
  });

  function modelLabelOf(bubble: AiChatBubble) {
    const key = bubble.modelKey?.trim();
    if (!key) return '';
    return deps.resolveModelName?.()?.(key) || key;
  }

  function degradedLabelOf(bubble: AiChatBubble) {
    const key = bubble.degradedFrom?.trim();
    if (!key) return '';
    return deps.resolveModelName?.()?.(key) || key;
  }

  function degradeTooltipOf(bubble: AiChatBubble) {
    const from = degradedLabelOf(bubble);
    const current = modelLabelOf(bubble);
    if (!from || !current) return '';
    return t('pages.app.ai.message.degradeTooltip', { from, current });
  }

  function relativeTimeOf(bubble: AiChatBubble) {
    return formatRelativeTime(bubble.completedAt);
  }

  function hasMetaOf(bubble: AiChatBubble) {
    return Boolean(modelLabelOf(bubble) || relativeTimeOf(bubble));
  }

  function parameterRowsOf(bubble: AiChatBubble): AiBubbleDetailRow[] {
    const parameters = deps.effectiveParameters?.();
    if (
      !deps.debugSampling?.() ||
      bubble.id !== lastAssistantId.value ||
      !parameters
    ) {
      return [];
    }
    return Object.entries(parameters)
      .filter(([, value]) => value !== null && value !== undefined)
      .map(([key, value]) => ({
        label: t(PARAMETER_LABEL_KEYS[key] ?? `pages.app.ai.message.${key}`),
        value: String(value),
      }));
  }

  function detailRowsOf(bubble: AiChatBubble): AiBubbleDetailRow[] {
    const rows: AiBubbleDetailRow[] = [];
    const model = modelLabelOf(bubble);
    if (model) {
      rows.push({ label: t('pages.app.ai.message.detailModel'), value: model });
    }
    if (bubble.degradedFrom) {
      rows.push({
        label: t('pages.app.ai.message.detailDegraded'),
        value: `${degradedLabelOf(bubble) || bubble.degradedFrom} → ${model}`,
      });
    }
    const fullTime = formatFullTime(bubble.completedAt);
    if (fullTime) {
      rows.push({
        label: t('pages.app.ai.message.detailTime'),
        value: fullTime,
      });
    }
    const tokens = formatTokenSummary(bubble.inputTokens, bubble.outputTokens);
    if (tokens.available) {
      rows.push({
        label: t('pages.app.ai.message.detailInputTokens'),
        value: tokens.input,
      });
      rows.push({
        label: t('pages.app.ai.message.detailOutputTokens'),
        value: tokens.output,
      });
    }
    if (tokens.total !== '—') {
      rows.push({
        label: t('pages.app.ai.message.detailTotalTokens'),
        value: tokens.total,
      });
    }
    const duration = formatDuration(bubble.durationMs);
    if (duration !== '—') {
      rows.push({
        label: t('pages.app.ai.message.detailDuration'),
        value: duration,
      });
    }
    return [...rows, ...parameterRowsOf(bubble)];
  }

  function hasDetailOf(bubble: AiChatBubble) {
    return detailRowsOf(bubble).length > 0;
  }

  return {
    lastAssistantId,
    modelLabelOf,
    degradedLabelOf,
    degradeTooltipOf,
    relativeTimeOf,
    hasMetaOf,
    detailRowsOf,
    hasDetailOf,
  };
}
