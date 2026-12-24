<script setup lang="ts">
import type { AiChatCitation } from '@mud/contracts/ai';

import type { AiChatComposerHandle } from './composables/use-ai-chat-ui';
import type { AiMessageAreaHandle } from './composables/use-ai-session-navigation';

import { computed, ref, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { showToast } from '@/adapters/mobile-ui';
import MudPage from '@/components/MudPage.vue';
import { $t as t } from '@/locales';
import {
  useAppEventBus,
  useNetwork,
  useRuntime,
  useSession,
} from '@/utils/inject';
import {
  aiKnowledgeContentPath,
  createAiApi,
  useAiAttachments as createAttachmentStore,
  useAiChat,
  useAiFeedback,
  useAiSessions,
  useSentAttachmentUrls,
} from '@mud/core/ai';

import AiChatAttachmentList from './components/AiChatAttachmentList.vue';
import AiChatComposer from './components/AiChatComposer.vue';
import AiChatHeader from './components/AiChatHeader.vue';
import AiChatMessageArea from './components/AiChatMessageArea.vue';
import AiChatNoticeBar from './components/AiChatNoticeBar.vue';
import AiChatOverlays from './components/AiChatOverlays.vue';
import AiChatPageState from './components/AiChatPageState.vue';
import AiChatPendingActionCard from './components/AiChatPendingActionCard.vue';
import AiChatUsageBar from './components/AiChatUsageBar.vue';
import { ensureOnline } from './composables/ensure-online';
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

// 回答反馈（FR-3）：本壳只做装配，落库/乐观更新/失败回滚都在 core 组合式函数内完成
const feedback = useAiFeedback({
  api,
  sessionId: chat.sessionId,
  messages: chat.messages,
});
watch(
  () => feedback.notice.value,
  (notice) => {
    if (notice) showToast(notice.text);
  },
);
watch(
  () => feedback.error.value,
  (message) => {
    if (message) showToast(message);
  },
);

// network.online 是普通 getter，靠事件同步成 ref 供界面消费
const online = ref(network.online);
const messageAreaRef = ref<AiMessageAreaHandle>();
const composerRef = ref<AiChatComposerHandle>();
const agentOpen = ref(false);

const navigation = useAiSessionNavigation(chat, sessions, route, {
  messageAreaRef,
  network,
});
const runtimeFlow = useAiRuntime(chat, api, {
  invalidateSessionLoad: navigation.invalidateSessionLoad,
  network,
});

/** modelKey → 展示名：与 PC 端同一口径，未命中回退原始标识 */
function resolveModelName(modelKey?: null | string): string {
  const key = modelKey?.trim();
  if (!key) return '';
  return (
    runtimeFlow.config.value?.models.find((item) => item.modelKey === key)
      ?.displayName ?? key
  );
}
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

const offlineGuard = () => ensureOnline(network);

/** 读取引用原文二进制：与知识库详情下载共用同一条内容链路，供引用抽屉预览/下载 */
async function loadCitationBlob(citation: AiChatCitation) {
  return runtime.http.get<Blob>(
    aiKnowledgeContentPath(citation.knowledgeId, citation.documentId),
    { isTransformResponse: false, responseType: 'blob' },
  );
}

const pendingActions = useAiPendingActions(chat, router, { network });
const documentSave = useAiDocumentSave(api, session, {
  askOpenDocument: pendingActions.askOpenDocument,
  ensureOnline: offlineGuard,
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
    ensureOnline: offlineGuard,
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
  modelLocked,
  modelOverridden,
  restoreModel,
  quotaHint,
  usage,
  usagePercent,
  usageTone,
} = runtimeFlow;
const {
  historyOpen,
  inKnowledgeScope,
  knowledgeScopeName,
  knowledgeScopeTitle,
  openHistory,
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
const { messages, streaming, recommendedQuestions } = chat;

/** 最近一条阶段提示：仅流式进行中展示，notice / error 优先；可选链兼容无 phase 帧的旧状态源 */
const latestPhase = computed(() => chat.phases?.value?.at(-1) ?? '');
const {
  canReadKnowledge,
  canSaveDocument,
  canSend,
  citationOpen,
  copyText,
  draft,
  handleNewSession,
  handleQuickSend,
  handleRegenerate,
  handleClearConversation,
  handleEditResend,
  isReasoningOpen,
  modelOpen,
  openCitation,
  openSaveDocument,
  openUsage,
  pendingAction,
  pendingConfirmLabel,
  pendingRows,
  saveOpen,
  stop,
  toggleReasoning,
  usageOpen,
  confirmPending,
  cancelPending,
  handleSend,
} = ui;
</script>

<template>
  <MudPage back class="ai-page" :title="t('pages.app.ai.title')">
    <AiChatPageState
      :disabled="!enabled"
      :error="configError"
      :loading="configLoading"
      :offline="!online"
      @retry="runtimeFlow.loadConfig"
    >
      <AiChatHeader
        :active-model-label="activeModelLabel"
        :agent-name="currentAgent?.name ?? ''"
        :agents="agents"
        :can-switch-model="canSwitchModel"
        :current-model-name="currentModel?.displayName ?? ''"
        :can-clear="!streaming && messages.length > 0"
        :degraded-visible="degradedVisible"
        :model-locked="modelLocked"
        :model-overridden="modelOverridden"
        :in-knowledge-scope="inKnowledgeScope"
        :scope-title="knowledgeScopeTitle"
        @clear="handleClearConversation"
        @dismiss-degraded="dismissDegraded"
        @history="openHistory"
        @new-session="handleNewSession"
        @restore-model="restoreModel"
        @open-agents="agentOpen = true"
        @open-models="modelOpen = true"
      />
      <AiChatMessageArea
        ref="messageAreaRef"
        :attachment-url="attachmentUrl"
        :can-save-document="canSaveDocument"
        :in-knowledge-scope="inKnowledgeScope"
        :knowledge-scope-name="knowledgeScopeName"
        :messages="messages"
        :pending-for="feedback.isPending"
        :recommended-questions="recommendedQuestions"
        :resolve-model-name="resolveModelName"
        :reasoning-open-for="isReasoningOpen"
        :streaming="streaming"
        :welcome-questions="currentAgent?.basic?.openQuestions ?? []"
        :welcome-script="currentAgent?.basic?.openScript ?? ''"
        @clear-feedback="(messageId) => void feedback.clearFeedback(messageId)"
        @copy="copyText"
        @edit-resend="handleEditResend"
        @feedback="
          (messageId, payload) => void feedback.setFeedback(messageId, payload)
        "
        @open-citation="openCitation"
        @preview-attachment="previewAttachment"
        @quick-send="handleQuickSend"
        @regenerate="handleRegenerate"
        @save-document="openSaveDocument"
        @toggle-reasoning="toggleReasoning"
      />
      <AiChatNoticeBar
        :error="chat.error.value"
        :notice="chat.notice.value"
        :online="online"
        :phase="latestPhase"
        :streaming="streaming"
      />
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
      <AiChatUsageBar
        :percent="usagePercent"
        :tone="usageTone"
        :visible="!!usage"
        @open="openUsage"
      />
      <p v-if="quotaHint" class="ai-quota">{{ quotaHint }}</p>
      <AiChatComposer
        ref="composerRef"
        v-model="draft"
        :accept-types="ACCEPT_TYPES"
        :attachment-enabled="attachmentEnabled"
        :can-send="canSend"
        :preemptable="chat.pushActive?.value === true"
        :streaming="streaming"
        :uploading="uploading"
        @picked="handleFilesPicked"
        @send="handleSend"
        @stop="stop"
      />
      <AiChatOverlays
        v-model:agent-open="agentOpen"
        v-model:citation-open="citationOpen"
        v-model:history-open="historyOpen"
        v-model:model-open="modelOpen"
        v-model:save-open="saveOpen"
        v-model:usage-open="usageOpen"
        :chat="chat"
        :load-citation-blob="canReadKnowledge ? loadCitationBlob : undefined"
        :navigation="navigation"
        :runtime="runtimeFlow"
        :sessions="sessions"
        :ui="ui"
      />
    </AiChatPageState>
  </MudPage>
</template>
