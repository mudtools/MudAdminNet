<script setup lang="ts">
import type { AiDialogMessageList } from './ai-dialog/composable-types';
import type { AiDialogProps } from './ai-dialog/dialog-props';
import type { AiViewContext } from './provider';

import { onBeforeUnmount, onMounted, provide, ref } from 'vue';

import { useAiAttachments, useAiChat, useAiSessions } from '@mud/core/ai';
import { Alert, Button, Drawer, Spin } from 'antdv-next';

import AgentPicker from './agent-picker.vue';
import { useAiDialogActions } from './ai-dialog/composables/use-ai-dialog-actions';
import { useAiDialogAttachments } from './ai-dialog/composables/use-ai-dialog-attachments';
import { useAiDialogRuntime } from './ai-dialog/composables/use-ai-dialog-runtime';
import { useAiDialogSave } from './ai-dialog/composables/use-ai-dialog-save';
import { useAiDialogSessions } from './ai-dialog/composables/use-ai-dialog-sessions';
import { createAiDialogSessionControls } from './ai-dialog/session-controls';
import { createSessionSidebarBindings } from './ai-dialog/sidebar-bindings';
import { createAiViewContext } from './ai-dialog/view-context';
import ChatCitationModal from './components/chat-citation-modal.vue';
import ChatComposer from './components/chat-composer.vue';
import ChatHeader from './components/chat-header.vue';
import ChatMessageList from './components/chat-message-list.vue';
import ChatReadiness from './components/chat-readiness.vue';
import ChatStatusBar from './components/chat-status-bar.vue';
import ConsentDialog from './components/consent-dialog.vue';
import DocumentSaveDialog from './components/document-save-dialog.vue';
import SamplingOverridePopover from './components/sampling-override-popover.vue';
import SessionSidebar from './components/session-sidebar.vue';
import ToolActionCard from './components/tool-action-card.vue';
import { AI_VIEW_CONTEXT } from './provider';

const props = withDefaults(defineProps<AiDialogProps>(), {
  embedded: false,
  enableAgentPicker: true,
  initialAgentId: null,
  knowledgeBaseId: null,
  initialPrompt: null,
  scopeName: '',
  showSessionSidebar: true,
  previewAgentVersionId: null,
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
  quotaHint,
  selectedAgentBasic,
  selectedModelKey,
} = runtime;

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
  recommendedQuestions,
  sessionId,
  setSamplingOverride,
  stop,
  streaming,
} = chat;

const sessionSidebarBindings = createSessionSidebarBindings(chat, sessionsApi);

onMounted(() => runtime.loadConfig(sessionsApi.restoreActiveSession));

// 离开页面必须中止在途流，避免后台继续消费 token 并写入已卸载组件的响应式状态
onBeforeUnmount(chat.stop);
</script>

<template>
  <div
    class="flex h-full min-h-0 flex-col"
    :class="[embedded ? 'gap-2' : 'gap-3']"
  >
    <ChatHeader
      v-if="enabled"
      :active-model-key="activeModelKey"
      :agent-model-key="agentBoundModelKey"
      :agent-options="agentOptions"
      :can-manage-models="canManageModels"
      :config="config"
      :degraded-from="degradedFrom"
      :history-enabled="showSessionSidebar"
      :message-count="messages.length"
      :model-locked="modelLocked"
      :model-options="modelOptions"
      :scope-name="isScoped ? scopeName : ''"
      :selected-agent-id="agentId"
      :selected-model-key="selectedModelKey"
      :show-agent-select="!isScoped && !lockAgent"
      :streaming="streaming"
      @clear="handleClear"
      @open-history="openHistoryDrawer"
      @restore-model="handleRestoreModel"
      @revoke-consent="handleRevokeConsent"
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
            :error="error"
            :notice="notice"
            :phases="phases"
            :streaming="streaming"
            @close-error="clearError"
            @close-notice="clearNotice"
          />
          <div
            v-if="quotaHint"
            class="text-muted-foreground flex shrink-0 items-center justify-end gap-1 text-xs"
          >
            {{ quotaHint }}
          </div>
          <div
            v-if="platform.debugSampling"
            class="flex shrink-0 items-center justify-end gap-2 text-xs"
          >
            <SamplingOverridePopover
              :disabled="streaming"
              :effective-parameters="effectiveParameters"
              @apply="setSamplingOverride"
            />
          </div>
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
            :messages="messages"
            :open-questions="
              previewAgentBasic?.openQuestions ??
              selectedAgentBasic?.openQuestions
            "
            :open-script="
              previewAgentBasic?.openScript ?? selectedAgentBasic?.openScript
            "
            :recommended-questions="recommendedQuestions"
            :streaming="streaming"
            :tools="config?.tools ?? []"
            @configure="goModelConfig"
            @edit-resend="handleEditResend"
            @open-citation="handleOpenCitation"
            @regenerate="handleRegenerate"
            @save-as-document="handleSaveAsDocument"
            @send-text="handleQuickSend"
          />
          <ToolActionCard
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
            :streaming="streaming"
            :uploading="attachmentsUploading"
            @files="handleFilesPicked"
            @remove-attachment="removeAttachment"
            @retry-attachment="handleRetryAttachment"
            @send="handleSend"
            @stop="stop"
          >
            <template #usage>
              <span
                v-if="contextUsage && sessionId"
                class="flex shrink-0 items-center gap-1"
              >
                <span
                  >上下文 {{ Math.round(contextUsage.percent * 100) }}%</span
                >
                <span
                  class="bg-muted inline-block h-1 w-16 overflow-hidden rounded"
                >
                  <span
                    class="block h-full rounded"
                    :class="
                      contextUsage.percent >= 1
                        ? 'bg-destructive'
                        : 'bg-primary'
                    "
                    :style="{
                      width: `${Math.min(100, Math.round(contextUsage.percent * 100))}%`,
                    }"
                  />
                </span>
                <span v-if="contextUsage.compacted">已压缩</span>
              </span>
            </template>
          </ChatComposer>
        </div>
      </div>
    </Spin>

    <Drawer
      :open="historyOpen"
      placement="left"
      size="min(280px, 80vw)"
      title="历史会话"
      @close="historyOpen = false"
    >
      <SessionSidebar v-bind="sessionSidebarBindings" />
    </Drawer>

    <ConsentDialog
      :loading="consentSaving"
      :open="consentOpen"
      @cancel="handleConsentCancel"
      @confirm="handleConsentConfirm"
    />
    <DocumentSaveDialog
      :default-title="saveDialogTitle"
      :loading="saveDialogBusy"
      :markdown="saveDialogMarkdown"
      :open="saveDialogOpen"
      @cancel="saveDialogOpen = false"
      @confirm="handleConfirmSaveDocument"
    />
    <ChatCitationModal v-model:open="citationOpen" :citation="activeCitation" />
  </div>
</template>
