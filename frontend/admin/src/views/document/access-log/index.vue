<script setup lang="ts">
import type {
  DocumentAccessLogItem,
  DocumentAccessLogQuery,
} from '@/api/document/model';
import type { TableColumnsType } from 'antdv-next';
import type { Dayjs } from 'dayjs';

import { h, onMounted, ref } from 'vue';

import { documentAccessLogExport, documentAccessLogList } from '@/api/document';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import { downloadFileFromBlob } from '@/utils/download';
import { errorMessage } from '@/views/document/shared';
import { DownloadOutlined, ReloadOutlined } from '@antdv-next/icons';
import { DataTable } from '@mud/ui/business';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  DatePicker,
  Empty,
  Input,
  message,
  Select,
  Space,
  Tag,
} from 'antdv-next';
import dayjs from 'dayjs';

defineOptions({ name: 'DocumentAccessLog' });

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const { hasAccessByCodes } = useAccess();
const canView = hasAccessByCodes(['document:access-log:list']);

const loading = ref(false);
const exporting = ref(false);
const error = ref('');
const rows = ref<DocumentAccessLogItem[]>([]);
const total = ref(0);
const pageNum = ref(1);
const pageSize = ref(20);
const documentId = ref('');
const userId = ref('');
const action = ref<string>();
const range = ref<[Dayjs, Dayjs]>();

const actionOptions = [
  { label: t('pages.document.accessLog.actionPreview'), value: 'Preview' },
  { label: t('pages.document.accessLog.actionDownload'), value: 'Download' },
  {
    label: t('pages.document.accessLog.actionSharePreview'),
    value: 'SharePreview',
  },
  {
    label: t('pages.document.accessLog.actionShareDownload'),
    value: 'ShareDownload',
  },
];

const columns: TableColumnsType<DocumentAccessLogItem> = [
  {
    dataIndex: 'createTime',
    key: 'createTime',
    title: t('pages.document.accessLog.accessTime'),
    width: 180,
  },
  {
    dataIndex: 'documentName',
    key: 'documentName',
    title: t('pages.document.accessLog.document'),
    minWidth: 240,
  },
  {
    dataIndex: 'action',
    key: 'action',
    title: t('pages.document.accessLog.action'),
    width: 110,
  },
  {
    dataIndex: 'userName',
    key: 'userName',
    title: t('pages.document.accessLog.operator'),
    width: 150,
  },
  {
    dataIndex: 'ip',
    key: 'ip',
    title: t('pages.document.accessLog.ip'),
    width: 150,
  },
  {
    dataIndex: 'userAgent',
    key: 'userAgent',
    title: t('pages.document.accessLog.userAgent'),
    minWidth: 220,
  },
];

function buildQuery(): DocumentAccessLogQuery {
  return {
    action: action.value,
    beginTime: range.value?.[0].startOf('day').toISOString(),
    documentId: documentId.value.trim() || undefined,
    endTime: range.value?.[1].endOf('day').toISOString(),
    pageNum: pageNum.value,
    pageSize: pageSize.value,
    userId: userId.value.trim() || undefined,
  };
}

async function load() {
  if (!canView) {
    return;
  }
  loading.value = true;
  error.value = '';
  try {
    const result = await documentAccessLogList(buildQuery());
    rows.value = result.rows;
    total.value = result.total;
  } catch (caught) {
    error.value = errorMessage(
      caught,
      t('pages.document.accessLog.loadFailed'),
    );
  } finally {
    loading.value = false;
  }
}

function search() {
  pageNum.value = 1;
  void load();
}

function reset() {
  documentId.value = '';
  userId.value = '';
  action.value = undefined;
  range.value = undefined;
  pageNum.value = 1;
  void load();
}

async function exportLogs() {
  exporting.value = true;
  try {
    const blob = await documentAccessLogExport({
      ...buildQuery(),
      pageNum: 1,
      pageSize: 10000,
    });
    downloadFileFromBlob({
      fileName: t('pages.document.accessLog.exportFileName'),
      source: blob,
    });
  } catch (caught) {
    message.error(
      errorMessage(caught, t('pages.document.accessLog.exportFailed')),
    );
  } finally {
    exporting.value = false;
  }
}

