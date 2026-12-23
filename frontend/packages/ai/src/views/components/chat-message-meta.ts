import type { AiAgentModelParameters } from '@mud/contracts/ai';
import type { AiChatBubble } from '@mud/core/ai';

import type { ComputedRef } from 'vue';

import { computed } from 'vue';

import {
  formatDuration,
  formatFullTime,
  formatRelativeTime,
  formatTokenSummary,
} from '@mud/core/ai';

export interface ChatMessageParameterRow {
  key: string;
  label: string;
  value: string;
}

export interface ChatMessageMeta {
  modelLabel: ComputedRef<string>;
  degradedFromLabel: ComputedRef<string>;
  degradeTooltip: ComputedRef<string>;
  relativeTime: ComputedRef<string>;
  fullTime: ComputedRef<string>;
  hasMeta: ComputedRef<boolean>;
  tokenSummary: ComputedRef<ReturnType<typeof formatTokenSummary>>;
  durationText: ComputedRef<string>;
  hasDetail: ComputedRef<boolean>;
  parameterRows: ComputedRef<ChatMessageParameterRow[]>;
}

/**
 * 气泡元信息与「消息详情」的展示数据（FR-5）：
 * 模型名 / 降级原模型 / 相对时间与完整时间 / Token / 耗时 / 采样参数。
 * 操作条元信息行与详情浮层共用同一份计算，避免两处口径漂移。
 */
export function useChatMessageMeta(props: {
  /** 本轮生效采样参数（管理端「参数调试」开启时展示） */
  effectiveParameters?: AiAgentModelParameters | null;
  item: AiChatBubble;
  /** modelKey → 展示名；缺省回退 modelKey 原文（FR-5.1） */
  resolveModelName?: (modelKey?: null | string) => string;
}): ChatMessageMeta {
  const current = computed(() => props.item);

  const modelLabel = computed(() => {
    const key = current.value.modelKey?.trim();
    if (!key) {
      return '';
    }
    return props.resolveModelName?.(key) || key;
  });

  const degradedFromLabel = computed(() => {
    const key = current.value.degradedFrom?.trim();
    if (!key) {
      return '';
    }
    return props.resolveModelName?.(key) || key;
  });

  const degradeTooltip = computed(() => {
    if (!current.value.degradedFrom || !modelLabel.value) {
      return '';
    }
    return `已从 ${degradedFromLabel.value} 降级为 ${modelLabel.value}`;
  });

  const relativeTime = computed(() =>
    formatRelativeTime(current.value.completedAt),
  );
  const fullTime = computed(() => formatFullTime(current.value.completedAt));

  const hasMeta = computed(() =>
    Boolean(modelLabel.value || relativeTime.value),
  );

  const tokenSummary = computed(() =>
    formatTokenSummary(current.value.inputTokens, current.value.outputTokens),
  );
  const durationText = computed(() => formatDuration(current.value.durationMs));
  const hasDetail = computed(
    () =>
      Boolean(modelLabel.value) ||
      tokenSummary.value.available ||
      durationText.value !== '—',
  );

  const parameterRows = computed<ChatMessageParameterRow[]>(() => {
    const labels: Record<string, string> = {
      temperature: '温度',
      topP: 'Top P',
      maxOutputTokens: '最大输出 Token',
      reasoningEffort: '推理强度',
      reasoningOutput: '推理输出',
    };
    return Object.entries(props.effectiveParameters ?? {})
      .filter(([, value]) => value !== null && value !== undefined)
      .map(([key, value]) => ({
        key,
        label: labels[key] ?? key,
        value: String(value),
      }));
  });

  return {
    modelLabel,
    degradedFromLabel,
    degradeTooltip,
    relativeTime,
    fullTime,
    hasMeta,
    tokenSummary,
    durationText,
    hasDetail,
    parameterRows,
  };
}
