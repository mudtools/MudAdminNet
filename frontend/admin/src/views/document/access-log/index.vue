<script setup lang="ts">
import type {
  DocumentAccessLogItem,
  DocumentAccessLogQuery,
} from '@/api/document/model';
import type { VxeGridInstance } from 'vxe-table';

import { computed, h, ref, useTemplateRef } from 'vue';

import { documentAccessLogExport, documentAccessLogList } from '@/api/document';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { downloadFileFromBlob } from '@/utils/download';
import { errorMessage } from '@/views/document/shared';
import { DownloadOutlined } from '@antdv-next/icons';
import { formatDateTime, toDayRangeParam } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Button, Empty, message, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import AccessLogSearch from './access-log-search.vue';
import { columns } from './data';

defineOptions({ name: 'DocumentAccessLog' });

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const { hasAccessByCodes } = useAccess();
const canView = hasAccessByCodes(['document:access-log:list']);

const searchFormRef = ref<InstanceType<typeof AccessLogSearch>>();
const tableLoading = ref(false);
const exporting = ref(false);

const gridOptions = withDefaultVxeGridOptions<DocumentAccessLogItem>({
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        tableLoading.value = true;
        try {
          return await documentAccessLogList(
            toQuery(values, page.currentPage, page.pageSize),
          );
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: {
    keyField: 'id',
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
    },
  },
  id: 'document-access-log-index',
});

const tableRef =
  useTemplateRef<VxeGridInstance<DocumentAccessLogItem>>('tableRef');
const { reload } = useTableQuery(searchFormRef, tableRef);

/** 把搜索表单值转换为后端查询参数：日期范围拆成半开区间 [beginTime, endTime) */
function toQuery(
  values: Record<string, any>,
  pageNum?: number,
  pageSize?: number,
): DocumentAccessLogQuery {
  const { beginTime, endTime } = toDayRangeParam(values.range);
  return {
    action: values.action || undefined,
    beginTime,
    documentId:
      String(values.documentId || values.documentIdExact || '').trim() ||
      undefined,
    endTime,
    pageNum,
    pageSize,
    userId:
      String(values.userId || values.userIdExact || '').trim() || undefined,
  };
}

const actionLabels = computed<Record<string, string>>(() => ({
  Download: t('pages.document.accessLog.actionDownload'),
  Preview: t('pages.document.accessLog.actionPreview'),
  ShareDownload: t('pages.document.accessLog.actionShareDownload'),
  SharePreview: t('pages.document.accessLog.actionSharePreview'),
}));

const actionColors: Record<string, string> = {
  Download: 'green',
  Preview: 'blue',
  ShareDownload: 'cyan',
  SharePreview: 'purple',
};

function handleSearchSubmit() {
  reload();
}

function handleSearchReset() {
  reload();
}

async function exportLogs() {
  exporting.value = true;
  try {
    const values = searchFormRef.value?.getValues() ?? {};
    const blob = await documentAccessLogExport(toQuery(values, 1, 10000));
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
</script>

<template>
  <Page :auto-content-height="true">
    <Spin
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
      :delay="300"
      size="large"
      :spinning="tableLoading"
    >
      <div class="flex h-full flex-col gap-3">
        <template v-if="canView">
          <AccessLogSearch
            ref="searchFormRef"
            @reset="handleSearchReset"
            @submit="handleSearchSubmit"
          >
            <template #toolbar>
              <Button
                :icon="h(DownloadOutlined)"
                :loading="exporting"
                @click="exportLogs"
              >
                {{ $t('pages.common.export') }}
              </Button>
            </template>
          </AccessLogSearch>
          <div class="bg-card flex-1 overflow-hidden rounded-lg">
            <VxeGrid ref="tableRef" class="pt-0 pb-2" v-bind="gridOptions">
              <template #toolbar-left>
                <div class="text-[16px] font-medium">
                  {{ $t('pages.document.accessLog.listTitle') }}
                </div>
              </template>
              <template #createTime="{ row }">
                {{ formatDateTime(row.createTime) || '-' }}
              </template>
              <template #documentName="{ row }">
                <div class="truncate" :title="row.documentName">
                  {{ row.documentName }}
                </div>
              </template>
              <template #action="{ row }">
                <Tag :color="actionColors[row.action]">
                  {{ actionLabels[row.action] ?? row.action }}
                </Tag>
              </template>
              <template #userName="{ row }">
                {{ row.userName || `#${row.userId ?? '-'}` }}
              </template>
              <template #userAgent="{ row }">
                <div
                  class="text-muted-foreground max-w-[320px] truncate text-xs"
                  :title="row.userAgent ?? ''"
                >
                  {{ row.userAgent || '-' }}
                </div>
              </template>
              <template #loading>
                <Spin :spinning="true" size="large" />
              </template>
            </VxeGrid>
          </div>
        </template>
        <Empty
          v-else
          :description="$t('pages.document.accessLog.noPermission')"
        />
      </div>
    </Spin>
  </Page>
</template>
