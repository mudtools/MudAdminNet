<script setup lang="ts">
import type {
  AiChatCitation,
  AiRuntimeInfo,
  AiSessionSummaryItem,
} from '@mud/contracts/ai';
import type { AiChatBubble } from '@mud/core/ai';

import { computed, nextTick, onBeforeUnmount, onMounted, ref } from 'vue';

import {
  Button,
  Dialog,
  Empty,
  Field,
  Icon,
  Popup,
  showToast,
} from '@/adapters/mobile-ui';
import PageHeader from '@/components/PageHeader.vue';
import { useRuntime } from '@/utils/inject';
import {
  createAiApi,
  useAiAttachments,
  useAiChat,
  useAiSessions,
} from '@mud/core/ai';
import { formatDate } from '@mud/foundation';

/**
 * APP「AI 对话」页（docs/ai-dialog-multiclient-enhancement-plan.md §4.6 M4）。
 *
 * 与 PC 端共用 `@mud/core/ai` 的状态机（会话隔离、SSE 流式、限流/未启用降级、上下文重置），
 * 只换视图层：APP 不复用 `@mud/ai`（antdv），也不做 Markdown 渲染——纯文本气泡足够移动场景，
 * 且省掉 prismjs/x-markdown 体积。
 * 附件走 `/ai/attachment` 与 PC 同一上传通道（含"发送给第三方模型"的首次同意），
 * 选择入口用原生 file input：移动浏览器会直接唤起相机/相册，避免再引一个上传组件。
 */
const API_BASE = import.meta.env.VITE_API_BASE_URL ?? '';

const runtime = useRuntime();
const api = createAiApi(runtime.http);

const chat = useAiChat({
  api,
  streamUrl: `${API_BASE}/ai/chat/stream`,
  getAccessToken: () => runtime.session.accessToken,
  getClientId: () => runtime.clientId,
  onUnauthorized: () => runtime.handleUnauthorized(),
});

const sessions = useAiSessions(api);
const attachments = useAiAttachments(api.upload);
// 顶层解构给模板用：Vue 只自动解包顶层 ref，嵌套在普通对象里的 ref 需要 .value
const sessionList = sessions.sessions;
const sessionsHasMore = sessions.hasMore;
const attachmentItems = attachments.items;

/** 允许选择的附件类型（服务端仍按扩展名/大小二次校验） */
const ACCEPT_TYPES =
  'image/png,image/jpeg,image/webp,image/gif,.txt,.md,.csv,.json,.log,.docx,.xlsx,.pdf';

const config = ref<AiRuntimeInfo>();
const configLoading = ref(true);
const configError = ref('');
const draft = ref('');
const scrollRef = ref<HTMLElement>();
const fileInputRef = ref<HTMLInputElement>();
const historyOpen = ref(false);

const enabled = computed(() => config.value?.enabled === true);
const agents = computed(() => config.value?.agents ?? []);
const currentAgent = computed(() =>
  agents.value.find(
    (item) => String(item.agentId) === String(chat.agentId.value),
  ),
);
/** 当前模型是否支持图片：不支持时选图直接拦下，避免上传后才被服务端拒绝 */
const supportsVision = computed(
  () =>
    config.value?.models.find((item) => item.modelKey === chat.modelKey.value)
      ?.supportsVision === true,
);
const attachmentEnabled = computed(
  () => enabled.value && config.value?.attachmentEnabled === true,
);
const maxFiles = computed(() => config.value?.attachmentMaxFiles ?? 5);
const canSend = computed(
  () =>
    enabled.value &&
    !chat.streaming.value &&
    !attachments.uploading.value &&
    (draft.value.trim().length > 0 || attachments.ready.value.length > 0),
);

async function scrollToBottom() {
  await nextTick();
  const el = scrollRef.value;
  if (el) {
    el.scrollTop = el.scrollHeight;
  }
}

