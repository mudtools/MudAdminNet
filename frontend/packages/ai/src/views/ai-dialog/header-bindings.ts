import type {
  AiAgentModelParameters,
  AiAgentOption,
  AiChatId,
  AiRuntimeInfo,
} from '@mud/contracts/ai';

import type { ComputedRef } from 'vue';

import type { AiDialogChat } from './composable-types';
import type { useAiDialogRuntime } from './composables/use-ai-dialog-runtime';
import type { AiDialogProps } from './dialog-props';

import { computed } from 'vue';

export interface ChatHeaderBindings {
  activeModelKey: string;
  agentModelKey: null | string;
  agentOptions: AiAgentOption[];
  canManageModels: boolean;
  compact: boolean;
  config?: AiRuntimeInfo;
  debugSampling: boolean;
  degradedFrom: string;
  effectiveParameters?: AiAgentModelParameters | null;
  historyEnabled: boolean;
  messageCount: number;
  modelLocked: boolean;
  modelOptions: { disabled?: boolean; label: string; value: string }[];
  quotaHint: string;
  quotaLimited: boolean;
  scopeName: string;
  selectedAgentId: AiChatId | null;
  selectedModelKey?: string;
  showAgentSelect: boolean;
  streaming: boolean;
}

/**
 * 头部视图模型：把状态机 / 运行时 / props 映射为 ChatHeader 的 props，
 * 避免壳模板继续堆叠二十余个绑定，同时保持单向数据流不变。
 */
export function createHeaderBindings(input: {
  chat: AiDialogChat;
  props: AiDialogProps;
  quotaLimited: ComputedRef<boolean>;
  runtime: ReturnType<typeof useAiDialogRuntime>;
}): ComputedRef<ChatHeaderBindings> {
  const { chat, props, quotaLimited, runtime } = input;
  return computed(() => ({
    activeModelKey: chat.activeModelKey.value,
    agentModelKey: runtime.agentBoundModelKey.value,
    agentOptions: runtime.agentOptions.value,
    canManageModels: runtime.canManageModels.value,
    compact: props.previewCompact === true,
    config: runtime.config.value,
    debugSampling: props.platform.debugSampling === true,
    degradedFrom: chat.degradedFrom.value,
    effectiveParameters: chat.effectiveParameters.value,
    historyEnabled: props.showSessionSidebar === true,
    messageCount: chat.messages.value.length,
    modelLocked: runtime.modelLocked.value,
    modelOptions: runtime.modelOptions.value,
    quotaHint: runtime.quotaHint.value,
    quotaLimited: quotaLimited.value,
    scopeName: runtime.isScoped.value ? (props.scopeName ?? '') : '',
    selectedAgentId: chat.agentId.value,
    selectedModelKey: runtime.selectedModelKey.value,
    showAgentSelect: !runtime.isScoped.value && props.lockAgent !== true,
    streaming: chat.streaming.value,
  }));
}
