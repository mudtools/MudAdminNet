<script setup lang="ts">
import type { AiChatComposerHandle } from './composables/use-ai-chat-ui';
import type { AiMessageAreaHandle } from './composables/use-ai-session-navigation';

import { ref } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { showToast } from '@/adapters/mobile-ui';
import MudPage from '@/components/MudPage.vue';
import {
  useAppEventBus,
  useNetwork,
  useRuntime,
  useSession,
} from '@/utils/inject';
import {
  createAiApi,
  useAiAttachments as createAttachmentStore,
  useAiChat,
  useAiSessions,
  useSentAttachmentUrls,
} from '@mud/core/ai';

import AiChatAttachmentList from './components/AiChatAttachmentList.vue';
import AiChatCitationSheet from './components/AiChatCitationSheet.vue';
import AiChatComposer from './components/AiChatComposer.vue';
import AiChatHeader from './components/AiChatHeader.vue';
import AiChatHistorySheet from './components/AiChatHistorySheet.vue';
import AiChatMessageArea from './components/AiChatMessageArea.vue';
import AiChatModelSheet from './components/AiChatModelSheet.vue';
import AiChatPageState from './components/AiChatPageState.vue';
import AiChatPendingActionCard from './components/AiChatPendingActionCard.vue';
import AiChatSaveDocumentSheet from './components/AiChatSaveDocumentSheet.vue';
import AiChatUsageSheet from './components/AiChatUsageSheet.vue';
import { useAiAttachments } from './composables/use-ai-attachments';
import { useAiChatUi } from './composables/use-ai-chat-ui';
import { useAiDocumentSave } from './composables/use-ai-document-save';
import { useAiPendingActions } from './composables/use-ai-pending-actions';
import { useAiRuntime } from './composables/use-ai-runtime';
import { useAiSessionNavigation } from './composables/use-ai-session-navigation';

import './ai-chat.css';

/** APP「AI 对话」页壳：只装配状态机、组合式函数与子组件，业务逻辑下沉。 */
const API_BASE = import.meta.env.VITE_API_BASE_URL ?? '';

const runtime = useRuntime();
const session = useSession();
const network = useNetwork();
const events = useAppEventBus();
const route = useRoute();
const router = useRouter();
const api = createAiApi(runtime.http);

const chat = useAiChat({
  api,
  streamUrl: `${API_BASE}/ai/chat/stream`,
  getAccessToken: () => runtime.session.accessToken,
  getClientId: () => runtime.clientId,
  onUnauthorized: () => runtime.handleUnauthorized(),
});
const sessions = useAiSessions(api);
const attachmentStore = createAttachmentStore(api.upload);
const sentAttachmentUrls = useSentAttachmentUrls();

// network.online 是普通 getter，靠事件同步成 ref 供界面消费
const online = ref(network.online);
const messageAreaRef = ref<AiMessageAreaHandle>();
const composerRef = ref<AiChatComposerHandle>();

const navigation = useAiSessionNavigation(chat, sessions, route, {
  messageAreaRef,
  network,
});
const runtimeFlow = useAiRuntime(chat, api, {
  invalidateSessionLoad: navigation.invalidateSessionLoad,
  network,
});
const attachmentsFlow = useAiAttachments(
  attachmentStore,
  sentAttachmentUrls,
  api,
  {
    network,
    runtimeConfig: {
      config: runtimeFlow.config,
      maxFiles: runtimeFlow.maxFiles,
      supportsVision: runtimeFlow.supportsVision,
    },
  },
);

/** 离线拦截：会发请求的动作统一先提示，避免「转圈后失败」 */
function ensureOnline() {
  if (network.online) {
    return true;
  }
  showToast({ message: '网络已断开，请恢复连接后重试', type: 'fail' });
  return false;
}

const pendingActions = useAiPendingActions(chat, router, { network });
const documentSave = useAiDocumentSave(api, session, {
  askOpenDocument: pendingActions.askOpenDocument,
  ensureOnline,
  network,
});
const ui = useAiChatUi(
  chat,
  sessions,
  runtimeFlow,
  attachmentsFlow,
  pendingActions,
  documentSave,
  navigation,
  {
    composerRef,
    ensureOnline,
    events,
    messageAreaRef,
    network,
    online,
    router,
    session,
  },
);