async function loadConfig() {
  configLoading.value = true;
  configError.value = '';
  try {
    config.value = await api.config();
    if (!chat.modelKey.value) {
      chat.setModel(
        config.value.userDefaultModelKey ??
          config.value.defaultModelKey ??
          config.value.models[0]?.modelKey ??
          '',
      );
    }
    const defaultAgent = agents.value.find(
      (item) => String(item.agentId) === String(config.value?.defaultAgentId),
    );
    if (!chat.agentId.value) {
      chat.setAgent(defaultAgent?.agentId ?? null);
    }
  } catch (error) {
    configError.value =
      error instanceof Error ? error.message : 'AI 能力信息加载失败';
  } finally {
    configLoading.value = false;
  }
}

/** 切换智能体会清空当前上下文，必须二次确认（与 PC 端同一语义） */
async function selectAgent(agentId: number | string) {
  if (String(agentId) === String(chat.agentId.value)) {
    return;
  }
  try {
    await Dialog.confirm({
      message: '切换智能体后将清空当前对话，是否继续？',
      title: '切换智能体',
    });
  } catch {
    return;
  }
  await chat.switchAgent(agentId);
  await scrollToBottom();
}

/**
 * 首次带附件发送前的合规同意（ADR-12）：同意状态写服务端并与 PC/业务端共用，
 * 任一端确认后其它端不再重复询问。
 */
async function ensureAttachmentConsent(): Promise<boolean> {
  if (
    !config.value?.attachmentRequireConsent ||
    config.value.attachmentConsented
  ) {
    return true;
  }
  try {
    await Dialog.confirm({
      confirmButtonText: '同意并继续',
      message:
        '你选择的附件内容会随本轮提问发送给第三方模型服务商，用于生成回答。\n请勿上传包含密钥、身份证号、客户隐私等敏感信息的文件。',
      title: '发送附件前请确认',
    });
  } catch {
    return false;
  }
  try {
    await api.grantConsent();
    if (config.value) {
      config.value.attachmentConsented = true;
    }
    return true;
  } catch (error) {
    showToast(error instanceof Error ? error.message : '同意状态保存失败');
    return false;
  }
}

async function handleSend() {
  if (chat.streaming.value || attachments.uploading.value) {
    return;
  }
  const text = draft.value.trim();
  const files = attachments.toRequestAttachments();
  if (!text && files.length === 0) {
    return;
  }
  if (files.length > 0 && !(await ensureAttachmentConsent())) {
    return;
  }
  draft.value = '';
  await scrollToBottom();
  const delivered = await chat.send(text, files);
  if (!delivered) {
    // 首字未产出（限流/未启用）：还原输入与附件，避免用户重选重传
    draft.value = text;
    await scrollToBottom();
    return;
  }
  attachments.clear();
  void sessions.refresh();
  await scrollToBottom();
}

async function handleQuickSend(text: string) {
  if (chat.streaming.value) {
    return;
  }
  draft.value = text;
  await handleSend();
}

/** 原生文件选择：移动浏览器直接唤起相机/相册，避免再引一套上传组件 */
function pickFile() {
  fileInputRef.value?.click();
}

async function handleFileChange(event: Event) {
  const input = event.target as HTMLInputElement;
  const picked = [...(input.files ?? [])];
  // 清空 value：否则连续选择同一文件不触发 change
  input.value = '';
  for (const file of picked) {
    if (file.type.startsWith('image/') && !supportsVision.value) {
      showToast('当前模型不支持图片输入，请改传文档');
      continue;
    }
    const added = await attachments.add(file, maxFiles.value);
    if (!added) {
      const failed = attachments.items.value.at(-1);
      showToast(failed?.error ?? '附件未添加');
    }
  }
}

async function handleNewSession() {
  historyOpen.value = false;
  await chat.clear();
  draft.value = '';
  attachments.clear();
  await sessions.refresh();
  await scrollToBottom();
}

async function openHistory() {
  historyOpen.value = true;
  await sessions.refresh();
}

async function handleSelectSession(session: AiSessionSummaryItem) {
  if (chat.streaming.value) {
    showToast('请先停止当前生成');
    return;
  }
  try {
    const bubbles = await sessions.loadTurns(session.sessionId);
    chat.openSession(
      session.sessionId,
      session.modelKey,
      bubbles,
      session.agentId,
    );
    historyOpen.value = false;
    await scrollToBottom();
  } catch (error) {
    showToast(error instanceof Error ? error.message : '历史会话加载失败');
  }
}

