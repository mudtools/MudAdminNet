<script setup lang="ts">
import type {
  AiChatAttachment,
  AiChatCitation,
  AiRuntimeInfo,
  AiSessionSummaryItem,
} from '@/api/ai/chat/model';

import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue';
import { useRouter } from 'vue-router';

import { getAiConfig, grantAiConsent, revokeAiConsent } from '@/api/ai/chat';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import { RobotOutlined, SettingOutlined } from '@antdv-next/icons';
import { Alert, Button, Empty, message, Spin } from 'antdv-next';

import ChatCitationModal from './components/chat-citation-modal.vue';
import ChatComposer from './components/chat-composer.vue';
import ChatHeader from './components/chat-header.vue';
import ChatMessageList from './components/chat-message-list.vue';
import ConsentDialog from './components/consent-dialog.vue';
import SessionSidebar from './components/session-sidebar.vue';
import ToolStatusTimeline from './components/tool-status-timeline.vue';
import {
  resolveAttachmentKind,
  useAiAttachments,
} from './hooks/use-ai-attachments';
import { useAiChat } from './hooks/use-ai-chat';
import { useAiSessions } from './hooks/use-ai-sessions';

import '@antdv-next/x-markdown/themes/index.css';
import '@antdv-next/x-markdown/themes/light.css';
import '@antdv-next/x-markdown/themes/dark.css';

const config = ref<AiRuntimeInfo>();
const configLoading = ref(true);
const configError = ref('');
const draft = ref('');
const messageListRef = ref<InstanceType<typeof ChatMessageList>>();
const citationOpen = ref(false);
const activeCitation = ref<AiChatCitation | null>(null);

const {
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
  recommendedQuestions,
  send,
  stop,
  clear,
  setModel,
  setAgent,
  setQuestionRecommend,
  switchAgent,
  switchModel,
  regenerate,
  editResend,
  openSession,
  clearNotice,
} = useAiChat();

const {
  sessions,
  loading: sessionsLoading,
  hasMore: sessionsHasMore,
  refresh: refreshSessions,
  loadMore: loadMoreSessions,
  remove: removeSession,
  loadTurns,
} = useAiSessions();

const {
  items: pendingAttachments,
  uploading: attachmentsUploading,
  add: addAttachment,
  remove: removeAttachment,
  clear: clearAttachments,
  toRequestAttachments,
} = useAiAttachments();

const consentOpen = ref(false);
const consentSaving = ref(false);
/** 等用户确认条款后再发送的内容（同意后自动续发） */
const pendingSend = ref<null | {
  attachments: AiChatAttachment[];
  text: string;
}>(null);

const enabled = computed(() => config.value?.enabled === true);
/** 附件入口：总开关 + 管理员附件开关同时打开 */
const attachmentEnabled = computed(
  () => enabled.value && config.value?.attachmentEnabled === true,
);

const router = useRouter();
const { hasAccessByCodes } = useAccess();
const canManageModels = computed(() => hasAccessByCodes(['ai:model:list']));
/** 上传走 /resource/oss/upload：无该权限时禁用入口（服务端仍会二次校验） */
const canUpload = computed(() => hasAccessByCodes(['system:oss:upload']));

const agentOptions = computed(() => config.value?.agents ?? []);
const selectedAgent = computed(() =>
  agentOptions.value.find(
    (item) => String(item.agentId) === String(agentId.value),
  ),
);
const selectedAgentBasic = computed(() => selectedAgent.value?.basic);

watch(
  selectedAgentBasic,
  (basic) => setQuestionRecommend(basic?.questionRecommend),
  { immediate: true },
);

/** 模型下拉：后端按"默认项优先"返回，默认项带（默认）后缀便于识别 */
const modelOptions = computed(() =>
  (config.value?.models ?? []).map((item) => {
    const name = item.isDefault
      ? `${item.displayName}（默认）`
      : item.displayName;
    return {
      label: item.supportsVision ? `${name} · 视觉` : name,
      value: item.modelKey,
    };
  }),
);

/** 选中项：本地已选 > 用户上次选择 > 系统默认 > 列表首个（与后端"无默认时取首个启用项"一致） */
const selectedModelKey = computed(
  () =>
    modelKey.value ||
    config.value?.userDefaultModelKey ||
    config.value?.defaultModelKey ||
    config.value?.models[0]?.modelKey ||
    undefined,
);

/** 当前模型是否支持图片输入（不支持时选图直接拦下，避免上传后才被服务端拒绝） */
const currentModelSupportsVision = computed(
  () =>
    config.value?.models.find(
      (item) => item.modelKey === selectedModelKey.value,
    )?.supportsVision === true,
);

