<script setup lang="ts">
import type { DocumentTag } from '@/api/document/model';
import type { VxeGridInstance } from 'vxe-table';

import { h, ref, useTemplateRef } from 'vue';

import { documentTagList, documentTagRemove } from '@/api/document';
import { Page, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { errorMessage } from '@/views/document/shared';
import { PlusOutlined } from '@antdv-next/icons';
import { formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Button, message, Popconfirm, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';
import tagModal from './tag-modal.vue';
import TagSearch from './tag-search.vue';

defineOptions({ name: 'DocumentTag' });

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const { hasAccessByCodes } = useAccess();
const canAdd = hasAccessByCodes(['document:tag:add']);
const canEdit = hasAccessByCodes(['document:tag:edit']);
const canRemove = hasAccessByCodes(['document:tag:remove']);

const searchFormRef = ref<InstanceType<typeof TagSearch>>();
const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<DocumentTag>({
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
          return await documentTagList({
            keyword: String(values.keyword ?? '').trim() || undefined,
            pageNum: page.currentPage,
            pageSize: page.pageSize,
          });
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
  id: 'document-tag-index',
});

const tableRef = useTemplateRef<VxeGridInstance<DocumentTag>>('tableRef');
const { query, reload } = useTableQuery(searchFormRef, tableRef);

const [TagModal, tagModalApi] = useVbenModal({
  connectedComponent: tagModal,
});

function handleAdd() {
  tagModalApi.setData({ record: null });
  tagModalApi.open();
}

function handleEdit(record: DocumentTag) {
  tagModalApi.setData({ record });
  tagModalApi.open();
}

async function handleRemove(record: DocumentTag) {
  try {
    await documentTagRemove(record.id);
    message.success(t('pages.document.tag.deleted'));
    await query();
  } catch (caught) {
    message.error(errorMessage(caught, t('pages.document.tag.deleteFailed')));
  }
}

function handleSearchSubmit(data: Record<string, any>) {
  reload(data);
}

function handleSearchReset() {
  reload();
}

function formatTime(value?: null | string) {
  return formatDateTime(value ?? undefined) || '-';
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
        <TagSearch
          ref="searchFormRef"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        >
          <template #toolbar>
            <Button
              v-if="canAdd"
              :icon="h(PlusOutlined)"
              type="primary"
              @click="handleAdd"
            >
              {{ $t('pages.document.tag.addTag') }}
            </Button>
          </template>
        </TagSearch>
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid ref="tableRef" class="pt-0 pb-2" v-bind="gridOptions">
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.document.tag.title') }}
              </div>
            </template>
            <template #name="{ row }">
              <span class="font-medium">{{ row.name }}</span>
            </template>
            <template #color="{ row }">
              <span class="inline-flex items-center gap-2">
                <span
                  class="inline-block size-4 rounded border"
                  :style="{ backgroundColor: row.color }"
                />
                {{ row.color }}
              </span>
            </template>
            <template #createTime="{ row }">
              {{ formatTime(row.createTime) }}
            </template>
            <template #updateTime="{ row }">
              {{ formatTime(row.updateTime) }}
            </template>
            <template #action="{ row }">
              <Space size="small">
                <Button
                  v-if="canEdit"
                  size="small"
                  type="link"
                  @click="handleEdit(row)"
                >
                  {{ $t('pages.common.edit') }}
                </Button>
                <Popconfirm
                  v-if="canRemove"
                  :title="$t('pages.document.tag.deleteConfirm')"
                  @confirm="handleRemove(row)"
                >
                  <Button danger size="small" type="link">
                    {{ $t('pages.common.delete') }}
                  </Button>
                </Popconfirm>
              </Space>
            </template>
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>
        </div>
      </div>
    </Spin>
    <TagModal @reload="query" />
  </Page>
</template>