async function handleRemoveSession(session: AiSessionSummaryItem) {
  try {
    await Dialog.confirm({
      message: `确认删除「${session.title || '新会话'}」？删除后不可恢复。`,
      title: '删除会话',
    });
  } catch {
    return;
  }
  const removed = await sessions.remove(session.sessionId);
  if (!removed) {
    showToast(sessions.error.value || '删除会话失败');
    return;
  }
  if (chat.sessionId.value === session.sessionId) {
    await handleNewSession();
  }
}

/** 打开历史会离开当前对话（本地消息整体替换），已有内容时二次确认避免误点 */
async function confirmSelectSession(session: AiSessionSummaryItem) {
  if (
    chat.messages.value.length > 0 &&
    chat.sessionId.value !== session.sessionId
  ) {
    try {
      await Dialog.confirm({
        message: '打开历史会话会离开当前对话，是否继续？',
        title: '切换会话',
      });
    } catch {
      return;
    }
  }
  await handleSelectSession(session);
}

function copyText(bubble: AiChatBubble) {
  void navigator.clipboard
    ?.writeText(bubble.content)
    .then(() => showToast('已复制'))
    .catch(() => showToast('复制失败'));
}

/**
 * 引用速读（§4.6.4）：底部弹层展示片段与来源。
 * 移动端降级为「在线预览 + 复制片段」，不提供原文下载按钮。
 */
const citationOpen = ref(false);
const activeCitation = ref<AiChatCitation | null>(null);

function openCitation(citation: AiChatCitation) {
  activeCitation.value = citation;
  citationOpen.value = true;
}

function copyCitationSnippet() {
  const citation = activeCitation.value;
  if (!citation) {
    return;
  }
  void navigator.clipboard
    ?.writeText(citation.snippet)
    .then(() => showToast('已复制片段'))
    .catch(() => showToast('复制失败'));
}

onMounted(async () => {
  await loadConfig();
  if (enabled.value) {
    void sessions.refresh();
  }
  await scrollToBottom();
});

// 离开页面中止在途流，避免后台继续消耗 token
onBeforeUnmount(chat.stop);
</script>