/** 图片附件缩略图：仅本次会话上传过的图片有本地 url，历史图片回退为文件标签 */
function attachmentUrl(ossId: string) {
  return pendingAttachments.value.find((item) => item.ossId === ossId)?.url;
}

function goModelConfig() {
  router.push('/ai/model');
}

function handleOpenCitation(citation: AiChatCitation) {
  activeCitation.value = citation;
  citationOpen.value = true;
}

async function loadConfig() {
  configLoading.value = true;
  configError.value = '';
  try {
    config.value = await getAiConfig();
    if (!modelKey.value) {
      // 初始选中：用户上次选择 > 系统默认 > 首个启用项
      setModel(
        config.value?.userDefaultModelKey ??
          config.value?.defaultModelKey ??
          config.value?.models[0]?.modelKey ??
          '',
      );
    }
    const defaultAgent = config.value?.agents?.find(
      (item) => String(item.agentId) === String(config.value?.defaultAgentId),
    );
    setAgent(defaultAgent?.agentId ?? null);
    if (config.value?.enabled) {
      void refreshSessions();
    }
  } catch (caught) {
    configError.value =
      caught instanceof Error ? caught.message : 'AI 能力信息加载失败';
  } finally {
    configLoading.value = false;
  }
}

/** 打开历史会话：按服务端轮次重建消息，并沿用会话绑定的模型 */
async function handleSelectSession(session: AiSessionSummaryItem) {
  if (streaming.value || session.sessionId === sessionId.value) {
    return;
  }
  try {
    const bubbles = await loadTurns(session.sessionId);
    openSession(session.sessionId, session.modelKey, bubbles, session.agentId);
    await messageListRef.value?.scrollToBottom();
  } catch (caught) {
    error.value = caught instanceof Error ? caught.message : '历史会话加载失败';
  }
}

/** 删除会话；若删的是当前会话，本地上下文一并丢弃 */
async function handleRemoveSession(targetSessionId: string) {
  const removed = await removeSession(targetSessionId);
  if (!removed) {
    return;
  }
  if (sessionId.value === targetSessionId) {
    sessionId.value = '';
    messages.value = [];
    clearNotice();
  }
}

async function handleNewSession() {
  await clear();
  await refreshSessions();
}

function handleAgentChange(value: null | number | string) {
  const next = value ?? null;
  if (
    (agentId.value === null && next === null) ||
    String(agentId.value) === String(next)
  ) {
    return;
  }
  window.modal.confirm({
    title: '切换智能体',
    content:
      '切换智能体后将清空当前显示，下一轮按新发布版本重新开始，是否继续？',
    okText: '切换',
    cancelText: '取消',
    onOk: () => switchAgent(next),
  });
}

/** 切换模型 = 开始新会话（服务端会话与本地消息一起清空） */
function handleModelChange(value: string) {
  if (!value || value === selectedModelKey.value) {
    return;
  }
  window.modal.confirm({
    title: '切换模型',
    content: '切换模型后将开始新会话，当前对话上下文会清空，是否继续？',
    okText: '切换',
    cancelText: '取消',
    onOk: async () => {
      await switchModel(value);
      await refreshSessions();
    },
  });
}

/** 选择文件后逐个上传；图片在非视觉模型下直接拦下 */
async function handleFilesPicked(files: File[]) {
  if (!attachmentEnabled.value) {
    return;
  }
  const maxFiles = config.value?.attachmentMaxFiles ?? 5;
  for (const file of files) {
    if (
      resolveAttachmentKind(file.name) === 'image' &&
      !currentModelSupportsVision.value
    ) {
      message.warning('当前模型不支持图片输入，请切换支持视觉的模型或改传文档');
      continue;
    }
    await addAttachment(file, maxFiles);
  }
}

/** 真正投递一轮：清空草稿与附件 → 发送 → 失败时还原输入 */
async function deliver(text: string, attachments: AiChatAttachment[]) {
  draft.value = '';
  void messageListRef.value?.scrollToBottom();
  const delivered = await send(text, attachments);
  if (!delivered) {
    // 限流 / AI 未启用：首字都没产出，把输入与附件还原，避免用户重选重传
    draft.value = text;
    return;
  }
  clearAttachments();
  void refreshSessions();
  void messageListRef.value?.scrollToBottom();
}

async function handleQuickSend(text: string) {
  if (streaming.value || attachmentsUploading.value || !text.trim()) {
    return;
  }
  draft.value = text;
  await handleSend();
}

async function handleSend() {
  if (streaming.value || attachmentsUploading.value) {
    return;
  }
  const text = draft.value;
  const attachments = toRequestAttachments();
  if (!text.trim() && attachments.length === 0) {
    return;
  }

  // 合规：首次带附件需显式同意"内容会发送给第三方模型"，同意后自动续发
  if (
    attachments.length > 0 &&
    config.value?.attachmentRequireConsent &&
    !config.value.attachmentConsented
  ) {
    pendingSend.value = { text, attachments };
    consentOpen.value = true;
    return;
  }

  await deliver(text, attachments);
}

