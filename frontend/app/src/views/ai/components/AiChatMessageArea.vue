<script setup lang="ts">
import type { AiChatAttachment, AiChatCitation } from '@mud/contracts/ai';
import type { AiChatBubble } from '@mud/core/ai';

import { computed, defineAsyncComponent, nextTick, ref } from 'vue';

import { Icon } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';
import { resolveCitation } from '@mud/core/ai';

const props = defineProps<{
  attachmentUrl: (ossId: string) => string | undefined;
  canSaveDocument: boolean;
  inKnowledgeScope: boolean;
  knowledgeScopeName: string;
  messages: AiChatBubble[];
  reasoningOpenFor: (bubble: AiChatBubble) => boolean;
  recommendedQuestions: string[];
  streaming: boolean;
  welcomeQuestions: string[];
  welcomeScript: string;
}>();

const emit = defineEmits<{
  copy: [bubble: AiChatBubble];
  editResend: [messageId: string, content: string];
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

/** 角标可访问名称（FR-9.1）：编号 + 文件名；文件名缺失时只保留编号 */
function citationLabelFor(bubble: AiChatBubble, index: number) {
  const citation = resolveCitation(bubble.citations, index);
  return citation?.fileName
    ? t('pages.app.ai.citation.label', {
        file: citation.fileName,
        index,
      })
    : t('pages.app.ai.citation.labelWithoutFile', { index });
}

/** FR-8.4：空片段不生成可点击来源（后端已过滤，这里前端兜底） */
function visibleCitations(citations?: null | readonly AiChatCitation[]) {
  return (citations ?? []).filter((item) => item.snippet.trim().length > 0);
}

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

/** 操作条：最后一条消息常显；最后一条用户消息也要常显（保证编辑入口可达） */
function showActions(bubble: AiChatBubble) {
  return isLastMessage(bubble) || bubble.id === lastUserId.value;
}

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

const hasWelcomeQuestions = computed(() => props.welcomeQuestions.length > 0);
</script>

<template>
  <div
    ref="scrollEl"
    :aria-live="streaming ? 'off' : 'polite'"
    class="ai-messages"
    role="log"
  >
    <div v-if="messages.length === 0" class="ai-welcome">
      <Icon name="chat-o" size="40" />
      <p class="ai-welcome__title">
        {{ welcomeScript || t('pages.app.ai.message.welcomeFallback') }}
      </p>
      <p v-if="inKnowledgeScope" class="ai-welcome__hint">
        {{
          t('pages.app.ai.message.knowledgeScopeHint', {
            scope: knowledgeScopeName
              ? t('pages.app.ai.message.knowledgeScopeName', {
                  name: knowledgeScopeName,
                })
              : t('pages.app.ai.message.currentKnowledge'),
          })
        }}
      </p>
      <div v-if="hasWelcomeQuestions" class="ai-quick">
        <button
          v-for="question in welcomeQuestions.slice(0, 4)"
          :key="question"
          class="ai-quick__item"
          type="button"
          @click="$emit('quickSend', question)"
        >
          {{ question }}
        </button>
      </div>
    </div>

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
          @click="$emit('toggleReasoning', bubble)"
        >
          <Icon
            :name="reasoningOpenFor(bubble) ? 'arrow-up' : 'arrow-down'"
            size="12"
          />
          {{ t('pages.app.ai.message.reasoning') }}
        </button>
        <p v-if="reasoningOpenFor(bubble)" class="ai-reasoning__text">
          {{ bubble.reasoning }}
        </p>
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
              @click="$emit('previewAttachment', file)"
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
      <div v-if="showActions(bubble)" class="ai-bubble__actions">
        <button
          class="ai-bubble__btn"
          :aria-label="
            bubble.role === 'user'
              ? t('pages.app.ai.message.copyQuestionAria')
              : t('pages.app.ai.message.copyAnswerAria')
          "
          :disabled="!bubble.content"
          type="button"
          @click="$emit('copy', bubble)"
        >
          <Icon name="description" size="14" />
          {{ t('pages.app.ai.message.copy') }}
        </button>
        <button
          v-if="bubble.role === 'user' && isEditable(bubble)"
          class="ai-bubble__btn"
          type="button"
          :aria-label="t('pages.app.ai.message.editAria')"
          @click="startEdit(bubble)"
        >
          <Icon name="edit" size="14" />
          {{ t('pages.app.ai.message.edit') }}
        </button>
        <button
          v-if="
            bubble.role === 'assistant' && canSaveDocument && bubble.content
          "
          class="ai-bubble__btn"
          :aria-label="t('pages.app.ai.message.saveAsDocumentAria')"
          type="button"
          @click="$emit('saveDocument', bubble)"
        >
          <Icon name="notes-o" size="14" />
          {{ t('pages.app.ai.message.saveAsDocument') }}
        </button>
        <button
          v-if="isLastAssistant(bubble)"
          class="ai-bubble__btn"
          :aria-label="t('pages.app.ai.message.regenerateAria')"
          type="button"
          @click="$emit('regenerate')"
        >
          <Icon name="replay" size="14" />
          {{ t('pages.app.ai.message.regenerate') }}
        </button>
        <template v-if="editingId === bubble.id">
          <button
            class="ai-bubble__btn ai-bubble__btn--primary"
            type="button"
            @click="saveEdit"
          >
            {{ t('pages.app.ai.message.editSave') }}
          </button>
          <button class="ai-bubble__btn" type="button" @click="cancelEdit">
            {{ t('pages.app.ai.message.editCancel') }}
          </button>
        </template>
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
          @click="$emit('openCitation', citation)"
        >
          {{ t('pages.app.ai.message.citation', { name: citation.fileName }) }}
        </button>
      </div>
    </div>
  </div>

  <div
    v-if="recommendedQuestions.length && !streaming"
    class="ai-quick ai-quick--bottom"
  >
    <button
      v-for="question in recommendedQuestions"
      :key="question"
      class="ai-quick__item"
      type="button"
      @click="$emit('quickSend', question)"
    >
      {{ question }}
    </button>
  </div>
</template>
