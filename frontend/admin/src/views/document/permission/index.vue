<script setup lang="ts">
import type {
  DocumentCategory,
  DocumentItem,
  DocumentStatus,
} from '@/api/document/model';
import type { VxeGridInstance, VxeGridProps } from 'vxe-table';

import { computed, onMounted, ref, useTemplateRef } from 'vue';

import { documentCategoryTree, documentPermissionList } from '@/api/document';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import {
  buildCategoryTree,
  categorySelectOptions,
  documentStatusTag,
  errorMessage,
} from '@/views/document/shared';
import { formatDateTime } from '@mud/foundation';
import { Button, message, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import PermissionModal from './permission-modal.vue';
import PermissionSearch from './permission-search.vue';

defineOptions({ name: 'DocumentPermission' });

const { hasAccessByCodes } = useAccess();
const canSet = hasAccessByCodes(['document:permission:set']);

const searchFormRef = ref<InstanceType<typeof PermissionSearch>>();
const categories = ref<DocumentCategory[]>([]);
const tableLoading = ref(false);
const modalOpen = ref(false);
const selected = ref<DocumentItem | null>(null);

const categoryOptions = computed(() => categorySelectOptions(categories.value));

const columns: VxeGridProps['columns'] = [
  {
    field: 'name',
    title: '文档名称',
    minWidth: 220,
    align: 'left',
    slots: { default: 'name' },
  },
  { field: 'code', title: '业务编号', width: 150 },
  { field: 'categoryName', title: '分类', width: 140 },
  {
    field: 'ownerName',
    title: '所有者',
    width: 120,
    slots: { default: 'ownerName' },
  },
  {
    field: 'status',
    title: '状态',
    width: 100,
    slots: { default: 'status' },
    resizable: false,
  },
  {
    field: 'updateTime',
    title: '更新时间',
    width: 170,
    slots: { default: 'updateTime' },
  },
  {
    field: 'action',
    title: '操作',
    width: 'auto',
    fixed: 'right',
    resizable: false,
    slots: { default: 'action' },
  },
];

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

async function loadCategories() {
  try {
    categories.value = buildCategoryTree((await documentCategoryTree()) ?? []);
  } catch (caught) {
    message.error(errorMessage(caught, '分类加载失败'));
  }
}

function handleSearchSubmit(data: Record<string, any>) {
  reload(data);
}

function handleSearchReset() {
  reload();
}

function handleSet(record: DocumentItem) {
  selected.value = record;
  modalOpen.value = true;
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
          :category-options="categoryOptions"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        />
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid ref="tableRef" class="pt-0 pb-2" v-bind="gridOptions">
            <template #toolbar-left>
              <div class="text-[16px] font-medium">文档权限</div>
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
                {{ documentStatusTag(row.status).label }}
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
                设置权限
              </Button>
              <span v-else class="text-muted-foreground text-xs">无权限</span>
            </template>
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>
        </div>
      </div>
    </Spin>

    <PermissionModal
      v-model:open="modalOpen"
      :document="selected"
      @saved="query"
    />
  </Page>
</template>
