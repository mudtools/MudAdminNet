<script setup lang="ts">
import type { AiDialogMessageList } from './ai-dialog/composable-types';
import type { AiDialogProps } from './ai-dialog/dialog-props';
import type { AiViewContext } from './provider';

import { computed, onBeforeUnmount, onMounted, provide, ref } from 'vue';

import { useAiAttachments, useAiChat, useAiSessions } from '@mud/core/ai';
import { Alert, Button, Spin } from 'antdv-next';

import AgentPicker from './agent-picker.vue';
import { useAiDialogActions } from './ai-dialog/composables/use-ai-dialog-actions';
import { useAiDialogAttachments } from './ai-dialog/composables/use-ai-dialog-attachments';
import { useAiDialogRuntime } from './ai-dialog/composables/use-ai-dialog-runtime';
import { useAiDialogSave } from './ai-dialog/composables/use-ai-dialog-save';
import { useAiDialogSessions } from './ai-dialog/composables/use-ai-dialog-sessions';
import { useAiDialogFeedbackStatus } from './ai-dialog/composables/use-ai-dialog-status';
import { createModelNameResolver } from './ai-dialog/model-name';
import { createAiDialogSessionControls } from './ai-dialog/session-controls';
import { createSessionSidebarBindings } from './ai-dialog/sidebar-bindings';
import { createAiViewContext } from './ai-dialog/view-context';
import AiDialogOverlays from './components/ai-dialog-overlays.vue';
import ChatComposer from './components/chat-composer.vue';
import ChatContextUsage from './components/chat-context-usage.vue';
import ChatHeader from './components/chat-header.vue';
import ChatMessageList from './components/chat-message-list.vue';
import ChatReadiness from './components/chat-readiness.vue';
import ChatStatusBar from './components/chat-status-bar.vue';
import PendingActionCard from './components/pending-action-card.vue';
import SessionSidebar from './components/session-sidebar.vue';
import { AI_VIEW_CONTEXT } from './provider';
import { isQuotaLimited } from './quota';

const props = withDefaults(defineProps<AiDialogProps>(), {
  embedded: false,
  enableAgentPicker: true,
  initialAgentId: null,
  knowledgeBaseId: null,
  initialPrompt: null,
  scopeName: '',
  showSessionSidebar: true,
  previewAgentVersionId: null,
  previewCompact: false,
  lockAgent: false,
  previewAgentBasic: null,
});

// 壳是唯一装配点：状态机只创建一次，五个组合式函数共享同一份实例
const chat = useAiChat({
  api: props.platform.api,
  streamUrl: props.platform.streamUrl,
  getAccessToken: props.platform.getAccessToken,
  getClientId: props.platform.getClientId,
  getPreviewAgentVersionId: () => props.previewAgentVersionId ?? null,
  onStreamChunk: (chunk) => props.platform.onStreamChunk?.(chunk),
  onUnauthorized: props.platform.onUnauthorized,
});
const sessionsState = useAiSessions(props.platform.api);
const attachmentsState = useAiAttachments(props.platform.api.upload);
const messageListRef = ref<AiDialogMessageList | undefined>(undefined);

const sessionControls = createAiDialogSessionControls();
const actions = useAiDialogActions(chat, props, sessionControls);
const runtime = useAiDialogRuntime(chat, props, props.platform, {
  confirmPlatform: actions.confirmPlatform,
  sessionControls,
});
const attachments = useAiDialogAttachments(attachmentsState, chat, props, {
  attachmentEnabled: runtime.attachmentEnabled,
  config: runtime.config,
  currentModelSupportsVision: runtime.currentModelSupportsVision,
  draft: runtime.draft,
  messageListRef,
  refreshQuota: runtime.refreshQuota,
  refreshSessionsIfVisible: sessionControls.refreshSessionsIfVisible,
});
const sessionsApi = useAiDialogSessions(chat, sessionsState, props, {
  messageListRef,
  picking: runtime.picking,
  quickSend: attachments.handleQuickSend,
});
// sessions 就绪后回填会话侧回调（事件与 onMounted 均晚于这一步）
sessionControls.invalidateSessionLoad = sessionsApi.invalidateSessionLoad;
sessionControls.refreshSessions = sessionsApi.refreshSessions;
sessionControls.refreshSessionsIfVisible = sessionsApi.refreshSessionsIfVisible;
const save = useAiDialogSave(props.platform, chat.messages);

provide<AiViewContext>(
  AI_VIEW_CONTEXT,
  createAiViewContext(props, actions.confirmPlatform),
);

