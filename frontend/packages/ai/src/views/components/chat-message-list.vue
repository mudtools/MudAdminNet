<script setup lang="ts">
import type { AiChatBubble } from '@mud/core/ai';

import { computed, nextTick, ref, watch } from 'vue';

import {
  MessageOutlined,
  SettingOutlined,
  VerticalAlignBottomOutlined,
} from '@antdv-next/icons';
import { Button, Empty, Tag } from 'antdv-next';

import ChatMessageItem from './chat-message-item.vue';

const props = defineProps<{
  attachmentUrl?: (ossId: string) => string | undefined;
  backgroundImg?: null | string;
  canManageModels: boolean;
  /** 是否显示「保存为文档」（document:document:upload） */
  canSaveDocument?: boolean;
  commands?: null | string[];
  messages: AiChatBubble[];
  openQuestions?: null | string[];
  openScript?: null | string;
  recommendedQuestions?: string[];
  streaming: boolean;
  tools: string[];
}>();

const emit = defineEmits<{
  configure: [];
  editResend: [id: string, content: string];
  openCitation: [citation: NonNullable<AiChatBubble['citations']>[number]];
  regenerate: [];
  saveAsDocument: [id: string];
  sendText: [text: string];
}>();

const scrollRef = ref<HTMLElement>();
/** 用户上滚后暂停自动跟随，回到底部附近再恢复 */
const autoFollow = ref(true);
/** 上滚到一定距离后出现「回到最新」 */
const showBackToLatest = ref(false);

const lastUserId = computed(
  () => [...props.messages].reverse().find((item) => item.role === 'user')?.id,
);

/** 服务端只支持回滚最后一轮，因此仅最后一条助手消息可以重新生成 */
const lastAssistantId = computed(
  () =>
    [...props.messages].reverse().find((item) => item.role === 'assistant')?.id,
);

const questions = computed(() => [
  ...new Set(
    (props.openQuestions ?? [])
      .map((item) => item.trim())
      .filter((item) => item.length > 0),
  ),
]);

const commands = computed(() => [
  ...new Set(
    (props.commands ?? [])
      .map((item) => item.trim())
      .filter((item) => item.length > 0),
  ),
]);

const backgroundStyle = computed(() => {
  const value = props.backgroundImg?.trim();
  if (!value) {
    return undefined;
  }
  try {
    const url = new URL(value, window.location.origin);
    if (url.protocol !== 'http:' && url.protocol !== 'https:') {
      return undefined;
    }
    return {
      backgroundImage: `linear-gradient(rgba(255, 255, 255, 0.88), rgba(255, 255, 255, 0.88)), url("${url.href}")`,
      backgroundPosition: 'center',
      backgroundSize: 'cover',
    };
  } catch {
    return undefined;
  }
});

async function scrollToBottom() {
  autoFollow.value = true;
  await nextTick();
  const el = scrollRef.value;
  if (el) {
    el.scrollTop = el.scrollHeight;
  }
}

function handleScroll() {
  const el = scrollRef.value;
  if (!el) {
    return;
  }
  const distance = el.scrollHeight - el.scrollTop - el.clientHeight;
  autoFollow.value = distance < 40;
  showBackToLatest.value = distance >= 240;
}

watch(
  () => props.messages.length,
  () => {
    if (autoFollow.value) {
      void scrollToBottom();
    }
  },
);

// 流式增量：仅在跟随中才滚到底，避免抢走用户的上滚阅读
watch(
  () => props.messages.at(-1)?.content,
  () => {
    if (autoFollow.value) {
      void scrollToBottom();
    }
  },
  { flush: 'post' },
);

defineExpose({ scrollToBottom });
</script>

<template>
  <div class="relative min-h-0 flex-1">
    <div
      ref="scrollRef"
      :aria-live="streaming ? 'off' : 'polite'"
      aria-relevant="additions text"
      class="bg-card h-full min-h-0 overflow-y-auto rounded-lg p-4"
      role="log"
      :style="backgroundStyle"
      @scroll.passive="handleScroll"
    >
      <div v-if="messages.length === 0" class="py-16">
        <Empty>
          <template #image>
            <MessageOutlined class="text-muted-foreground text-6xl" />
          </template>
          <div
            class="text-muted-foreground mx-auto mt-3 max-w-[640px] text-sm leading-6 whitespace-pre-wrap"
          >
            {{ openScript?.trim() || '开始一段对话吧' }}
          </div>
          <div
            v-if="questions.length"
            class="mt-4 flex flex-wrap justify-center gap-2"
          >
            <Button
              v-for="question of questions"
              :key="question"
              size="small"
              @click="emit('sendText', question)"
            >
              {{ question }}
            </Button>
          </div>
          <div
            v-if="commands.length"
            class="mt-3 flex flex-wrap justify-center gap-2"
          >
            <Button
              v-for="command of commands"
              :key="command"
              size="small"
              type="dashed"
              @click="emit('sendText', command)"
            >
              {{ command }}
            </Button>
          </div>
          <div
            v-if="tools.length && canManageModels"
            class="mt-4 flex flex-wrap justify-center gap-1"
          >
            <Tag v-for="tool of tools" :key="tool">{{ tool }}</Tag>
          </div>
          <Button
            v-if="canManageModels"
            class="mt-3"
            type="primary"
            @click="emit('configure')"
          >
            <template #icon><SettingOutlined /></template>
            前往 AI 模型配置
          </Button>
        </Empty>
      </div>

      <div v-else class="flex flex-col gap-4">
        <ChatMessageItem
          v-for="item of messages"
          :key="item.id"
          :attachment-url="attachmentUrl"
          :can-regenerate="item.id === lastAssistantId"
          :can-save-document="canSaveDocument"
          :editable="item.role === 'user' && item.id === lastUserId"
          :item="item"
          :streaming="streaming"
          @edit-resend="(id, content) => emit('editResend', id, content)"
          @open-citation="(citation) => emit('openCitation', citation)"
          @regenerate="emit('regenerate')"
          @save-as-document="emit('saveAsDocument', item.id)"
        />
        <div
          v-if="!streaming && recommendedQuestions?.length"
          class="mt-1 flex flex-wrap gap-2"
        >
          <Button
            v-for="question of recommendedQuestions"
            :key="question"
            size="small"
            type="dashed"
            @click="emit('sendText', question)"
          >
            {{ question }}
          </Button>
        </div>
      </div>
    </div>

    <Button
      v-if="showBackToLatest"
      class="absolute right-4 bottom-4 shadow"
      size="small"
      @click="scrollToBottom"
    >
      <template #icon><VerticalAlignBottomOutlined /></template>
      回到最新
    </Button>
  </div>
</template>
