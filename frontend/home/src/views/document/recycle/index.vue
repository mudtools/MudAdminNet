<script setup lang="ts">
import type {
  DocumentRecycleItem,
  DocumentRecyclePolicy,
} from '@mud/contracts/document';
import type { SearchValues } from '@mud/ui/business';
import type { TableColumnsType, TableProps } from 'antdv-next';

import { computed, onBeforeUnmount, onMounted, ref } from 'vue';

import { documentApi } from '@/api/document';
import { useAccessStore } from '@/stores';
import {
  ClearOutlined,
  DeleteOutlined,
  ReloadOutlined,
  UndoOutlined,
} from '@antdv-next/icons';
import { formatMinute } from '@mud/foundation';
import { formatFileSize } from '@mud/foundation/document';
import { DataTable, Page, SearchForm } from '@mud/ui/business';
import { useMudI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  message,
  Modal,
  Popconfirm,
  Space,
  Tag,
  Tooltip,
} from 'antdv-next';

defineOptions({ name: 'BizDocumentRecycle' });

const { t } = useMudI18n();
const accessStore = useAccessStore();
const canRestore = computed(() =>
  accessStore.accessCodes.includes('document:recycle:restore'),
);
const canPurge = computed(() =>
  accessStore.accessCodes.includes('document:recycle:purge'),
);

const loading = ref(false);
const rows = ref<DocumentRecycleItem[]>([]);
const total = ref(0);
const pageNum = ref(1);
const pageSize = ref(10);
const keyword = ref('');
const policy = ref<DocumentRecyclePolicy>();
const selectedIds = ref<string[]>([]);
const hasSelection = computed(() => selectedIds.value.length > 0);
let requestVersion = 0;

/** 当前时间基准：60s 刷新一次，跨天/停留时剩余天数保持准确 */
const now = ref(Date.now());
let timer: number | undefined;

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

/** 剩余保留天数；策略未配置或删除时间缺失时展示占位符 */
function remainingDays(deletedTime?: null | string) {
  if (retentionDays.value <= 0 || !deletedTime) {
    return '-';
  }
  const expireAt =
    new Date(deletedTime).getTime() + retentionDays.value * 24 * 60 * 60 * 1000;
  return t('pages.home.document.recycle.days', {
    days: Math.max(0, Math.ceil((expireAt - now.value) / 86_400_000)),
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
  const version = ++requestVersion;
  loading.value = true;
  try {
    const result = await documentApi.documentRecycleList({
      keyword: keyword.value.trim() || undefined,
      pageNum: pageNum.value,
      pageSize: pageSize.value,
    });
    if (version !== requestVersion) {
      return;
    }
    rows.value = result.rows;
    total.value = result.total;
  } catch (error) {
    if (version !== requestVersion) {
      return;
    }
    message.error(
      error instanceof Error
        ? error.message
        : t('pages.home.document.recycle.loadFailed'),
    );
  } finally {
    if (version === requestVersion) {
      loading.value = false;
    }
  }
}

const rowSelection = computed<TableProps<DocumentRecycleItem>['rowSelection']>(
  () => ({
    selectedRowKeys: selectedIds.value,
    onChange: (keys) => {
      selectedIds.value = keys.map(String);
    },
  }),
);

function clearSelection() {
  selectedIds.value = [];
}

async function batchRestore() {
  if (selectedIds.value.length === 0) {
    return;
  }
  try {
    await documentApi.documentRecycleRestore([...selectedIds.value]);
    message.success(
      t('pages.home.document.recycle.batchRestoreSuccess', {
        count: selectedIds.value.length,
      }),
    );
    clearSelection();
    await load();
  } catch (error) {
    message.error(
      error instanceof Error
        ? error.message
        : t('pages.home.document.recycle.restoreFailed'),
    );
  }
}

async function batchPurge() {
  if (selectedIds.value.length === 0) {
    return;
  }
  try {
    await documentApi.documentRecyclePurge([...selectedIds.value]);
    message.success(
      t('pages.home.document.recycle.batchPurgeSuccess', {
        count: selectedIds.value.length,
      }),
    );
    clearSelection();
    await load();
  } catch (error) {
    message.error(
      error instanceof Error
        ? error.message
        : t('pages.home.document.recycle.purgeFailed'),
    );
  }
}

function handleSearch(values: SearchValues) {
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
        clearSelection();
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
        clearSelection();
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
        clearSelection();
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

onMounted(() => {
  void Promise.all([loadPolicy(), load()]);
  timer = window.setInterval(() => {
    now.value = Date.now();
  }, 60_000);
});

onBeforeUnmount(() => {
  window.clearInterval(timer);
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
        <Button :disabled="!hasSelection || !canRestore" @click="batchRestore">
          <template #icon><UndoOutlined /></template>
          {{ $t('pages.home.document.recycle.batchRestore') }}
        </Button>
        <Popconfirm
          :title="$t('pages.home.document.recycle.batchPurge')"
          @confirm="batchPurge"
        >
          <Button danger :disabled="!hasSelection || !canPurge">
            <template #icon><DeleteOutlined /></template>
            {{ $t('pages.home.document.recycle.batchPurge') }}
          </Button>
        </Popconfirm>
        <Button :loading="loading" @click="load">
          <template #icon><ReloadOutlined /></template>
          {{ $t('pages.common.refresh') }}
        </Button>
        <Button v-if="canPurge" danger type="primary" @click="clearAll">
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
        :row-selection="rowSelection"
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
              formatMinute((record as DocumentRecycleItem).deletedTime) || '-'
            }}
          </template>
          <template v-else-if="column.key === 'remaining'">
            {{ remainingDays((record as DocumentRecycleItem).deletedTime) }}
          </template>
          <template v-else-if="column.key === 'actions'">
            <Space :size="0">
              <Tooltip
                v-if="canRestore"
                :title="$t('pages.home.document.recycle.restore')"
              >
                <Button
                  type="link"
                  @click="restore(record as DocumentRecycleItem)"
                >
                  <template #icon><UndoOutlined /></template>
                </Button>
              </Tooltip>
              <Tooltip
                v-if="canPurge"
                :title="$t('pages.home.document.recycle.purge')"
              >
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
