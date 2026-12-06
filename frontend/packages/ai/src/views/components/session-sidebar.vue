<script setup lang="ts">
import type { AiSessionSummaryItem } from '@mud/contracts/ai';

import {
  DeleteOutlined,
  DownOutlined,
  HistoryOutlined,
  PlusOutlined,
} from '@antdv-next/icons';
import { formatDate } from '@mud/foundation';
import { Button, Empty, Spin, Tag } from 'antdv-next';

import { useAiViewContext } from '../provider';

defineProps<{
  activeSessionId?: string;
  /** 历史会话加载失败原因：非空且列表为空时展示错误与重试 */
  error?: string;
  hasMore?: boolean;
  loading?: boolean;
  sessions: AiSessionSummaryItem[];
  /** 正在生成回复：当前会话禁止删除（服务端删除后本轮落库会与唯一索引冲突） */
  streaming?: boolean;
}>();

const emit = defineEmits<{
  (event: 'loadMore'): void;
  (event: 'new'): void;
  (event: 'remove', sessionId: string): void;
  (event: 'retry'): void;
  (event: 'select', session: AiSessionSummaryItem): void;
}>();

const context = useAiViewContext();

/** 删除是不可撤销操作（会话与轮次都会被清除），二次确认后再交给调用方 */
async function confirmRemove(session: AiSessionSummaryItem, event: Event) {
  event.stopPropagation();
  const ok = await context.confirm({
    title: '删除会话',
    content: `确认删除「${session.title || '新会话'}」？删除后不可恢复。`,
    okText: '删除',
    cancelText: '取消',
    danger: true,
  });
  if (ok) {
    emit('remove', session.sessionId);
  }
}
</script>

<template>
  <aside
    class="bg-card flex w-full shrink-0 flex-col rounded-lg md:h-full md:w-[240px]"
    aria-label="历史会话"
  >
    <div class="flex items-center justify-between px-3 pt-3 pb-2">
      <span class="flex items-center gap-1.5 text-sm font-medium">
        <HistoryOutlined class="text-muted-foreground" />
        历史会话
      </span>
      <Button size="small" type="primary" @click="emit('new')">
        <template #icon><PlusOutlined /></template>
        新会话
      </Button>
    </div>

    <Spin
      :spinning="loading"
      :styles="{ container: { height: '100%' } }"
      class="min-h-0 flex-1"
      size="small"
    >
      <div
        class="h-full max-h-[160px] min-h-0 overflow-y-auto px-2 pb-2 md:max-h-none"
      >
        <div
          v-if="error && sessions.length === 0"
          class="flex flex-col items-center gap-2 py-8 text-xs"
        >
          <span class="text-red-500">{{ error }}</span>
          <Button size="small" @click="emit('retry')">重试</Button>
        </div>
        <Empty
          v-else-if="sessions.length === 0"
          class="py-8"
          description="暂无历史会话"
          :image="Empty.PRESENTED_IMAGE_SIMPLE"
        />
        <ul v-else class="flex flex-col gap-1">
          <li v-for="item of sessions" :key="item.sessionId">
            <div
              class="group hover:bg-accent flex cursor-pointer items-start gap-1 rounded-md px-2 py-2"
              :class="item.sessionId === activeSessionId ? 'bg-accent' : ''"
              role="button"
              tabindex="0"
              @click="emit('select', item)"
              @keydown.enter="emit('select', item)"
            >
              <div class="min-w-0 flex-1">
                <div class="flex min-w-0 items-center gap-1">
                  <Tag
                    v-if="item.scopeKind === 'knowledge'"
                    class="m-0 shrink-0"
                    color="blue"
                  >
                    知识库
                  </Tag>
                  <div class="truncate text-sm">
                    {{ item.title || '新会话' }}
                  </div>
                </div>
                <div class="text-muted-foreground mt-1 text-xs">
                  {{ item.turnCount }} 轮 ·
                  {{ formatDate(item.lastMessageAt, 'MM-DD HH:mm') }}
                </div>
              </div>
              <Button
                class="opacity-0 group-focus-within:opacity-100 group-hover:opacity-100"
                danger
                size="small"
                type="text"
                :disabled="streaming && item.sessionId === activeSessionId"
                @click="confirmRemove(item, $event)"
              >
                <template #icon><DeleteOutlined /></template>
                删除
              </Button>
            </div>
          </li>
        </ul>

        <div v-if="hasMore" class="mt-2 flex justify-center">
          <Button size="small" type="link" @click="emit('loadMore')">
            <template #icon><DownOutlined /></template>
            加载更多
          </Button>
        </div>
      </div>
    </Spin>
  </aside>
</template>
