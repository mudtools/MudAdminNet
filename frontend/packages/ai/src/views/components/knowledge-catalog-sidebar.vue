<script setup lang="ts">
import type { ID } from '@mud/contracts';
import type { AiKnowledgeCatalogItem } from '@mud/contracts/ai';

import { ReloadOutlined, SearchOutlined } from '@antdv-next/icons';
import { Button, Empty, Input, Spin, Tooltip } from 'antdv-next';

/**
 * 知识库目录侧栏：搜索框、刷新、分页列表与选中态。
 * 只负责展示与抛事件，数据加载与防抖由 `useKnowledgeCatalog` 承担。
 */
const props = defineProps<{
  appliedKeyword: string;
  error: string;
  items: AiKnowledgeCatalogItem[];
  keyword: string;
  loading: boolean;
  selectedId: ID | null;
  total: number;
}>();

const emit = defineEmits<{
  keywordInput: [value: string];
  loadMore: [];
  refresh: [];
  searchEnter: [];
  select: [item: AiKnowledgeCatalogItem];
}>();

function onKeywordInput(value?: number | string) {
  emit('keywordInput', value === undefined ? '' : String(value));
}

function itemSummary(item: AiKnowledgeCatalogItem) {
  if (item.documentCount === 0) {
    return { color: 'bg-muted-foreground/40', text: '暂无文档' };
  }
  if (item.readyDocumentCount === item.documentCount) {
    return {
      color: 'bg-emerald-500',
      text: `${item.documentCount} 个文档就绪`,
    };
  }
  return {
    color: 'bg-amber-500',
    text: `${item.readyDocumentCount} / ${item.documentCount} 个文档就绪`,
  };
}
</script>

<template>
  <aside
    class="bg-card border-border flex w-72 shrink-0 flex-col overflow-hidden rounded-lg border"
  >
    <div class="border-border flex items-center gap-2 border-b p-3">
      <Input
        allow-clear
        placeholder="搜索知识库名称"
        :value="props.keyword"
        @press-enter="emit('searchEnter')"
        @update:value="onKeywordInput"
      >
        <template #prefix>
          <SearchOutlined class="text-muted-foreground" />
        </template>
      </Input>
      <Tooltip title="刷新">
        <Button :loading="props.loading" type="text" @click="emit('refresh')">
          <template #icon><ReloadOutlined /></template>
        </Button>
      </Tooltip>
    </div>

    <div class="min-h-0 flex-1 overflow-y-auto p-2">
      <div v-if="props.error" class="py-8">
        <Empty :description="props.error" :image="Empty.PRESENTED_IMAGE_SIMPLE">
          <Button size="small" @click="emit('refresh')">重试</Button>
        </Empty>
      </div>
      <div
        v-else-if="props.loading && props.items.length === 0"
        class="flex min-h-[160px] items-center justify-center"
      >
        <Spin />
      </div>
      <div v-else-if="props.items.length === 0" class="py-8">
        <Empty
          :description="
            props.appliedKeyword ? '没有匹配的知识库' : '暂无可用知识库'
          "
          :image="Empty.PRESENTED_IMAGE_SIMPLE"
        />
      </div>
      <div v-else class="space-y-1" :class="{ 'opacity-60': props.loading }">
        <button
          v-for="item in props.items"
          :key="item.id"
          class="w-full rounded-lg px-3 py-2 text-left transition"
          :class="
            item.id === props.selectedId
              ? 'bg-primary/10 text-primary'
              : 'hover:bg-muted'
          "
          type="button"
          @click="emit('select', item)"
        >
          <div class="truncate text-sm font-medium">{{ item.name }}</div>
          <div class="text-muted-foreground truncate text-xs">
            {{ item.description || '暂无描述' }}
          </div>
          <div
            class="text-muted-foreground mt-1 flex items-center gap-1.5 text-xs"
          >
            <span
              class="size-1.5 shrink-0 rounded-full"
              :class="itemSummary(item).color"
            ></span>
            {{ itemSummary(item).text }}
          </div>
        </button>

        <div
          v-if="props.items.length < props.total"
          class="mt-2 flex justify-center"
        >
          <Button size="small" type="link" @click="emit('loadMore')">
            加载更多（{{ props.items.length }} / {{ props.total }}）
          </Button>
        </div>
      </div>
    </div>
  </aside>
</template>
