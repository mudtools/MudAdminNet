<script setup lang="ts">
import type { AiChatBubble } from '../hooks/use-ai-chat';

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
  canManageModels: boolean;
  messages: AiChatBubble[];
  streaming: boolean;
  tools: string[];
}>();

const emit = defineEmits<{
  configure: [];
  editResend: [id: string, content: string];
  openCitation: [citation: NonNullable<AiChatBubble['citations']>[number]];
  regenerate: [];
}>();

const scrollRef = ref<HTMLElement>();
/** 用户上滚后暂停自动跟随，回到底部附近再恢复 */
const autoFollow = ref(true);
/** 上滚到一定距离后出现「回到最新」 */
const showBackToLatest = ref(false);

const lastUserId = computed(
  () => [...props.messages].reverse().find((item) => item.role === 'user')?.id,
);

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
      aria-live="polite"
      aria-relevant="additions text"
      class="bg-card h-full min-h-0 overflow-y-auto rounded-lg p-4"
      role="log"
      @scroll.passive="handleScroll"
    >
      <div v-if="messages.length === 0" class="py-16">
        <Empty description="开始一段对话吧">
          <template #image>
            <MessageOutlined class="text-muted-foreground text-6xl" />
          </template>
          <div
            v-if="tools.length"
            class="mt-2 flex flex-wrap justify-center gap-1"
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
          :editable="item.role === 'user' && item.id === lastUserId"
          :item="item"
          :streaming="streaming"
          @edit-resend="(id, content) => emit('editResend', id, content)"
          @open-citation="(citation) => emit('openCitation', citation)"
          @regenerate="emit('regenerate')"
        />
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