<template>
  <div class="ai-page">
    <PageHeader back title="AI 对话" />

    <div v-if="configLoading" class="ai-state">
      <Icon name="loading" />
      <span>正在加载…</span>
    </div>

    <div v-else-if="configError" class="ai-state">
      <span>{{ configError }}</span>
      <Button size="small" type="primary" @click="loadConfig">重试</Button>
    </div>

    <div v-else-if="!enabled" class="ai-state">
      <Empty description="AI 助手暂未就绪" />
      <span class="ai-hint"
        >请联系管理员在「AI 模型配置」中添加并启用模型。</span
      >
    </div>

    <template v-else>
      <div class="ai-toolbar">
        <button class="ai-toolbar__btn" type="button" @click="openHistory">
          <Icon name="bars" size="16" /> 历史
        </button>
        <span class="ai-toolbar__title">{{
          currentAgent?.name || 'AI 对话'
        }}</span>
        <button class="ai-toolbar__btn" type="button" @click="handleNewSession">
          <Icon name="plus" size="16" /> 新会话
        </button>
      </div>

      <div v-if="agents.length > 1" class="ai-agents">
        <button
          v-for="agent in agents"
          :key="String(agent.agentId)"
          class="ai-agent-chip"
          :class="{
            'ai-agent-chip--active':
              String(agent.agentId) === String(chat.agentId.value),
          }"
          type="button"
          @click="selectAgent(agent.agentId)"
        >
          {{ agent.name }}
        </button>
      </div>

      <div ref="scrollRef" class="ai-messages">
        <div v-if="chat.messages.value.length === 0" class="ai-welcome">
          <Icon name="chat-o" size="40" />
          <p class="ai-welcome__title">
            {{ currentAgent?.basic?.openScript || '你好，有什么可以帮你？' }}
          </p>
          <div
            v-if="currentAgent?.basic?.openQuestions?.length"
            class="ai-quick"
          >
            <button
              v-for="question in currentAgent.basic.openQuestions.slice(0, 4)"
              :key="question"
              class="ai-quick__item"
              type="button"
              @click="handleQuickSend(question)"
            >
              {{ question }}
            </button>
          </div>
        </div>

        <div
          v-for="bubble in chat.messages.value"
          :key="bubble.id"
          class="ai-bubble"
          :class="`ai-bubble--${bubble.role}`"
        >
          <div class="ai-bubble__body" @dblclick="copyText(bubble)">
            {{ bubble.content
            }}<span v-if="!bubble.content" class="ai-typing">▍</span>
          </div>
          <div v-if="bubble.citations?.length" class="ai-citations">
            <button
              v-for="citation in bubble.citations"
              :key="citation.chunkId"
              class="ai-citation"
              type="button"
              @click="openCitation(citation)"
            >
              引用：{{ citation.fileName }}
            </button>
          </div>
        </div>
      </div>

      <div v-if="chat.notice.value" class="ai-notice">
        {{ chat.notice.value }}
      </div>
      <div v-if="chat.error.value" class="ai-notice ai-notice--error">
        {{ chat.error.value }}
      </div>

      <div
        v-if="chat.recommendedQuestions.value.length && !chat.streaming.value"
        class="ai-quick ai-quick--bottom"
      >
        <button
          v-for="question in chat.recommendedQuestions.value"
          :key="question"
          class="ai-quick__item"
          type="button"
          @click="handleQuickSend(question)"
        >
          {{ question }}
        </button>
      </div>

      <div v-if="attachmentItems.length" class="ai-attachments">
        <span
          v-for="item in attachmentItems"
          :key="item.uid"
          class="ai-attachment"
          :class="{ 'ai-attachment--error': item.status === 'error' }"
          @click="item.status === 'error' && attachments.retry(item.uid)"
        >
          <Icon
            :name="item.kind === 'image' ? 'photo-o' : 'description'"
            size="13"
          />
          <template v-if="item.status === 'uploading'">
            {{ item.progress > 0 ? `${item.progress}%` : '上传中…' }}
          </template>
          <template v-else-if="item.status === 'error'">
            {{ item.name }}（点击重试）
          </template>
          <template v-else>{{ item.name }}</template>
          <Icon
            class="ai-attachment__del"
            name="cross"
            size="12"
            @click.stop="attachments.remove(item.uid)"
          />
        </span>
      </div>

      <div class="ai-composer">
        <button
          v-if="attachmentEnabled"
          class="ai-composer__icon"
          :disabled="chat.streaming.value || attachments.uploading.value"
          type="button"
          @click="pickFile"
        >
          <Icon name="photograph" size="20" />
        </button>
        <input
          ref="fileInputRef"
          :accept="ACCEPT_TYPES"
          class="ai-file-input"
          multiple
          type="file"
          @change="handleFileChange"
        />
        <Field
          v-model="draft"
          :disabled="chat.streaming.value"
          :rows="1"
          autosize
          class="ai-composer__field"
          maxlength="8000"
          placeholder="输入你的问题…"
          type="textarea"
          @keyup.enter.exact.prevent="handleSend"
        />
        <Button
          v-if="chat.streaming.value"
          class="ai-composer__btn"
          size="small"
          @click="chat.stop"
        >
          停止
        </Button>
        <Button
          v-else
          :disabled="!canSend"
          class="ai-composer__btn"
          size="small"
          type="primary"
          @click="handleSend"
        >
          发送
        </Button>
      </div>

      <Popup
        v-model:show="historyOpen"
        class="ai-history"
        position="left"
        :style="{ height: '100%', width: '82%' }"
      >
        <div class="ai-history__head">
          历史会话
          <Icon
            class="ai-history__close"
            name="cross"
            size="16"
            @click="historyOpen = false"
          />
        </div>
        <div class="ai-history__list">
          <Empty
            v-if="!sessionList.length && !sessions.loading.value"
            description="还没有历史会话"
          />
          <div
            v-for="item in sessionList"
            :key="item.sessionId"
            class="ai-history__item"
            @click="confirmSelectSession(item)"
          >
            <div class="ai-history__body">
              <div class="ai-history__title">{{ item.title || '新会话' }}</div>
              <div class="ai-history__meta">
                {{ formatDate(item.lastMessageAt, 'MM-DD HH:mm') }} ·
                {{ item.turnCount }} 轮
              </div>
            </div>
            <Icon
              class="ai-history__del"
              name="delete-o"
              size="16"
              @click.stop="handleRemoveSession(item)"
            />
          </div>
          <div v-if="sessions.loading.value" class="ai-history__loading">
            <Icon name="loading" size="14" /> 加载中…
          </div>
          <Button
            v-if="sessionsHasMore"
            size="small"
            @click="sessions.loadMore()"
          >
            加载更多
          </Button>
        </div>
      </Popup>

      <Popup
        v-model:show="citationOpen"
        class="ai-citation-popup"
        position="bottom"
        round
        :style="{ maxHeight: '70%' }"
      >
        <div v-if="activeCitation" class="ai-citation-detail">
          <div class="ai-citation-detail__head">
            引用片段
            <Icon
              class="ai-citation-detail__close"
              name="cross"
              size="16"
              @click="citationOpen = false"
            />
          </div>
          <div class="ai-citation-detail__meta">
            {{ activeCitation.knowledgeName }} · {{ activeCitation.fileName }} ·
            第 {{ activeCitation.chunkNo }} 段
          </div>
          <div class="ai-citation-detail__snippet">
            {{ activeCitation.snippet }}
          </div>
          <div class="ai-citation-detail__actions">
            <Button size="small" type="primary" @click="copyCitationSnippet">
              复制片段
            </Button>
          </div>
        </div>
      </Popup>
    </template>
  </div>