async function handleConsentConfirm() {
  consentSaving.value = true;
  try {
    await grantAiConsent();
    if (config.value) {
      config.value.attachmentConsented = true;
    }
    consentOpen.value = false;
    const pending = pendingSend.value;
    pendingSend.value = null;
    if (pending) {
      await deliver(pending.text, pending.attachments);
    }
  } catch (caught) {
    message.error(
      caught instanceof Error ? caught.message : '保存同意状态失败',
    );
  } finally {
    consentSaving.value = false;
  }
}

function handleConsentCancel() {
  consentOpen.value = false;
  pendingSend.value = null;
}

async function handleRevokeConsent() {
  try {
    await revokeAiConsent();
    if (config.value) {
      config.value.attachmentConsented = false;
    }
    message.success('已撤回附件使用同意');
  } catch (caught) {
    message.error(caught instanceof Error ? caught.message : '撤回失败');
  }
}

async function handleClear() {
  await clear();
  await refreshSessions();
}

async function handleRegenerate() {
  await regenerate();
  void refreshSessions();
}

async function handleEditResend(id: string, content: string) {
  await editResend(id, content);
  void refreshSessions();
}

onMounted(loadConfig);

// 离开页面必须中止在途流，避免后台继续消费 token 并写入已卸载组件的响应式状态
onBeforeUnmount(stop);
</script>

<template>
  <Page :auto-content-height="true">
    <div class="flex h-full flex-col gap-3">
      <ChatHeader
        v-if="enabled"
        :active-model-key="activeModelKey"
        :agent-options="agentOptions"
        :config="config"
        :degraded-from="degradedFrom"
        :message-count="messages.length"
        :model-options="modelOptions"
        :selected-agent-id="agentId"
        :selected-model-key="selectedModelKey"
        :streaming="streaming"
        @clear="handleClear"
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
              <Button size="small" @click="loadConfig">重试</Button>
            </template>
          </Alert>
        </div>

        <div
          v-else-if="!enabled"
          class="flex h-full items-center justify-center py-16"
        >
          <Empty description="AI 助手暂未就绪">
            <template #image>
              <RobotOutlined class="text-muted-foreground text-6xl" />
            </template>
            <div
              class="text-muted-foreground mt-2 max-w-[560px] text-sm leading-6"
            >
              <div>当前没有可用的 AI 模型。</div>
              <div>请联系管理员在「AI 模型配置」中添加并启用模型，</div>
              <div>启用后刷新本页即可使用。</div>
            </div>
            <Button
              v-if="canManageModels"
              class="mt-3"
              type="primary"
              @click="goModelConfig"
            >
              <template #icon><SettingOutlined /></template>
              前往 AI 模型配置
            </Button>
          </Empty>
        </div>

        <div v-else class="flex h-full min-h-0 flex-col gap-3 md:flex-row">
          <SessionSidebar
            :active-session-id="sessionId"
            :has-more="sessionsHasMore"
            :loading="sessionsLoading"
            :sessions="sessions"
            @load-more="loadMoreSessions"
            @new="handleNewSession"
            @remove="handleRemoveSession"
            @select="handleSelectSession"
          />

          <div class="flex min-h-0 min-w-0 flex-1 flex-col gap-3">
            <Alert
              v-if="notice"
              closable
              show-icon
              type="info"
              :message="notice"
              @close="clearNotice"
            />
            <ToolStatusTimeline :phases="phases" :streaming="streaming" />
            <ChatMessageList
              ref="messageListRef"
              :attachment-url="attachmentUrl"
              :background-img="selectedAgentBasic?.backgroundImg"
              :can-manage-models="canManageModels"
              :commands="selectedAgentBasic?.commands"
              :messages="messages"
              :open-questions="selectedAgentBasic?.openQuestions"
              :open-script="selectedAgentBasic?.openScript"
              :recommended-questions="recommendedQuestions"
              :streaming="streaming"
              :tools="config?.tools ?? []"
              @configure="goModelConfig"
              @edit-resend="handleEditResend"
              @open-citation="handleOpenCitation"
              @regenerate="handleRegenerate"
              @send-text="handleQuickSend"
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
              @send="handleSend"
              @stop="stop"
            />
          </div>
        </div>
      </Spin>

      <ConsentDialog
        :loading="consentSaving"
        :open="consentOpen"
        @cancel="handleConsentCancel"
        @confirm="handleConsentConfirm"
      />
      <ChatCitationModal
        v-model:open="citationOpen"
        :citation="activeCitation"
      />
    </div>
  </Page>
</template>
