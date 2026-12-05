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
  { label: '预览', value: 'Preview' },
  { label: '下载', value: 'Download' },
  { label: '分享预览', value: 'SharePreview' },
  { label: '分享下载', value: 'ShareDownload' },
];

const columns: TableColumnsType<DocumentAccessLogItem> = [
  { dataIndex: 'createTime', key: 'createTime', title: '访问时间', width: 180 },
  {
    dataIndex: 'documentName',
    key: 'documentName',
    title: '文档',
    minWidth: 240,
  },
  { dataIndex: 'action', key: 'action', title: '动作', width: 110 },
  { dataIndex: 'userName', key: 'userName', title: '操作人', width: 150 },
  { dataIndex: 'ip', key: 'ip', title: 'IP', width: 150 },
  {
    dataIndex: 'userAgent',
    key: 'userAgent',
    title: 'User-Agent',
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
    error.value = errorMessage(caught, '访问日志加载失败');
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
    downloadFileFromBlob({ fileName: '文档访问日志.xlsx', source: blob });
  } catch (caught) {
    message.error(errorMessage(caught, '导出访问日志失败'));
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
          <div class="mb-1 text-xs text-gray-500">文档 ID</div>
          <Input
            v-model:value="documentId"
            allow-clear
            class="w-40"
            placeholder="精确匹配"
            @press-enter="search"
          />
        </div>
        <div>
          <div class="mb-1 text-xs text-gray-500">操作人 ID</div>
          <Input
            v-model:value="userId"
            allow-clear
            class="w-40"
            placeholder="精确匹配"
            @press-enter="search"
          />
        </div>
        <div>
          <div class="mb-1 text-xs text-gray-500">动作</div>
          <Select
            v-model:value="action"
            allow-clear
            class="w-36"
            :options="actionOptions"
            placeholder="全部动作"
          />
        </div>
        <div>
          <div class="mb-1 text-xs text-gray-500">时间范围</div>
          <DatePicker.RangePicker v-model:value="range" />
        </div>
        <Space>
          <Button type="primary" @click="search">查询</Button>
          <Button @click="reset">重置</Button>
          <Button :icon="h(ReloadOutlined)" :loading="loading" @click="load">
            刷新
          </Button>
          <Button
            :icon="h(DownloadOutlined)"
            :loading="exporting"
            @click="exportLogs"
          >
            导出
          </Button>
        </Space>
      </div>

      <Alert v-if="error" :message="error" type="error" show-icon />
      <Empty v-if="!canView" description="无权查看文档访问日志" />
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
            showTotal: (value: number) => `共 ${value} 条`,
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
