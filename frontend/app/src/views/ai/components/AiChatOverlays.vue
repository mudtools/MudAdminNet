<script setup lang="ts">
import type { AiChatCitation } from '@mud/contracts/ai';
import type { useAiChat, useAiSessions } from '@mud/core/ai';

import type { useAiChatUi } from '../composables/use-ai-chat-ui';
import type { useAiRuntime } from '../composables/use-ai-runtime';
import type { useAiSessionNavigation } from '../composables/use-ai-session-navigation';

import AiChatAgentSheet from './AiChatAgentSheet.vue';
import AiChatCitationSheet from './AiChatCitationSheet.vue';
import AiChatHistorySheet from './AiChatHistorySheet.vue';
import AiChatModelSheet from './AiChatModelSheet.vue';
import AiChatSaveDocumentSheet from './AiChatSaveDocumentSheet.vue';
import AiChatUsageSheet from './AiChatUsageSheet.vue';

/**
 * AI 对话页弹层集合壳：只负责六个受控弹层的开合与字段装配，
 * 状态与行为仍归页面层的各组合式函数，避免页面壳继续膨胀。
 */
type ChatFlow = ReturnType<typeof useAiChat>;
type SessionsFlow = ReturnType<typeof useAiSessions>;
type RuntimeFlow = ReturnType<typeof useAiRuntime>;
type NavigationFlow = ReturnType<typeof useAiSessionNavigation>;
type UiFlow = ReturnType<typeof useAiChatUi>;

const props = defineProps<{
  chat: ChatFlow;
  /** 读取引用原文二进制；无权限时缺省，引用详情隐藏打开原文入口 */
  loadCitationBlob?: (citation: AiChatCitation) => Promise<Blob>;
  navigation: NavigationFlow;
  runtime: RuntimeFlow;
  sessions: SessionsFlow;
  ui: UiFlow;
}>();

const agentOpen = defineModel<boolean>('agentOpen', { required: true });
const citationOpen = defineModel<boolean>('citationOpen', { required: true });
const historyOpen = defineModel<boolean>('historyOpen', { required: true });
const modelOpen = defineModel<boolean>('modelOpen', { required: true });
const saveOpen = defineModel<boolean>('saveOpen', { required: true });
const usageOpen = defineModel<boolean>('usageOpen', { required: true });

const { historyEmptyDescription, sessionScopeLabel, visibleSessions } =
  props.navigation;
const {
  error: sessionsError,
  hasMore: sessionsHasMore,
  loading: sessionsLoading,
  loadMore: loadMoreSessions,
  refresh: refreshSessions,
  sessions: sessionList,
} = props.sessions;
const {
  agents,
  effectiveModelKey,
  modelOptions,
  usage,
  usagePercent,
  usageRemainPercent,
} = props.runtime;
const {
  activeCitation,
  canReadKnowledge,
  copyCitationSnippet,
  handleConfirmSelectSession,
  handleRemoveSession,
  openCitationSource,
  saveBusy,
  saveFormat,
  saveTables,
  saveTitle,
  selectModel,
  submitSaveDocument,
} = props.ui;

/** 选择智能体后关闭弹层：切换成功或点回当前智能体；取消确认时保持弹层 */
async function handleSelectAgent(
  agentId: Parameters<UiFlow['selectAgent']>[0],
) {
  await props.ui.selectAgent(agentId);
  if (String(agentId) === String(props.chat.agentId.value)) {
    agentOpen.value = false;
  }
}
</script>

<template>
  <AiChatHistorySheet
    v-model="historyOpen"
    :empty-description="historyEmptyDescription"
    :error="sessionsError"
    :has-more="sessionsHasMore"
    :loading="sessionsLoading"
    :scope-label="sessionScopeLabel"
    :sessions="sessionList"
    :visible-sessions="visibleSessions"
    @load-more="loadMoreSessions"
    @remove="handleRemoveSession"
    @retry="refreshSessions"
    @select="handleConfirmSelectSession"
  />
  <AiChatAgentSheet
    v-model="agentOpen"
    :active-agent-id="chat.agentId.value"
    :agents="agents"
    @select="handleSelectAgent"
  />
  <AiChatModelSheet
    v-model="modelOpen"
    :active-model-key="effectiveModelKey"
    :models="modelOptions"
    @select="selectModel"
  />
  <AiChatUsageSheet
    v-model="usageOpen"
    :percent="usagePercent"
    :remain-percent="usageRemainPercent"
    :usage="usage"
  />
  <AiChatCitationSheet
    v-model="citationOpen"
    :can-read-knowledge="canReadKnowledge"
    :citation="activeCitation"
    :load-blob="loadCitationBlob"
    @copy="copyCitationSnippet"
    @open-source="openCitationSource(activeCitation!)"
  />
  <AiChatSaveDocumentSheet
    v-model="saveOpen"
    :busy="saveBusy"
    :format="saveFormat"
    :table-count="saveTables.length"
    :title="saveTitle"
    @submit="submitSaveDocument"
    @update:format="saveFormat = $event"
    @update:title="saveTitle = $event"
  />
</template>
