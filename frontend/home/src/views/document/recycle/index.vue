<script setup lang="ts">
import type {
  DocumentRecycleItem,
  DocumentRecyclePolicy,
} from '@mud/contracts/document';
import type { TableColumnsType } from 'antdv-next';

import { computed, onMounted, ref } from 'vue';

import { documentApi } from '@/api/document';
import {
  ClearOutlined,
  DeleteOutlined,
  ReloadOutlined,
  UndoOutlined,
} from '@antdv-next/icons';
import { formatFileSize } from '@mud/foundation/document';
import { DataTable, Page, SearchForm } from '@mud/ui/business';
import { Alert, Button, message, Modal, Space, Tag, Tooltip } from 'antdv-next';
import dayjs from 'dayjs';

defineOptions({ name: 'BizDocumentRecycle' });

const loading = ref(false);
const rows = ref<DocumentRecycleItem[]>([]);
const total = ref(0);
const pageNum = ref(1);
const pageSize = ref(10);
const keyword = ref('');
const policy = ref<DocumentRecyclePolicy>();

const retentionDays = computed(() => policy.value?.recycleRetentionDays ?? 0);

const columns: TableColumnsType<DocumentRecycleItem> = [
  { dataIndex: 'name', key: 'name', title: '文档', width: 340 },
  { dataIndex: 'fileSize', key: 'fileSize', title: '大小', width: 110 },
  {
    dataIndex: 'deletedTime',
    key: 'deletedTime',
    title: '删除时间',
    width: 170,
  },
  { key: 'remaining', title: '剩余保留', width: 110 },
  { key: 'actions', title: '操作', width: 140 },
];

const policyText = computed(() =>
  retentionDays.value > 0
    ? `回收站文档保留 ${retentionDays.value} 天，到期后由系统自动清理。`
    : '回收站保留策略未配置，请联系管理员。',
);

function remainingDays(record: DocumentRecycleItem) {
  if (!retentionDays.value) {
    return '-';
  }
  const elapsed = dayjs().diff(dayjs(record.deletedTime), 'day');
  return `${Math.max(retentionDays.value - elapsed, 0)} 天`;
}

async function loadPolicy() {
  try {
    policy.value = await documentApi.documentRecyclePolicy();
  } catch {
    policy.value = undefined;
  }
}

async function load() {
  loading.value = true;
  try {
    const result = await documentApi.documentRecycleList({
      keyword: keyword.value.trim() || undefined,
      pageNum: pageNum.value,
      pageSize: pageSize.value,
    });
    rows.value = result.rows;
    total.value = result.total;
  } catch (error) {
    message.error(error instanceof Error ? error.message : '回收站加载失败');
  } finally {
    loading.value = false;
  }
}

function handleSearch(values: Record<string, any>) {
  keyword.value = String(values.keyword ?? '').trim();
  pageNum.value = 1;
  void load();
}

function handleReset() {
  keyword.value = '';
  pageNum.value = 1;
  void load();
}

function restore(record: DocumentRecycleItem) {
  Modal.confirm({
    content: `确认恢复「${record.name}」？恢复后不会自动恢复已取消的分享链接。`,
    onOk: async () => {
      try {
        await documentApi.documentRecycleRestore([record.id]);
        message.success('文档已恢复');
        await load();
      } catch (error) {
        message.error(error instanceof Error ? error.message : '恢复失败');
      }
    },
    title: '恢复文档',
  });
}

function purge(record: DocumentRecycleItem) {
  Modal.confirm({
    content: `彻底删除后不可恢复，确认删除「${record.name}」？`,
    okType: 'danger',
    onOk: async () => {
      try {
        await documentApi.documentRecyclePurge([record.id]);
        message.success('文档已彻底删除');
        await load();
      } catch (error) {
        message.error(error instanceof Error ? error.message : '彻底删除失败');
      }
    },
    title: '彻底删除',
  });
}

