<script setup lang="ts">
import type {
  AiAgentModelParameters,
  AiChatAttachment,
  AiChatCitation,
  SetAiTurnFeedbackRequest,
} from '@mud/contracts/ai';
import type { AiChatBubble } from '@mud/core/ai';

import { computed, defineAsyncComponent, nextTick, ref } from 'vue';

import { Icon } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';
import { resolveCitation } from '@mud/core/ai';

import { createAiBubbleMeta } from './ai-bubble-meta';
import { citationAuditOf } from './ai-citation-audit';
import AiBubbleActions from './AiBubbleActions.vue';
import AiChatSheets from './AiChatSheets.vue';
import AiChatWelcome from './AiChatWelcome.vue';
import { useAiChatPanels } from './use-ai-chat-panels';

const props = defineProps<{
  attachmentUrl: (ossId: string) => string | undefined;
  canSaveDocument: boolean;
  debugSampling?: boolean;
  /** 本轮生效采样参数（仅「参数调试」开启时随最后一轮详情展示） */
  effectiveParameters?: AiAgentModelParameters | null;
  inKnowledgeScope: boolean;
  knowledgeScopeName: string;
  messages: AiChatBubble[];
  /** 该消息反馈请求进行中：禁用赞/踩防重复提交 */
  pendingFor?: (messageId: string) => boolean;
  reasoningOpenFor: (bubble: AiChatBubble) => boolean;
  recommendedQuestions: string[];
  /** modelKey → 展示名；缺省回退 modelKey 原文 */
  resolveModelName?: (modelKey?: null | string) => string;
  streaming: boolean;
  welcomeQuestions: string[];
  welcomeScript: string;
}>();

const emit = defineEmits<{
  clearFeedback: [messageId: string];
  copy: [bubble: AiChatBubble];
  editResend: [messageId: string, content: string];
  feedback: [messageId: string, payload: SetAiTurnFeedbackRequest];
  openCitation: [citation: AiChatCitation];
  previewAttachment: [file: AiChatAttachment];
  quickSend: [question: string];
  regenerate: [];
  saveDocument: [bubble: AiChatBubble];
  toggleReasoning: [bubble: AiChatBubble];
}>();

/** Markdown 渲染器（含 markdown-it）独立成异步 chunk，不占首屏体积 */
const MarkdownContent = defineAsyncComponent(
  async () => (await import('@mud/markdown/vue')).MarkdownContent,
);

const scrollEl = ref<HTMLElement>();

/** 角标点击（index 为 1 基编号 k）：交给上层打开详情 */
function openCitationByIndex(bubble: AiChatBubble, index: number) {
  const citation = resolveCitation(bubble.citations, index);
  if (citation) emit('openCitation', citation);
}

/** 角标可访问名称：编号 + 文件名；文件名缺失时只保留编号 */
function citationLabelFor(bubble: AiChatBubble, index: number) {
  const citation = resolveCitation(bubble.citations, index);
  return citation?.fileName
    ? t('pages.app.ai.citation.label', { file: citation.fileName, index })
    : t('pages.app.ai.citation.labelWithoutFile', { index });
}

/**  ：空片段不生成可点击来源（后端已过滤，这里前端兜底） */
function visibleCitations(citations?: null | readonly AiChatCitation[]) {
  return (citations ?? []).filter((item) => item.snippet.trim().length > 0);
}

/* ---------------- 气泡可见性 ---------------- */

function isLastMessage(bubble: AiChatBubble) {
  return props.messages.at(-1)?.id === bubble.id;
}

function isLastAssistant(bubble: AiChatBubble) {
  return (
    bubble.role === 'assistant' && isLastMessage(bubble) && !props.streaming
  );
}

const lastUserId = computed(
  () => [...props.messages].reverse().find((item) => item.role === 'user')?.id,
);

/** 编辑重发：仅最后一条用户消息可改写（即使后面已有助手回复），流式中不提供 */
function isEditable(bubble: AiChatBubble) {
  return (
    bubble.role === 'user' && bubble.id === lastUserId.value && !props.streaming
  );
}

/** 操作区常驻（移动端无 hover） */
function showUserActions(bubble: AiChatBubble) {
  return bubble.role === 'user' && bubble.id === lastUserId.value;
}

function showAssistantActions(bubble: AiChatBubble) {
  return bubble.role === 'assistant' && !props.streaming && Boolean(bubble.seq);
}

function showStreamingCopy(bubble: AiChatBubble) {
  return props.streaming && isLastMessage(bubble);
}

/* ---------------- 元信息与消息详情 ---------------- */

const {
  detailRowsOf,
  hasDetailOf,
  hasMetaOf,
  modelLabelOf,
  degradeTooltipOf,
  relativeTimeOf,
} = createAiBubbleMeta({
  debugSampling: () => props.debugSampling,
  effectiveParameters: () => props.effectiveParameters,
  messages: () => props.messages,
  resolveModelName: () => props.resolveModelName,
});

/* ---------------- 弹层焦点回归 ---------------- */

/**
 * 各气泡的触发按钮元素（按「气泡 + 角色」区分）：浮层关闭后把焦点还给它。
 * 同一气泡可能同时存在「踩」与「更多」两个触发键，故 key 带角色后缀。
 */
