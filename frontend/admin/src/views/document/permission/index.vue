<script setup lang="ts">
import type { DocumentItem, DocumentStatus } from '@/api/document/model';
import type { VxeGridInstance } from 'vxe-table';

import { onMounted, ref, useTemplateRef } from 'vue';

import { documentPermissionList } from '@/api/document';
import { Page, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { documentStatusTag, errorMessage } from '@/views/document/shared';
import { useDocumentCategories } from '@/views/document/use-document-categories';
import { formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Button, message, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';
import permissionModal from './permission-modal.vue';
import PermissionSearch from './permission-search.vue';

defineOptions({ name: 'DocumentPermission' });

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const { hasAccessByCodes } = useAccess();
const canSet = hasAccessByCodes(['document:permission:set']);

const searchFormRef = ref<InstanceType<typeof PermissionSearch>>();
const { categories, load: loadCategoryTree } = useDocumentCategories();
const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<DocumentItem>({
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        const keyword = String(values.keyword ?? '').trim();
        tableLoading.value = true;
        try {
          return await documentPermissionList({
            categoryId:
              values.categoryId && values.categoryId !== 'ALL'
                ? values.categoryId
                : undefined,
            keyword: keyword || undefined,
            pageNum: page.currentPage,
            pageSize: page.pageSize,
            status: (values.status || undefined) as DocumentStatus | undefined,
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
  id: 'document-permission-index',
});

const tableRef = useTemplateRef<VxeGridInstance<DocumentItem>>('tableRef');
const { query, reload } = useTableQuery(searchFormRef, tableRef);

const documentStatusKeys: Record<string, string> = {
  Archived: 'pages.document.permission.statusArchived',
  Draft: 'pages.document.permission.statusDraft',
  Published: 'pages.document.permission.statusPublished',
};

function documentStatusLabel(status: string) {
  const key = documentStatusKeys[status];
  return key ? t(key) : documentStatusTag(status).label;
}

const [PermissionModal, permissionModalApi] = useVbenModal({
  connectedComponent: permissionModal,
});

async function loadCategories() {
  try {
    await loadCategoryTree();
  } catch (caught) {
    message.error(
      errorMessage(caught, t('pages.document.permission.categoryLoadFailed')),
    );
  }
}

function handleSearchSubmit(data: Record<string, any>) {
  reload(data);
}

function handleSearchReset() {
  reload();
}

function handleSet(record: DocumentItem) {
  permissionModalApi.setData({ document: record });
  permissionModalApi.open();
}

function formatTime(value?: null | string) {
  return formatDateTime(value ?? undefined) || '-';
}

onMounted(() => {
  void loadCategories();
});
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
        <PermissionSearch
          ref="searchFormRef"
          :categories="categories"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        />
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid ref="tableRef" class="pt-0 pb-2" v-bind="gridOptions">
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.document.permission.title') }}
              </div>
            </template>
            <template #name="{ row }">
              <div class="font-medium">{{ row.name }}</div>
              <div class="text-muted-foreground text-xs">{{ row.code }}</div>
            </template>
            <template #ownerName="{ row }">
              {{ row.ownerName || row.ownerId }}
            </template>
            <template #status="{ row }">
              <Tag :color="documentStatusTag(row.status).color">
                {{ documentStatusLabel(row.status) }}
              </Tag>
            </template>
            <template #updateTime="{ row }">
              {{ formatTime(row.updateTime) }}
            </template>
            <template #action="{ row }">
              <Button
                v-if="canSet"
                size="small"
                type="link"
                @click="handleSet(row)"
              >
                {{ $t('pages.document.permission.setPermission') }}
              </Button>
              <span v-else class="text-muted-foreground text-xs">
                {{ $t('pages.document.permission.noPermission') }}
              </span>
            </template>
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>
        </div>
      </div>
    </Spin>

    <PermissionModal @reload="query" />
  </Page>
</template>