function clearAll() {
  Modal.confirm({
    content: '确认清空回收站？该操作不可恢复。',
    okType: 'danger',
    onOk: async () => {
      try {
        const count = await documentApi.documentRecycleClear();
        message.success(`已清空 ${count} 个文档`);
        pageNum.value = 1;
        await load();
      } catch (error) {
        message.error(
          error instanceof Error ? error.message : '清空回收站失败',
        );
      }
    },
    title: '清空回收站',
  });
}

function handlePageChange(page: number, size: number) {
  pageNum.value = page;
  pageSize.value = size;
  void load();
}

onMounted(async () => {
  await loadPolicy();
  await load();
});
</script>

<template>
  <Page
    description="已删除的文档会保留一段时间，可在此恢复或彻底删除。"
    icon="icon-[lucide--trash-2]"
    title="我的回收站"
    auto-content-height
    content-class="flex min-h-0 flex-col gap-3"
  >
    <template #extra>
      <div class="flex flex-wrap items-center justify-end gap-2">
        <Button :loading="loading" @click="load">
          <template #icon><ReloadOutlined /></template>
          刷新
        </Button>
        <Button danger type="primary" @click="clearAll">
          <template #icon><ClearOutlined /></template>
          清空回收站
        </Button>
      </div>
    </template>

    <SearchForm
      class="shrink-0"
      :fields="[]"
      :keyword="{ placeholder: '搜索文档名称' }"
      @reset="handleReset"
      @submit="handleSearch"
    />

    <Alert class="shrink-0" :message="policyText" show-icon type="warning" />

    <div
      class="bg-card flex min-h-0 flex-1 flex-col overflow-hidden rounded-lg p-3"
    >
      <DataTable
        :columns="columns"
        :data-source="rows"
        empty-text="回收站为空"
        :loading="loading"
        :pagination="{
          current: pageNum,
          pageSize,
          showTotal: (value: number) => `共 ${value} 个文档`,
          total,
        }"
        :row-key="(record: DocumentRecycleItem) => record.id"
        :scroll="{ x: 'max-content' }"
        @change="
          (pagination) =>
            handlePageChange(
              pagination?.current ?? 1,
              pagination?.pageSize ?? 10,
            )
        "
      >
        <template #bodyCell="{ column, record }">
          <template v-if="column.key === 'name'">
            <div class="flex min-w-0 items-center gap-2">
              <Tag>{{
                (record as DocumentRecycleItem).fileSuffix?.toUpperCase() ||
                'FILE'
              }}</Tag>
              <div class="min-w-0">
                <div
                  class="truncate font-medium"
                  :title="(record as DocumentRecycleItem).name"
                >
                  {{ (record as DocumentRecycleItem).name }}
                </div>
                <div class="text-muted-foreground text-xs">
                  {{ (record as DocumentRecycleItem).categoryName || '未分类' }}
                </div>
              </div>
            </div>
          </template>
          <template v-else-if="column.key === 'fileSize'">
            {{ formatFileSize((record as DocumentRecycleItem).fileSize) }}
          </template>
          <template v-else-if="column.key === 'deletedTime'">
            {{
              dayjs((record as DocumentRecycleItem).deletedTime).format(
                'YYYY-MM-DD HH:mm',
              )
            }}
          </template>
          <template v-else-if="column.key === 'remaining'">
            {{ remainingDays(record as DocumentRecycleItem) }}
          </template>
          <template v-else-if="column.key === 'actions'">
            <Space :size="0">
              <Tooltip title="恢复">
                <Button
                  type="link"
                  @click="restore(record as DocumentRecycleItem)"
                >
                  <template #icon><UndoOutlined /></template>
                </Button>
              </Tooltip>
              <Tooltip title="彻底删除">
                <Button
                  danger
                  type="link"
                  @click="purge(record as DocumentRecycleItem)"
                >
                  <template #icon><DeleteOutlined /></template>
                </Button>
              </Tooltip>
            </Space>
          </template>
        </template>
      </DataTable>
    </div>
  </Page>
</template>