const {
  agentBoundModelKey,
  agentOptions,
  attachmentEnabled,
  basicChatFallback,
  canManageAgents,
  canManageModels,
  canUpload,
  config,
  configError,
  configLoading,
  draft,
  enabled,
  goAgentConfig,
  goModelConfig,
  handleAgentChange,
  handleModelChange,
  handleRestoreModel,
  loadConfig,
  modelLocked,
  modelOptions,
  picking,
  quota,
  quotaHint,
  selectedAgentBasic,
  selectedModelKey,
} = runtime;

/** 今日额度告警：有限维度剩余不足 10% 才橙色；否则（含双不限）中性常驻 */
const quotaLimited = computed(() => isQuotaLimited(quota.value));

const {
  compactions,
  handleAgentPicked,
  historyOpen,
  isScoped,
  openHistoryDrawer,
} = sessionsApi;

const {
  attachmentUrl,
  attachmentsUploading,
  consentOpen,
  consentSaving,
  handleConsentCancel,
  handleConsentConfirm,
  handleFilesPicked,
  handleQuickSend,
  handleRetryAttachment,
  handleRevokeConsent,
  handleSend,
  pendingAttachments,
  removeAttachment,
} = attachments;

const {
  activeCitation,
  citationOpen,
  handleCancelPendingAction,
  handleClear,
  handleConfirmPendingAction,
  handleEditResend,
  handleOpenCitation,
  handleRegenerate,
} = actions;

const {
  canSaveDocument,
  handleConfirmSaveDocument,
  handleSaveAsDocument,
  saveDialogBusy,
  saveDialogMarkdown,
  saveDialogOpen,
  saveDialogTitle,
} = save;

const {
  activeModelKey,
  agentId,
  clearError,
  clearNotice,
  contextUsage,
  degradedFrom,
  effectiveParameters,
  error,
  messages,
  notice,
  pendingAction,
  pendingActionBusy,
  phases,
  pushActive,
  chatRunActive,
  recommendedQuestions,
  sessionId,
  setSamplingOverride,
  stop,
  streaming,
} = chat;

const sessionSidebarBindings = createSessionSidebarBindings(chat, sessionsApi);

/** 回答反馈与状态条装配：乐观更新 + 失败回滚，提示并入顶部状态条。 */
const {
  clearFeedback,
  closeStatusError,
  closeStatusNotice,
  isPending,
  setFeedback,
  statusError,
  statusNotice,
} = useAiDialogFeedbackStatus({
  api: props.platform.api,
  chatError: error,
  chatNotice: notice,
  clearChatError: clearError,
  clearChatNotice: clearNotice,
  messages,
  sessionId,
});

const modelNameOf = createModelNameResolver(() => config.value?.models);

onMounted(() => runtime.loadConfig(sessionsApi.restoreActiveSession));

// 离开页面立即中止在途流，避免后台继续消费 token（纯本地断流，不等服务端收口）
onBeforeUnmount(chat.abort);
</script>