// 顶层解构给模板用：Vue 只自动解包顶层 ref，嵌套在普通对象里的 ref 需要 .value
const {
  activeModelLabel,
  agents,
  attachmentEnabled,
  canSwitchModel,
  configError,
  configLoading,
  currentAgent,
  currentModel,
  degradedVisible,
  dismissDegraded,
  enabled,
  modelOptions,
  quotaHint,
  usage,
  usagePercent,
  usageRemainPercent,
  usageTone,
} = runtimeFlow;
const {
  historyEmptyDescription,
  historyOpen,
  inKnowledgeScope,
  knowledgeScopeName,
  knowledgeScopeTitle,
  openHistory,
  sessionScopeLabel,
  visibleSessions,
} = navigation;
const {
  ACCEPT_TYPES,
  attachmentItems,
  attachmentLabel,
  attachmentUrl,
  handleFilesPicked,
  previewAttachment,
  remove: removeAttachment,
  retry: retryAttachment,
  uploading,
} = attachmentsFlow;
const {
  error: sessionsError,
  hasMore: sessionsHasMore,
  loading: sessionsLoading,
  refresh: refreshSessions,
  sessions: sessionList,
} = sessions;
const { messages, streaming, recommendedQuestions } = chat;
const {
  activeCitation,
  canReadKnowledge,
  canSaveDocument,
  canSend,
  citationOpen,
  copyText,
  draft,
  handleEnter,
  handleNewSession,
  handleQuickSend,
  handleRegenerate,
  handleRemoveSession,
  handleConfirmSelectSession,
  isReasoningOpen,
  modelOpen,
  openCitation,
  openCitationSource,
  openSaveDocument,
  openUsage,
  pendingAction,
  pendingConfirmLabel,
  pendingRows,
  saveBusy,
  saveFormat,
  saveOpen,
  saveTables,
  saveTitle,
  selectAgent,
  selectModel,
  stop,
  submitSaveDocument,
  toggleReasoning,
  usageOpen,
  confirmPending,
  cancelPending,
  copyCitationSnippet,
  handleSend,
} = ui;
</script>

<template>
  <MudPage back class="ai-page" title="AI 对话">
    <AiChatPageState
      :disabled="!enabled"
      :error="configError"
      :loading="configLoading"
      :offline="!online"
      @retry="runtimeFlow.loadConfig"
    >
      <AiChatHeader
        :active-agent-id="chat.agentId.value"
        :active-model-label="activeModelLabel"
        :agent-name="currentAgent?.name ?? ''"
        :agents="agents"
        :can-switch-model="canSwitchModel"
        :current-model-name="currentModel?.displayName ?? ''"
        :degraded-visible="degradedVisible"
        :has-usage="!!usage"
        :in-knowledge-scope="inKnowledgeScope"
        :scope-title="knowledgeScopeTitle"
        :usage-percent="usagePercent"
        :usage-tone="usageTone"
        @dismiss-degraded="dismissDegraded"
        @history="openHistory"
        @new-session="handleNewSession"
        @open-models="modelOpen = true"
        @open-usage="openUsage"
        @select-agent="selectAgent"
      />
      <AiChatMessageArea
        ref="messageAreaRef"
        :attachment-url="attachmentUrl"
        :can-save-document="canSaveDocument"
        :in-knowledge-scope="inKnowledgeScope"
        :knowledge-scope-name="knowledgeScopeName"
        :messages="messages"
        :recommended-questions="recommendedQuestions"
        :reasoning-open-for="isReasoningOpen"
        :streaming="streaming"
        :welcome-questions="currentAgent?.basic?.openQuestions ?? []"
        :welcome-script="currentAgent?.basic?.openScript ?? ''"
        @copy="copyText"
        @open-citation="openCitation"
        @preview-attachment="previewAttachment"
        @quick-send="handleQuickSend"
        @regenerate="handleRegenerate"
        @save-document="openSaveDocument"
        @toggle-reasoning="toggleReasoning"
      />
      <p v-if="!online" class="ai-notice ai-notice--warning">
        当前处于离线状态，恢复网络后可继续对话。
      </p>
      <p v-if="chat.notice.value" class="ai-notice">{{ chat.notice.value }}</p>
      <p v-if="chat.error.value" class="ai-notice ai-notice--error">
        {{ chat.error.value }}
      </p>
      <AiChatPendingActionCard
        v-if="pendingAction"
        :action="pendingAction"
        :busy="chat.pendingActionBusy.value"
        :confirm-label="pendingConfirmLabel(pendingAction)"
        :rows="pendingRows(pendingAction)"
        @cancel="cancelPending"
        @confirm="confirmPending"
      />
      <AiChatAttachmentList
        :items="attachmentItems"
        :label-of="attachmentLabel"
        @remove="removeAttachment"
        @retry="retryAttachment"
      />
      <p v-if="quotaHint" class="ai-quota">{{ quotaHint }}</p>
      <AiChatComposer
        ref="composerRef"
        v-model="draft"
        :accept-types="ACCEPT_TYPES"
        :attachment-enabled="attachmentEnabled"
        :can-send="canSend"
        :streaming="streaming"
        :uploading="uploading"
        @enter="handleEnter"
        @picked="handleFilesPicked"
        @send="handleSend"
        @stop="stop"
      />
      <AiChatHistorySheet
        v-model="historyOpen"
        :empty-description="historyEmptyDescription"
        :error="sessionsError"
        :has-more="sessionsHasMore"
        :loading="sessionsLoading"
        :scope-label="sessionScopeLabel"
        :sessions="sessionList"
        :visible-sessions="visibleSessions"
        @load-more="sessions.loadMore"
        @remove="handleRemoveSession"
        @retry="refreshSessions"
        @select="handleConfirmSelectSession"
      />
      <AiChatModelSheet
        v-model="modelOpen"
        :active-model-key="chat.modelKey.value"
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
    </AiChatPageState>
  </MudPage>
</template>