onMounted(load);
</script>

<template>
  <Page :auto-content-height="true">
    <div class="flex h-full flex-col gap-3">
      <div class="flex flex-wrap items-end gap-2">
        <div>
          <div class="mb-1 text-xs text-gray-500">
            {{ $t('pages.document.accessLog.documentId') }}
          </div>
          <Input
            v-model:value="documentId"
            allow-clear
            class="w-40"
            :placeholder="$t('pages.document.accessLog.exactMatch')"
            @press-enter="search"
          />
        </div>
        <div>
          <div class="mb-1 text-xs text-gray-500">
            {{ $t('pages.document.accessLog.userId') }}
          </div>
          <Input
            v-model:value="userId"
            allow-clear
            class="w-40"
            :placeholder="$t('pages.document.accessLog.exactMatch')"
            @press-enter="search"
          />
        </div>
        <div>
          <div class="mb-1 text-xs text-gray-500">
            {{ $t('pages.document.accessLog.action') }}
          </div>
          <Select
            v-model:value="action"
            allow-clear
            class="w-36"
            :options="actionOptions"
            :placeholder="$t('pages.document.accessLog.allActions')"
          />
        </div>
        <div>
          <div class="mb-1 text-xs text-gray-500">
            {{ $t('pages.document.accessLog.timeRange') }}
          </div>
          <DatePicker.RangePicker v-model:value="range" />
        </div>
        <Space>
          <Button type="primary" @click="search">
            {{ $t('pages.common.search') }}
          </Button>
          <Button @click="reset">{{ $t('pages.common.reset') }}</Button>
          <Button :icon="h(ReloadOutlined)" :loading="loading" @click="load">
            {{ $t('pages.common.refresh') }}
          </Button>
          <Button
            :icon="h(DownloadOutlined)"
            :loading="exporting"
            @click="exportLogs"
          >
            {{ $t('pages.common.export') }}
          </Button>
        </Space>
      </div>

      <Alert v-if="error" :message="error" type="error" show-icon />
      <Empty
        v-if="!canView"
        :description="$t('pages.document.accessLog.noPermission')"
      />
      <div
        v-else
        class="bg-card flex min-h-0 flex-1 flex-col overflow-hidden rounded-lg p-3"
      >
        <DataTable
          :columns="columns"
          :data-source="rows"
          :loading="loading"
          :pagination="{
            current: pageNum,
            pageSize,
            showSizeChanger: true,
            showTotal: (value: number) =>
              t('pages.document.accessLog.total', { total: value }),
            total,
          }"
          :row-key="(record: DocumentAccessLogItem) => record.id"
          :scroll="{ x: 'max-content' }"
          @change="
            (pagination) => {
              pageNum = pagination.current ?? 1;
              pageSize = pagination.pageSize ?? 20;
              load();
            }
          "
        >
          <template #bodyCell="{ column, record }">
            <template v-if="column.key === 'createTime'">
              {{
                dayjs((record as DocumentAccessLogItem).createTime).format(
                  'YYYY-MM-DD HH:mm:ss',
                )
              }}
            </template>
            <template v-else-if="column.key === 'documentName'">
              <div
                class="truncate"
                :title="(record as DocumentAccessLogItem).documentName"
              >
                {{ (record as DocumentAccessLogItem).documentName }}
              </div>
            </template>
            <template v-else-if="column.key === 'action'">
              <Tag>
                {{
                  actionOptions.find(
                    (item) =>
                      item.value === (record as DocumentAccessLogItem).action,
                  )?.label ?? (record as DocumentAccessLogItem).action
                }}
              </Tag>
            </template>
            <template v-else-if="column.key === 'userName'">
              {{
                (record as DocumentAccessLogItem).userName ||
                `#${(record as DocumentAccessLogItem).userId ?? '-'}`
              }}
            </template>
            <template v-else-if="column.key === 'userAgent'">
              <div
                class="max-w-[320px] truncate text-xs text-gray-500"
                :title="(record as DocumentAccessLogItem).userAgent ?? ''"
              >
                {{ (record as DocumentAccessLogItem).userAgent || '-' }}
              </div>
            </template>
          </template>
        </DataTable>
      </div>
    </div>
  </Page>
</template>