<template>
  <div
    class="flex h-full min-h-0 flex-col"
    :class="[embedded ? 'gap-2' : 'gap-3']"
  >
    <ChatHeader
      v-if="enabled"
      :active-model-key="activeModelKey"
      :compact="previewCompact"
      :agent-model-key="agentBoundModelKey"
      :agent-options="agentOptions"
      :can-manage-models="canManageModels"
      :config="config"
      :debug-sampling="platform.debugSampling === true"
      :degraded-from="degradedFrom"
      :effective-parameters="effectiveParameters"
      :history-enabled="showSessionSidebar"
      :message-count="messages.length"
      :model-locked="modelLocked"
      :model-options="modelOptions"
      :quota-hint="quotaHint"
      :quota-limited="quotaLimited"
      :scope-name="isScoped ? scopeName : ''"
      :selected-agent-id="agentId"
      :selected-model-key="selectedModelKey"
      :show-agent-select="!isScoped && !lockAgent"
      :streaming="streaming"
      @clear="handleClear"
      @open-history="openHistoryDrawer"
      @restore-model="handleRestoreModel"
      @revoke-consent="handleRevokeConsent"
      @sampling-apply="setSamplingOverride"
      @switch-agent="handleAgentChange"
      @switch-model="handleModelChange"
    />

    <Spin
      :spinning="configLoading"
      :styles="{ container: { height: '100%' } }"
      class="min-h-0 flex-1"
      size="large"
    >
      <div v-if="configError" class="py-10">
        <Alert :message="configError" show-icon type="error">
          <template #action>
            <Button size="small" @click="loadConfig()">重试</Button>
          </template>
        </Alert>
      </div>
      <ChatReadiness
        v-else-if="
          !enabled ||
          (agentOptions.length === 0 && !isScoped && !basicChatFallback)
        "
        :can-manage-agents="canManageAgents"
        :can-manage-models="canManageModels"
        :can-open-agent-config="Boolean(platform.openAgentConfig)"
        :can-open-model-config="Boolean(platform.openModelConfig)"
        :reason="enabled ? 'no-agent' : 'no-model'"
        @open-agent-config="goAgentConfig"
        @open-model-config="goModelConfig"
        @refresh="loadConfig()"
        @use-basic-chat="basicChatFallback = true"
      />
      <AgentPicker
        v-else-if="picking && !isScoped"
        :agents="agentOptions"
        :can-manage-agents="canManageAgents"
        :selected-agent-id="agentId"
        @pick="handleAgentPicked"
      />

      <div v-else class="flex h-full min-h-0 flex-col gap-3 lg:flex-row">
        <div
          v-if="showSessionSidebar"
          class="hidden min-h-0 shrink-0 lg:flex lg:w-[240px]"
        >
          <SessionSidebar v-bind="sessionSidebarBindings" />
        </div>

        <div class="flex min-h-0 min-w-0 flex-1 flex-col gap-3">
          <ChatStatusBar
            :error="statusError"
            :notice="statusNotice"
            :phases="phases"
            :streaming="streaming"
            @close-error="closeStatusError"
            @close-notice="closeStatusNotice"
          />
          <ChatMessageList
            ref="messageListRef"
            :attachment-url="attachmentUrl"
            :background-img="
              previewAgentBasic?.backgroundImg ??
              selectedAgentBasic?.backgroundImg
            "
            :can-manage-models="canManageModels"
            :commands="
              previewAgentBasic?.commands ?? selectedAgentBasic?.commands
            "
            :can-save-document="canSaveDocument"
            :compactions="compactions"
            :debug-sampling="platform.debugSampling === true"
            :effective-parameters="effectiveParameters"
            :is-pending="isPending"
            :messages="messages"
            :open-questions="
              previewAgentBasic?.openQuestions ??
              selectedAgentBasic?.openQuestions
            "
            :open-script="
              previewAgentBasic?.openScript ?? selectedAgentBasic?.openScript
            "
            :preview-compact="previewCompact"
            :recommended-questions="recommendedQuestions"
            :resolve-model-name="modelNameOf"
            :streaming="streaming"
            :tools="config?.tools ?? []"
            @clear-feedback="(id) => void clearFeedback(id)"
            @configure="goModelConfig"
            @edit-resend="handleEditResend"
            @feedback="(id, payload) => void setFeedback(id, payload)"
            @open-citation="handleOpenCitation"
            @regenerate="handleRegenerate"
            @save-as-document="handleSaveAsDocument"
            @send-text="handleQuickSend"
          />
          <PendingActionCard
            v-if="pendingAction"
            :action="pendingAction"
            :loading="pendingActionBusy"
            @cancel="handleCancelPendingAction"
            @confirm="handleConfirmPendingAction"
          />
          <ChatComposer
            v-model="draft"
            :attachment-enabled="attachmentEnabled"
            :attachments="pendingAttachments"
            :can-upload="canUpload"
            :appendable="chatRunActive"
            :preemptable="pushActive"
            :preview-compact="previewCompact"
            :streaming="streaming"
            :uploading="attachmentsUploading"
            @files="handleFilesPicked"
            @remove-attachment="removeAttachment"
            @retry-attachment="handleRetryAttachment"
            @send="handleSend"
            @append="handleSend"
            @stop="stop"
          >
            <template #usage>
              <ChatContextUsage
                v-if="contextUsage && sessionId"
                :usage="contextUsage"
              />
            </template>
          </ChatComposer>
        </div>
      </div>
    </Spin>

    <AiDialogOverlays
      :active-citation="activeCitation"
      :citation-open="citationOpen"
      :consent-open="consentOpen"
      :consent-saving="consentSaving"
      :history-open="historyOpen"
      :save-dialog-busy="saveDialogBusy"
      :save-dialog-markdown="saveDialogMarkdown"
      :save-dialog-open="saveDialogOpen"
      :save-dialog-title="saveDialogTitle"
      :session-sidebar-bindings="sessionSidebarBindings"
      @cancel-consent="handleConsentCancel"
      @cancel-save="saveDialogOpen = false"
      @close-history="historyOpen = false"
      @confirm-consent="handleConsentConfirm"
      @confirm-save="handleConfirmSaveDocument"
      @update:citation-open="citationOpen = $event"
    />
  </div>
</template>
