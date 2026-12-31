<script setup lang="ts">
import type { ID } from '@mud/contracts';
import type { AiKnowledgeCatalogDocument } from '@mud/contracts/ai';
import type { TableColumnsType } from 'antdv-next';

import { computed } from 'vue';

import { formatDate } from '@mud/foundation';
import { formatFileSize } from '@mud/foundation/document';
import { Button, Empty, Table, Tag, Tooltip } from 'antdv-next';

/**
 * 知识库文档表格：错误重试、空态、状态列与行级下载入口。
 * 只负责展示与抛出事件，分页/定位/下载状态由 `useKnowledgeDocuments` 维护。
 */
const props = defineProps<{
  canDownload?: (document: AiKnowledgeCatalogDocument) => boolean;
  documents: AiKnowledgeCatalogDocument[];
  documentsError: string;
  documentsLoading: boolean;
  downloadingId: ID | null;
  downloadReady: boolean;
  highlightDocumentId: ID | null;
  page: number;
  total: number;
}>();

const emit = defineEmits<{
  download: [document: AiKnowledgeCatalogDocument];
  pageChange: [page: number];
  retry: [];
}>();

const PAGE_SIZE = 50;

/** 雪花 ID 在 URL query 中是字符串，比较时统一按字符串 */
function sameId(left: ID | null | undefined, right: ID | null | undefined) {
  return left !== null && left !== undefined && left !== ''
    ? String(left) === String(right)
    : false;
}

const columns = computed<TableColumnsType<AiKnowledgeCatalogDocument>>(() => {
  const base: TableColumnsType<AiKnowledgeCatalogDocument> = [
    { dataIndex: 'fileName', key: 'fileName', title: '文件', ellipsis: true },
    { key: 'state', title: '可用状态', width: 110 },
    { dataIndex: 'chunkCount', key: 'chunkCount', title: '分段', width: 80 },
    { key: 'fileSize', title: '大小', width: 100 },
    { key: 'createTime', title: '上传时间', width: 170 },
  ];
  if (props.downloadReady) {
    base.push({ key: 'action', title: '操作', width: 90 });
  }
  return base;
});

const pagination = computed(() => ({
  current: props.page,
  hideOnSinglePage: true,
  pageSize: PAGE_SIZE,
  showSizeChanger: false,
  showQuickJumper: true,
  showTotal: (value: number) => `共 ${value} 个文档`,
  total: props.total,
}));

/** 合并「解析状态 + 向量同步状态」，避免就绪但索引失败被展示成可用 */
function documentState(document: AiKnowledgeCatalogDocument) {
  if (document.status === 'Failed') {
    return {
      color: 'red',
      hint: '文档解析失败，不参与问答',
      label: '解析失败',
    };
  }
  if (document.status !== 'Ready') {
    return { color: 'blue', hint: '正在解析文档内容', label: '解析中' };
  }
  if (document.vectorSyncStatus === 'Failed') {
    return {
      color: 'red',
      hint: '向量索引失败，暂不参与检索',
      label: '索引失败',
    };
  }
  if (document.vectorSyncStatus !== 'Synced') {
    return { color: 'gold', hint: '正在写入向量索引', label: '索引中' };
  }
  return { color: 'green', hint: '已完成解析与向量索引', label: '可用' };
}

function canDownloadRow(document: AiKnowledgeCatalogDocument) {
  return (
    props.downloadReady &&
    document.status === 'Ready' &&
    document.canDownloadOriginal === true &&
    (props.canDownload?.(document) ?? true)
  );
}

function rowClassName(record: AiKnowledgeCatalogDocument) {
  return sameId(record.id, props.highlightDocumentId) ? 'bg-primary/5' : '';
}

function onTableChange(next: { current?: number }) {
  emit('pageChange', next.current ?? 1);
}
</script>

<template>
  <div v-if="props.documentsError" class="mb-2">
    <Empty
      :description="props.documentsError"
      :image="Empty.PRESENTED_IMAGE_SIMPLE"
    >
      <Button size="small" @click="emit('retry')">重试</Button>
    </Empty>
  </div>
  <Table
    v-else-if="props.documents.length > 0 || props.documentsLoading"
    :columns="columns"
    :data-source="props.documents"
    :loading="props.documentsLoading"
    :pagination="pagination"
    :row-class-name="rowClassName"
    :row-key="(record: AiKnowledgeCatalogDocument) => record.id"
    :scroll="{ x: 'max-content' }"
    size="small"
    @change="onTableChange"
  >
    <template #bodyCell="{ column, record }">
      <template v-if="column.key === 'fileName'">
        <div
          class="truncate font-medium"
          :title="(record as AiKnowledgeCatalogDocument).fileName"
        >
          {{ (record as AiKnowledgeCatalogDocument).fileName }}
        </div>
      </template>
      <template v-else-if="column.key === 'state'">
        <Tooltip
          :title="documentState(record as AiKnowledgeCatalogDocument).hint"
        >
          <Tag
            :color="documentState(record as AiKnowledgeCatalogDocument).color"
          >
            {{ documentState(record as AiKnowledgeCatalogDocument).label }}
          </Tag>
        </Tooltip>
      </template>
      <template v-else-if="column.key === 'fileSize'">
        {{ formatFileSize((record as AiKnowledgeCatalogDocument).fileSize) }}
      </template>
      <template v-else-if="column.key === 'createTime'">
        {{
          formatDate(
            (record as AiKnowledgeCatalogDocument).createTime ?? undefined,
            'YYYY-MM-DD HH:mm',
          ) || '-'
        }}
      </template>
      <template v-else-if="column.key === 'action'">
        <Button
          v-if="canDownloadRow(record as AiKnowledgeCatalogDocument)"
          :loading="
            props.downloadingId === (record as AiKnowledgeCatalogDocument).id
          "
          size="small"
          type="link"
          @click="emit('download', record as AiKnowledgeCatalogDocument)"
        >
          下载
        </Button>
        <span v-else class="text-muted-foreground text-xs">—</span>
      </template>
    </template>
  </Table>
  <div v-else class="flex min-h-[280px] items-center justify-center">
    <Empty
      description="该知识库还没有可用文档，文档完成解析与向量化后会出现在这里"
      :image="Empty.PRESENTED_IMAGE_SIMPLE"
    />
  </div>
</template>