const triggerEls = new Map<string, HTMLElement>();

function registerTrigger(key: string, el: unknown) {
  if (el instanceof HTMLElement) {
    triggerEls.set(key, el);
  }
}

function focusTriggerOf(key: string) {
  void nextTick(() => triggerEls.get(key)?.focus());
}

/* ---------------- 底部弹层与反馈状态机 ---------------- */

const {
  feedbackFor,
  menuFor,
  menuBubble,
  feedbackBubble,
  detailBubble,
  closeSheets,
  openMenu,
  openDetail,
  menuEntriesOf,
  runMenuEntry,
  committedFeedbackOf,
  feedbackDisabledOf,
  onLike,
  draftTags,
  draftComment,
  draftCommentError,
  onDislike,
  toggleTag,
  onDraftCommentInput,
  submitFeedback,
  cancelFeedback,
} = useAiChatPanels(
  {
    canSaveDocument: () => props.canSaveDocument,
    focusTrigger: focusTriggerOf,
    hasDetail: hasDetailOf,
    isLastAssistant,
    messages: () => props.messages,
    pendingFor: () => props.pendingFor,
    streaming: () => props.streaming,
  },
  {
    clearFeedback: (messageId) => emit('clearFeedback', messageId),
    feedback: (messageId, payload) => emit('feedback', messageId, payload),
    regenerate: () => emit('regenerate'),
    saveDocument: (bubble) => emit('saveDocument', bubble),
  },
);

/* ---------------- 编辑重发 ---------------- */

const editingId = ref('');
const editDraft = ref('');

function startEdit(bubble: AiChatBubble) {
  editingId.value = bubble.id;
  editDraft.value = bubble.content;
}

function cancelEdit() {
  editingId.value = '';
  editDraft.value = '';
}

/** 保存并交给上层重发：服务端回滚该轮后按新提问重新生成 */
function saveEdit() {
  const messageId = editingId.value;
  const content = editDraft.value.trim();
  if (!messageId || !content) return;
  editingId.value = '';
  editDraft.value = '';
  emit('editResend', messageId, content);
}

/* ---------------- 滚动 ---------------- */

function isNearBottom() {
  const el = scrollEl.value;
  if (!el) return true;
  return el.scrollHeight - el.scrollTop - el.clientHeight < 80;
}

/** 用户上翻历史时不再强行拉到底，避免阅读中被流式输出打断 */
async function scrollToBottom(force = false) {
  await nextTick();
  const el = scrollEl.value;
  if (el && (force || isNearBottom())) {
    el.scrollTop = el.scrollHeight;
  }
}

defineExpose({ isNearBottom, scrollToBottom });
</script>

