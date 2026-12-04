<script setup lang="ts">
import type {
  AiKnowledgeChunk,
  AiKnowledgeDocument,
} from '@/api/ai/knowledge/model';
import type { ID } from '@/api/common';

import { ref, watch } from 'vue';

import { aiKnowledgeChunks } from '@/api/ai/knowledge';
import {
  Alert,
  Button,
  Drawer,
  Empty,
  Input,
  Spin,
  Table,
  Tag,
  Tooltip,
} from 'antdv-next';

const props = defineProps<{
  document?: AiKnowledgeDocument | null;
  knowledgeId: ID;
  open: boolean;
}>();
const emit = defineEmits<{ 'update:open': [value: boolean] }>();

const PAGE_SIZE = 20;
const loading = ref(false);
const error = ref('');
const rows = ref<AiKnowledgeChunk[]>([]);
const total = ref(0);
const pageNum = ref(1);
const pageSize = ref(PAGE_SIZE);
const keyword = ref('');

const columns = [
  { title: '序号', dataIndex: 'chunkNo', key: 'chunkNo', width: 70 },
  { title: '内容', key: 'content' },
  { title: '坐标', key: 'position', width: 130 },
  { title: 'Token', dataIndex: 'tokenCount', key: 'tokenCount', width: 80 },
  { title: '向量', key: 'vector', width: 90 },
];

async function load() {
  if (!props.document) {
    rows.value = [];
    total.value = 0;
    return;
  }
  loading.value = true;
  try {
    const result = await aiKnowledgeChunks(
      props.knowledgeId,
      props.document.id,
      {
        pageNum: pageNum.value,
        pageSize: pageSize.value,
        keyword: keyword.value.trim() || undefined,
      },
    );
    rows.value = result.rows;
    total.value = result.total;
    error.value = '';
  } catch (caught) {
    error.value = caught instanceof Error ? caught.message : '分段加载失败';
  } finally {
    loading.value = false;
  }
}

function handleSearch() {
  pageNum.value = 1;
  void load();
}

function handleReset() {
  keyword.value = '';
  pageNum.value = 1;
  void load();
}

watch(
  [() => props.open, () => props.document?.id],
  ([open]) => {
    if (!open) {
      rows.value = [];
      total.value = 0;
      keyword.value = '';
      pageNum.value = 1;
      pageSize.value = PAGE_SIZE;
      error.value = '';
      return;
    }
    void load();
  },
  { immediate: true },
);
</script>

<template>
  <Drawer
    :open="open"
    :title="`分段查看 · ${document?.fileName ?? ''}`"
    :size="900"
    @close="emit('update:open', false)"
  >
    <Alert
      class="mb-3"
      message="前缀（面包屑/重叠）单独着色，正文区间与原文坐标一一对应，可用于核对分块是否切错位置。"
      type="info"
      show-icon
    />
    <div class="mb-3 flex items-center gap-2">
      <Input
        v-model:value="keyword"
        allow-clear
        class="max-w-xs"
        placeholder="按分段正文关键词过滤"
        @press-enter="handleSearch"
      />
      <Button type="primary" @click="handleSearch">查询</Button>
      <Button @click="handleReset">重置</Button>
    </div>
    <Alert v-if="error" class="mb-3" :message="error" type="error" show-icon />
    <Spin :spinning="loading">
      <Table
        v-if="rows.length > 0 || loading"
        :columns="columns"
        :data-source="rows"
        :pagination="{
          current: pageNum,
          pageSize,
          showSizeChanger: true,
          showTotal: (value: number) => `共 ${value} 段`,
          total,
        }"
        row-key="id"
        size="small"
        @change="
          (pagination) => {
            pageNum = pagination.current ?? 1;
            pageSize = pagination.pageSize ?? PAGE_SIZE;
            load();
          }
        "
      >
        <template #bodyCell="{ column, record }">
          <template v-if="column.key === 'content'">
            <div class="space-y-1">
              <div
                v-if="record.prefixText"
                class="bg-muted/60 text-muted-foreground rounded px-2 py-1 text-xs whitespace-pre-wrap"
              >
                前缀：{{ record.prefixText }}
              </div>
              <div class="text-xs whitespace-pre-wrap">
                {{ record.content.slice(record.prefixText.length) }}
              </div>
              <div
                v-if="record.heading || record.page"
                class="text-muted-foreground flex flex-wrap gap-x-3 text-xs"
              >
                <span v-if="record.heading">章节：{{ record.heading }}</span>
                <span v-if="record.page">第 {{ record.page }} 页</span>
              </div>
              <Tooltip
                v-if="record.parentContent"
                :title="record.parentContent"
              >
                <div class="text-muted-foreground truncate text-xs">
                  父块：{{ record.parentContent }}
                </div>
              </Tooltip>
            </div>
          </template>
          <template v-else-if="column.key === 'position'">
            <span class="text-xs">
              {{ record.startPosition }}–{{ record.endPosition }}
            </span>
            <div class="text-muted-foreground text-xs">
              第 {{ record.indexGeneration }} 代
            </div>
          </template>
          <template v-else-if="column.key === 'vector'">
            <Tag v-if="record.hasVector" color="green">已向量化</Tag>
            <Tag v-else color="red">缺失</Tag>
            <div
              v-if="record.vectorTargetId"
              class="text-muted-foreground text-xs"
            >
              #{{ record.vectorTargetId }}
            </div>
          </template>
        </template>
      </Table>
      <Empty v-else description="该文档暂无分段" />
    </Spin>
  </Drawer>
</template>
