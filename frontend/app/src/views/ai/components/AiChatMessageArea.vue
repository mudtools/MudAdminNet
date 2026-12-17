<script setup lang="ts">
import type { AiChatAttachment, AiChatCitation } from '@mud/contracts/ai';
import type { AiChatBubble } from '@mud/core/ai';

import { computed, defineAsyncComponent, nextTick, ref } from 'vue';

import { Icon } from '@/adapters/mobile-ui';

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

defineEmits<{
  copy: [bubble: AiChatBubble];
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

function isLastMessage(bubble: AiChatBubble) {
  return props.messages.at(-1)?.id === bubble.id;
}

function isLastAssistant(bubble: AiChatBubble) {
  return (
    bubble.role === 'assistant' && isLastMessage(bubble) && !props.streaming
  );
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
        {{ welcomeScript || '你好，有什么可以帮你？' }}
      </p>
      <p v-if="inKnowledgeScope" class="ai-welcome__hint">
        回答会优先引用{{
          knowledgeScopeName ? `「${knowledgeScopeName}」` : '当前知识库'
        }}的内容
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
          思考过程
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
                :alt="file.name || '图片附件'"
                :src="attachmentUrl(file.ossId)"
              />
            </button>
            <span v-else class="ai-bubble__file">
              <Icon name="description" size="12" />
              {{ file.name || '附件' }}
            </span>
          </template>
        </div>
        <template v-if="bubble.role === 'user'">
          {{ bubble.content }}
        </template>
        <MarkdownContent
          v-else
          :content="bubble.content"
          :streaming="streaming && isLastMessage(bubble)"
        />
        <span
          v-if="
            bubble.role === 'assistant' && !bubble.content && !bubble.stopped
          "
          class="ai-typing"
          >▍</span
        >
      </div>
      <p v-if="bubble.stopped" class="ai-bubble__stopped">已停止生成</p>
      <p v-if="bubble.error" class="ai-bubble__error">{{ bubble.error }}</p>
      <div class="ai-bubble__actions">
        <button
          class="ai-bubble__btn"
          :aria-label="bubble.role === 'user' ? '复制提问' : '复制回答'"
          :disabled="!bubble.content"
          type="button"
          @click="$emit('copy', bubble)"
        >
          <Icon name="description" size="14" />
          复制
        </button>
        <button
          v-if="
            bubble.role === 'assistant' && canSaveDocument && bubble.content
          "
          class="ai-bubble__btn"
          aria-label="保存为文档"
          type="button"
          @click="$emit('saveDocument', bubble)"
        >
          <Icon name="notes-o" size="14" />
          存为文档
        </button>
        <button
          v-if="isLastAssistant(bubble)"
          class="ai-bubble__btn"
          aria-label="重新生成回答"
          type="button"
          @click="$emit('regenerate')"
        >
          <Icon name="replay" size="14" />
          重新生成
        </button>
      </div>
      <div v-if="bubble.citations?.length" class="ai-citations">
        <button
          v-for="citation in bubble.citations"
          :key="citation.chunkId"
          class="ai-citation"
          type="button"
          @click="$emit('openCitation', citation)"
        >
          引用：{{ citation.fileName }}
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