</template>

<style scoped>
.ai-page {
  display: flex;
  flex-direction: column;
  height: 100%;
  background: var(--van-background-2, var(--mud-color-background));
}

.ai-state {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: 10px;
  align-items: center;
  justify-content: center;
  padding: 24px;
  color: var(--van-text-color-2, #969799);
}

.ai-hint {
  font-size: 12px;
}

.ai-toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 6px 12px 0;
}

.ai-toolbar__btn {
  display: flex;
  gap: 3px;
  align-items: center;
  padding: 4px 8px;
  font-size: 12px;
  color: var(--van-text-color-2, #969799);
  background: transparent;
  border: none;
}

.ai-toolbar__title {
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: 13px;
  font-weight: 500;
  white-space: nowrap;
}

.ai-agents {
  display: flex;
  gap: 8px;
  padding: 8px 12px 0;
  overflow-x: auto;
}

.ai-agent-chip {
  flex: 0 0 auto;
  padding: 4px 12px;
  font-size: 13px;
  color: var(--van-text-color-2, #646566);
  background: var(--mud-color-surface);
  border: 1px solid var(--van-border-color, #ebedf0);
  border-radius: 999px;
}

.ai-agent-chip--active {
  color: var(--van-primary-color, #1989fa);
  border-color: var(--van-primary-color, #1989fa);
}

.ai-messages {
  flex: 1;
  padding: 12px;
  overflow-y: auto;
}

.ai-welcome {
  display: flex;
  flex-direction: column;
  gap: 10px;
  align-items: center;
  padding: 32px 12px;
  color: var(--van-text-color-2, #969799);
  text-align: center;
}

.ai-welcome__title {
  margin: 0;
  font-size: 14px;
  line-height: 1.6;
}

.ai-bubble {
  display: flex;
  flex-direction: column;
  margin-bottom: 12px;
}

.ai-bubble--user {
  align-items: flex-end;
}

.ai-bubble__body {
  max-width: 85%;
  padding: 10px 12px;
  font-size: 14px;
  line-height: 1.6;
  word-break: break-all;
  white-space: pre-wrap;
  background: var(--mud-color-surface);
  border-radius: 12px;
}

.ai-bubble--user .ai-bubble__body {
  color: var(--mud-color-surface);
  background: var(--van-primary-color, #1989fa);
}

.ai-typing {
  opacity: 0.5;
}

.ai-citations {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  margin-top: 4px;
}

.ai-citation {
  padding: 2px 8px;
  font-size: 11px;
  color: var(--van-text-color-2, #969799);
  background: rgb(25 137 250 / 8%);
  border: none;
  border-radius: 4px;
}

.ai-citation-detail {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 16px;
}

.ai-citation-detail__head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  font-size: 14px;
  font-weight: 500;
}

.ai-citation-detail__close {
  color: var(--van-text-color-2, #969799);
}

.ai-citation-detail__meta {
  font-size: 12px;
  color: var(--van-text-color-2, #969799);
}

.ai-citation-detail__snippet {
  max-height: 40vh;
  overflow-y: auto;
  font-size: 13px;
  line-height: 1.6;
  white-space: pre-wrap;
}

.ai-citation-detail__actions {
  display: flex;
  justify-content: flex-end;
}

.ai-notice {
  padding: 8px 10px;
  margin: 0 12px 8px;
  font-size: 12px;
  color: var(--van-text-color-2, #969799);
  background: var(--mud-color-surface);
  border-radius: 8px;
}

.ai-notice--error {
  color: var(--van-danger-color, #ee0a24);
}

.ai-quick {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  justify-content: center;
  margin-top: 4px;
}

.ai-quick--bottom {
  justify-content: flex-start;
  padding: 0 12px 8px;
}

.ai-quick__item {
  padding: 6px 10px;
  font-size: 12px;
  color: var(--van-primary-color, #1989fa);
  background: var(--mud-color-surface);
  border: 1px solid rgb(25 137 250 / 24%);
  border-radius: 8px;
}

.ai-attachments {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  padding: 0 12px 8px;
}

.ai-attachment {
  display: flex;
  gap: 4px;
  align-items: center;
  max-width: 60%;
  padding: 4px 8px;
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: 12px;
  color: var(--van-text-color-2, #646566);
  white-space: nowrap;
  background: var(--mud-color-surface);
  border-radius: 6px;
}

.ai-attachment--error {
  color: var(--van-danger-color, #ee0a24);
}

.ai-attachment__del {
  flex: 0 0 auto;
  opacity: 0.6;
}

.ai-file-input {
  display: none;
}

.ai-composer {
  display: flex;
  gap: 8px;
  align-items: flex-end;
  padding: 8px 12px calc(8px + env(safe-area-inset-bottom));
  background: var(--mud-color-surface);
}

.ai-composer__icon {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 32px;
  height: 32px;
  margin-bottom: 4px;
  color: var(--van-text-color-2, #969799);
  background: var(--van-background-2, var(--mud-color-background));
  border: none;
  border-radius: 50%;
}

.ai-history {
  display: flex;
  flex-direction: column;
  background: var(--mud-color-surface);
}

.ai-history__head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 14px 14px 10px;
  font-size: 15px;
  font-weight: 500;
  border-bottom: 1px solid var(--van-border-color, #ebedf0);
}

.ai-history__close {
  color: var(--van-text-color-3, #c8c9cc);
}

.ai-history__list {
  flex: 1;
  padding: 8px 14px calc(14px + env(safe-area-inset-bottom));
  overflow-y: auto;
}

.ai-history__item {
  display: flex;
  gap: 8px;
  align-items: center;
  padding: 10px 0;
  border-bottom: 1px solid var(--van-border-color, #ebedf0);
}

.ai-history__body {
  flex: 1;
  min-width: 0;
}

.ai-history__title {
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: 14px;
  white-space: nowrap;
}

.ai-history__meta {
  margin-top: 2px;
  font-size: 11px;
  color: var(--van-text-color-3, #c8c9cc);
}

.ai-history__del {
  flex: 0 0 auto;
  color: var(--van-text-color-3, #c8c9cc);
}

.ai-history__loading {
  display: flex;
  gap: 4px;
  align-items: center;
  justify-content: center;
  padding: 10px 0;
  font-size: 12px;
  color: var(--van-text-color-3, #c8c9cc);
}

.ai-composer__field {
  flex: 1;
  padding: 6px 10px;
  background: var(--van-background-2, var(--mud-color-background));
  border-radius: 10px;
}

.ai-composer__btn {
  flex: 0 0 auto;
  margin-bottom: 4px;
}
</style>
