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
import { useI18n } from '@mud/ui/locales';
import { Alert, Button, message, Modal, Space, Tag, Tooltip } from 'antdv-next';
import dayjs from 'dayjs';

defineOptions({ name: 'BizDocumentRecycle' });

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const loading = ref(false);
const rows = ref<DocumentRecycleItem[]>([]);
const total = ref(0);
const pageNum = ref(1);
const pageSize = ref(10);
const keyword = ref('');
const policy = ref<DocumentRecyclePolicy>();

const retentionDays = computed(() => policy.value?.recycleRetentionDays ?? 0);

const columns = computed<TableColumnsType<DocumentRecycleItem>>(() => [
  {
    dataIndex: 'name',
    key: 'name',
    title: t('pages.home.document.recycle.columnName'),
    width: 340,
  },
  {
    dataIndex: 'fileSize',
    key: 'fileSize',
    title: t('pages.home.document.recycle.columnSize'),
    width: 110,
  },
  {
    dataIndex: 'deletedTime',
    key: 'deletedTime',
    title: t('pages.home.document.recycle.columnDeletedTime'),
    width: 170,
  },
  {
    key: 'remaining',
    title: t('pages.home.document.recycle.columnRemaining'),
    width: 110,
  },
  { key: 'actions', title: t('pages.common.action'), width: 140 },
]);

const policyText = computed(() =>
  retentionDays.value > 0
    ? t('pages.home.document.recycle.retentionHint', {
        days: retentionDays.value,
      })
    : t('pages.home.document.recycle.policyNotConfigured'),
);

function remainingDays(record: DocumentRecycleItem) {
  if (!retentionDays.value) {
    return '-';
  }
  const elapsed = dayjs().diff(dayjs(record.deletedTime), 'day');
  return t('pages.home.document.recycle.days', {
    days: Math.max(retentionDays.value - elapsed, 0),
  });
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
    message.error(
      error instanceof Error
        ? error.message
        : t('pages.home.document.recycle.loadFailed'),
    );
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
    content: t('pages.home.document.recycle.restoreConfirm', {
      name: record.name,
    }),
    onOk: async () => {
      try {
        await documentApi.documentRecycleRestore([record.id]);
        message.success(t('pages.home.document.recycle.restoreSuccess'));
        await load();
      } catch (error) {
        message.error(
          error instanceof Error
            ? error.message
            : t('pages.home.document.recycle.restoreFailed'),
        );
      }
    },
    title: t('pages.home.document.recycle.restoreTitle'),
  });
}

function purge(record: DocumentRecycleItem) {
  Modal.confirm({
    content: t('pages.home.document.recycle.purgeConfirm', {
      name: record.name,
    }),
    okType: 'danger',
    onOk: async () => {
      try {
        await documentApi.documentRecyclePurge([record.id]);
        message.success(t('pages.home.document.recycle.purgeSuccess'));
        await load();
      } catch (error) {
        message.error(
          error instanceof Error
            ? error.message
            : t('pages.home.document.recycle.purgeFailed'),
        );
      }
    },
    title: t('pages.home.document.recycle.purgeTitle'),
  });
}

function clearAll() {
  Modal.confirm({
    content: t('pages.home.document.recycle.clearConfirm'),
    okType: 'danger',
    onOk: async () => {
      try {
        const count = await documentApi.documentRecycleClear();
        message.success(t('pages.home.document.recycle.cleared', { count }));
        pageNum.value = 1;
        await load();
      } catch (error) {
        message.error(
          error instanceof Error
            ? error.message
            : t('pages.home.document.recycle.clearFailed'),
        );
      }
    },
    title: t('pages.home.document.recycle.clearTitle'),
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
    :description="$t('pages.home.document.recycle.pageDescription')"
    icon="icon-[lucide--trash-2]"
    :title="$t('pages.home.document.recycle.pageTitle')"
    auto-content-height
    content-class="flex min-h-0 flex-col gap-3"
  >
    <template #extra>
      <div class="flex flex-wrap items-center justify-end gap-2">
        <Button :loading="loading" @click="load">
          <template #icon><ReloadOutlined /></template>
          {{ $t('pages.common.refresh') }}
        </Button>
        <Button danger type="primary" @click="clearAll">
          <template #icon><ClearOutlined /></template>
          {{ $t('pages.home.document.recycle.clearTitle') }}
        </Button>
      </div>
    </template>

    <SearchForm
      class="shrink-0"
      :fields="[]"
      :keyword="{
        placeholder: $t('pages.home.document.recycle.searchPlaceholder'),
      }"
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
        :empty-text="$t('pages.home.document.recycle.empty')"
        :loading="loading"
        :pagination="{
          current: pageNum,
          pageSize,
          showTotal: (value: number) =>
            $t('pages.home.document.recycle.total', { count: value }),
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
                  {{
                    (record as DocumentRecycleItem).categoryName ||
                    $t('pages.home.document.recycle.uncategorized')
                  }}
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
              <Tooltip :title="$t('pages.home.document.recycle.restore')">
                <Button
                  type="link"
                  @click="restore(record as DocumentRecycleItem)"
                >
                  <template #icon><UndoOutlined /></template>
                </Button>
              </Tooltip>
              <Tooltip :title="$t('pages.home.document.recycle.purge')">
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