<template>
  <div
    ref="scrollEl"
    :aria-live="streaming ? 'off' : 'polite'"
    class="ai-messages"
    role="log"
  >
    <AiChatWelcome
      v-if="messages.length === 0"
      :in-knowledge-scope="inKnowledgeScope"
      :knowledge-scope-name="knowledgeScopeName"
      :welcome-questions="welcomeQuestions"
      :welcome-script="welcomeScript"
      @quick-send="(question: string) => emit('quickSend', question)"
    />

    <div
      v-for="bubble in messages"
      :key="bubble.id"
      class="ai-bubble"
      :class="`ai-bubble--${bubble.role}`"
    >
      <span class="ai-bubble__role">{{
        bubble.role === 'assistant'
          ? t('pages.app.ai.message.roleAssistant')
          : t('pages.app.ai.message.roleMe')
      }}</span>
      <div v-if="bubble.reasoning" class="ai-reasoning">
        <button
          class="ai-reasoning__toggle"
          type="button"
          :aria-expanded="reasoningOpenFor(bubble)"
          @click="emit('toggleReasoning', bubble)"
        >
          <Icon
            :name="reasoningOpenFor(bubble) ? 'arrow-up' : 'arrow-down'"
            size="12"
          />
          {{ t('pages.app.ai.message.reasoning') }}
        </button>
        <div v-if="reasoningOpenFor(bubble)" class="ai-reasoning__text">
          <MarkdownContent
            :content="bubble.reasoning"
            :mermaid="false"
            :streaming="streaming && isLastMessage(bubble) && !bubble.content"
          />
        </div>
      </div>
      <div
        class="ai-bubble__body"
        :class="{ 'ai-bubble__body--user': bubble.role === 'user' }"
      >
        <div
          v-if="bubble.role === 'user' && bubble.attachments?.length"
          class="ai-bubble__attachments"
        >
          <template v-for="file in bubble.attachments" :key="file.ossId">
            <button
              v-if="file.kind === 'image' && attachmentUrl(file.ossId)"
              class="ai-bubble__image"
              type="button"
              @click="emit('previewAttachment', file)"
            >
              <img
                :alt="file.name || t('pages.app.ai.message.imageAttachment')"
                :src="attachmentUrl(file.ossId)"
              />
            </button>
            <span v-else class="ai-bubble__file">
              <Icon name="description" size="12" />
              {{ file.name || t('pages.app.ai.message.attachment') }}
            </span>
          </template>
        </div>
        <template v-if="bubble.role === 'user'">
          <textarea
            v-if="editingId === bubble.id"
            v-model="editDraft"
            class="ai-bubble__edit"
            rows="3"
            :aria-label="t('pages.app.ai.message.editAria')"
          ></textarea>
          <template v-else>{{ bubble.content }}</template>
        </template>
        <MarkdownContent
          v-else
          :citation-label="(index: number) => citationLabelFor(bubble, index)"
          :citations="bubble.citations"
          :content="bubble.content"
          :streaming="streaming && isLastMessage(bubble)"
          @citation-click="
            (index: number) => openCitationByIndex(bubble, index)
          "
        />
        <span
          v-if="
            bubble.role === 'assistant' && !bubble.content && !bubble.stopped
          "
          class="ai-typing"
          >▍</span
        >
      </div>
      <p v-if="bubble.stopped" class="ai-bubble__stopped">
        {{ t('pages.app.ai.message.stopped') }}
      </p>
      <p v-if="bubble.error" class="ai-bubble__error">{{ bubble.error }}</p>

      <!-- 操作区常驻：赞/踩仅助手且有 seq；复制始终可达 -->
      <AiBubbleActions
        v-if="
          showUserActions(bubble) ||
          showAssistantActions(bubble) ||
          showStreamingCopy(bubble)
        "
        :bubble="bubble"
        :editable="isEditable(bubble)"
        :editing="editingId === bubble.id"
        :edit-draft="editDraft"
        :feedback-disabled="feedbackDisabledOf(bubble)"
        :feedback-open="feedbackFor === bubble.id"
        :menu-entries="menuEntriesOf(bubble)"
        :menu-open="menuFor === bubble.id"
        :rating="committedFeedbackOf(bubble)?.rating ?? null"
        :register-trigger="registerTrigger"
        @copy="emit('copy', bubble)"
        @dislike="onDislike(bubble)"
        @edit="startEdit(bubble)"
        @like="onLike(bubble)"
        @cancel-edit="cancelEdit"
        @save-edit="saveEdit"
        @toggle-more="openMenu(bubble)"
        @update:edit-draft="editDraft = $event"
      />

      <!-- 元信息常驻：点击打开消息详情 -->
      <div
        v-if="bubble.role === 'assistant' && hasMetaOf(bubble)"
        class="ai-bubble__meta-row"
      >
        <button
          :ref="(el) => registerTrigger(`${bubble.id}:meta`, el)"
          class="ai-bubble__meta"
          :class="{ 'ai-bubble__meta--link': hasDetailOf(bubble) }"
          :disabled="!hasDetailOf(bubble)"
          type="button"
          @click="openDetail(bubble, `${bubble.id}:meta`)"
        >
          <span v-if="modelLabelOf(bubble)">{{ modelLabelOf(bubble) }}</span>
          <span
            v-if="bubble.degradedFrom"
            class="ai-bubble__meta-warn"
            :title="degradeTooltipOf(bubble)"
          >
            {{ t('pages.app.ai.header.degradedShort') }}
          </span>
          <span v-if="relativeTimeOf(bubble)">
            {{ relativeTimeOf(bubble) }}
          </span>
        </button>
      </div>

      <div
        v-if="visibleCitations(bubble.citations).length"
        class="ai-citations"
      >
        <button
          v-for="citation in visibleCitations(bubble.citations)"
          :key="citation.chunkId"
          class="ai-citation"
          type="button"
          @click="emit('openCitation', citation)"
        >
          {{ t('pages.app.ai.message.citation', { name: citation.fileName }) }}
        </button>
      </div>

      <div
        v-if="citationAuditOf(bubble)"
        class="ai-citation-audit"
        :class="citationAuditOf(bubble)?.warn ? 'is-warn' : ''"
        :title="citationAuditOf(bubble)?.title"
      >
        {{ citationAuditOf(bubble)?.label }}
      </div>
    </div>
  </div>

  <AiChatSheets
    :detail-bubble="detailBubble"
    :detail-rows="detailBubble ? detailRowsOf(detailBubble) : []"
    :detail-tip="detailBubble ? degradeTooltipOf(detailBubble) : ''"
    :draft-comment="draftComment"
    :draft-comment-error="draftCommentError"
    :draft-tags="draftTags"
    :feedback-bubble="feedbackBubble"
    :menu-bubble="menuBubble"
    :menu-entries="menuBubble ? menuEntriesOf(menuBubble) : []"
    @cancel-feedback="cancelFeedback"
    @close-detail="closeSheets"
    @close-menu="closeSheets"
    @comment-input="onDraftCommentInput"
    @select-menu="runMenuEntry"
    @submit-feedback="submitFeedback"
    @toggle-tag="toggleTag"
  />

  <div
    v-if="recommendedQuestions.length && !streaming"
    class="ai-quick ai-quick--bottom"
  >
    <button
      v-for="question in recommendedQuestions"
      :key="question"
      class="ai-quick__item"
      type="button"
      @click="emit('quickSend', question)"
    >
      {{ question }}
    </button>
  </div>
</template>
