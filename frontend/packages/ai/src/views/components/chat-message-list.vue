<script setup lang="ts">
import type {
  AiAgentModelParameters,
  AiChatCompactionItem,
  SetAiTurnFeedbackRequest,
} from '@mud/contracts/ai';
import type { AiChatBubble } from '@mud/core/ai';

import { computed, nextTick, ref, watch } from 'vue';

import {
  MessageOutlined,
  SettingOutlined,
  VerticalAlignBottomOutlined,
} from '@antdv-next/icons';
import { Button, Empty, Tag } from 'antdv-next';

import ChatCompactionItem from './chat-compaction-item.vue';
import ChatMessageItem from './chat-message-item.vue';

const props = defineProps<{
  attachmentUrl?: (ossId: string) => string | undefined;
  backgroundImg?: null | string;
  canManageModels: boolean;
  /** 是否显示「保存为文档」（document:document:upload） */
  canSaveDocument?: boolean;
  commands?: null | string[];
  /** 压缩记录：按轮次插入时间线，展示「第 N 轮前已压缩为摘要」 */
  compactions?: AiChatCompactionItem[] | null;
  debugSampling?: boolean;
  /** 本轮生效采样参数（管理端参数调试开启时展示在消息详情里） */
  effectiveParameters?: AiAgentModelParameters | null;
  /** 该消息反馈是否提交中（来自 useAiFeedback.isPending） */
  isPending?: (messageId: string) => boolean;
  messages: AiChatBubble[];
  openQuestions?: null | string[];
  openScript?: null | string;
  /** 预览紧凑模式：空态只展示小图标与开场白，不展示「暂无数据」与模型配置按钮 */
  previewCompact?: boolean;
  recommendedQuestions?: string[];
  /** modelKey → 展示名（缺省回退原文） */
  resolveModelName?: (modelKey?: null | string) => string;
  streaming: boolean;
  tools: string[];
}>();

const emit = defineEmits<{
  clearFeedback: [id: string];
  configure: [];
  editResend: [id: string, content: string];
  feedback: [id: string, payload: SetAiTurnFeedbackRequest];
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

/** 时间线行：消息气泡或压缩记录条目 */
type TimelineRow =
  | { bubble: AiChatBubble; id: string; kind: 'bubble' }
  | { compaction: AiChatCompactionItem; id: string; kind: 'compaction' };

/**
 * 把压缩记录插到第一条 seq 大于 throughSeq 的消息之前；
 * 无 seq 的流式新消息不参与定位，剩余压缩条目追加在末尾。
 */
const timeline = computed<TimelineRow[]>(() => {
  const rows: TimelineRow[] = [];
  const pending = [...(props.compactions ?? [])].sort(
    (left, right) => left.throughSeq - right.throughSeq,
  );
  let cursor = 0;
  for (const message of props.messages) {
    while (
      cursor < pending.length &&
      message.seq !== undefined &&
      pending[cursor]!.throughSeq < message.seq
    ) {
      const compaction = pending[cursor]!;
      rows.push({
        compaction,
        id: `compaction-${compaction.id}`,
        kind: 'compaction',
      });
      cursor += 1;
    }
    rows.push({ bubble: message, id: message.id, kind: 'bubble' });
  }
  for (; cursor < pending.length; cursor += 1) {
    const compaction = pending[cursor]!;
    rows.push({
      compaction,
      id: `compaction-${compaction.id}`,
      kind: 'compaction',
    });
  }
  return rows;
});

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
      <div
        v-if="messages.length === 0"
        :class="previewCompact ? 'py-8' : 'py-16'"
      >
        <div
          v-if="previewCompact"
          class="flex flex-col items-center text-center"
        >
          <MessageOutlined class="text-muted-foreground text-3xl" />
          <div
            class="text-muted-foreground mt-2 text-xs leading-5 whitespace-pre-wrap"
          >
            {{ openScript?.trim() || '输入问题开始试运行' }}
          </div>
          <div
            v-if="questions.length"
            class="mt-3 flex flex-wrap justify-center gap-1.5"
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
        </div>
        <Empty v-else>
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
        <template v-for="row of timeline" :key="row.id">
          <ChatCompactionItem
            v-if="row.kind === 'compaction'"
            :compaction="row.compaction"
          />
          <ChatMessageItem
            v-else
            :attachment-url="attachmentUrl"
            :can-regenerate="row.bubble.id === lastAssistantId"
            :can-save-document="canSaveDocument"
            :debug-sampling="debugSampling"
            :editable="
              row.bubble.role === 'user' && row.bubble.id === lastUserId
            "
            :effective-parameters="effectiveParameters"
            :item="row.bubble"
            :pending="isPending?.(row.bubble.id) ?? false"
            :resolve-model-name="resolveModelName"
            :streaming="streaming"
            @clear-feedback="(id) => emit('clearFeedback', id)"
            @edit-resend="(id, content) => emit('editResend', id, content)"
            @feedback="(id, payload) => emit('feedback', id, payload)"
            @open-citation="(citation) => emit('openCitation', citation)"
            @regenerate="emit('regenerate')"
            @save-as-document="emit('saveAsDocument', row.bubble.id)"
          />
        </template>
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
