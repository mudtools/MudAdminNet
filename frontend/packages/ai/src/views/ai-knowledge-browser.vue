<script setup lang="ts">
import type {
  AiKnowledgeCatalogDetail,
  AiKnowledgeCatalogDocument,
  AiKnowledgeCatalogItem,
} from '@mud/contracts/ai';
import type { AiKnowledgeApi } from '@mud/core/ai';

import { computed, onMounted, ref } from 'vue';

import { Button, Empty, Input, Spin, Table, Tag } from 'antdv-next';

/**
 * 业务端只读知识库浏览器（PC）。
 * 只负责展示与下载，不读应用单例；数据与权限由调用方注入。
 */
const props = defineProps<{
  api: AiKnowledgeApi;
  /** 行级下载能力；缺省视为不可下载 */
  canDownload?: (document: AiKnowledgeCatalogDocument) => boolean;
  /** 原文下载；缺省不展示下载按钮 */
  downloadDocument?: (
    knowledgeId: number | string,
    documentId: number | string,
  ) => Promise<void>;
}>();

const keyword = ref('');
const loading = ref(false);
const items = ref<AiKnowledgeCatalogItem[]>([]);
const selectedId = ref<null | number | string>(null);
const detail = ref<AiKnowledgeCatalogDetail | null>(null);
const documents = ref<AiKnowledgeCatalogDocument[]>([]);
const detailLoading = ref(false);
const downloadingId = ref<null | number | string>(null);

const columns = [
  { title: '文件', key: 'fileName', dataIndex: 'fileName' },
  { title: '状态', key: 'status', width: 100 },
  { title: '分段', dataIndex: 'chunkCount', key: 'chunkCount', width: 80 },
  { title: '大小', key: 'fileSize', width: 110 },
  { title: '操作', key: 'action', width: 100 },
];

const selected = computed(
  () => items.value.find((item) => item.id === selectedId.value) ?? null,
);

async function load() {
  loading.value = true;
  try {
    items.value = await props.api.list(keyword.value.trim() || undefined);
    if (selectedId.value === null && items.value.length > 0) {
      await select(items.value[0]!);
    } else if (
      selectedId.value !== null &&
      !items.value.some((item) => item.id === selectedId.value)
    ) {
      selectedId.value = null;
      detail.value = null;
      documents.value = [];
    }
  } finally {
    loading.value = false;
  }
}

async function select(item: AiKnowledgeCatalogItem) {
  selectedId.value = item.id;
  detailLoading.value = true;
  try {
    const [nextDetail, nextDocuments] = await Promise.all([
      props.api.detail(item.id),
      props.api.documents(item.id),
    ]);
    detail.value = nextDetail;
    documents.value = nextDocuments;
  } finally {
    detailLoading.value = false;
  }
}

async function download(document: AiKnowledgeCatalogDocument) {
  if (!props.downloadDocument) {
    return;
  }
  downloadingId.value = document.id;
  try {
    await props.downloadDocument(document.knowledgeId, document.id);
  } finally {
    downloadingId.value = null;
  }
}

function formatSize(size: number) {
  if (size >= 1024 * 1024) {
    return `${(size / 1024 / 1024).toFixed(1)} MB`;
  }
  if (size >= 1024) {
    return `${(size / 1024).toFixed(1)} KB`;
  }
  return `${size} B`;
}

function statusText(status: string) {
  return status === 'Ready' ? '就绪' : status === 'Failed' ? '失败' : '处理中';
}

function statusColor(status: string) {
  return status === 'Ready' ? 'green' : status === 'Failed' ? 'red' : 'blue';
}

onMounted(load);
</script>

<template>
  <div class="flex min-h-[520px] gap-4">
    <div class="w-72 shrink-0">
      <div class="mb-3 flex gap-2">
        <Input
          v-model:value="keyword"
          allow-clear
          placeholder="搜索知识库"
          @press-enter="load"
        />
        <Button :loading="loading" @click="load">搜索</Button>
      </div>
      <Spin :spinning="loading">
        <div class="space-y-1">
          <button
            v-for="item in items"
            :key="item.id"
            class="w-full rounded-lg px-3 py-2 text-left transition"
            :class="
              item.id === selectedId
                ? 'bg-primary/10 text-primary'
                : 'hover:bg-muted'
            "
            type="button"
            @click="select(item)"
          >
            <div class="truncate text-sm font-medium">{{ item.name }}</div>
            <div class="text-muted-foreground truncate text-xs">
              {{ item.readyDocumentCount }} /
              {{ item.documentCount }} 个文档就绪
            </div>
          </button>
          <Empty
            v-if="!loading && items.length === 0"
            description="暂无可用知识库"
          />
        </div>
      </Spin>
    </div>

    <div class="min-w-0 flex-1">
      <Spin :spinning="detailLoading">
        <template v-if="detail">
          <div class="mb-1 text-lg font-semibold">{{ detail.name }}</div>
          <div class="text-muted-foreground mb-4 text-sm">
            {{ detail.description || '暂无描述' }}
          </div>
          <Table
            :columns="columns"
            :data-source="documents"
            :pagination="false"
            row-key="id"
            size="small"
          >
            <template #bodyCell="{ column, record }">
              <template v-if="column.key === 'fileName'">
                <div class="truncate font-medium">{{ record.fileName }}</div>
              </template>
              <template v-else-if="column.key === 'status'">
                <Tag :color="statusColor(record.status)">
                  {{ statusText(record.status) }}
                </Tag>
              </template>
              <template v-else-if="column.key === 'fileSize'">
                {{ formatSize(record.fileSize) }}
              </template>
              <template v-else-if="column.key === 'action'">
                <Button
                  v-if="downloadDocument && canDownload?.(record)"
                  :loading="downloadingId === record.id"
                  size="small"
                  type="link"
                  @click="download(record)"
                >
                  下载
                </Button>
              </template>
            </template>
          </Table>
          <Empty
            v-if="documents.length === 0"
            description="该知识库还没有可用文档"
          />
        </template>
        <Empty
          v-else-if="!detailLoading"
          :description="selected ? '加载失败' : '请选择左侧知识库'"
        />
      </Spin>
    </div>
  </div>
</template>
