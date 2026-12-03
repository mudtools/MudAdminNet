<script setup lang="ts">
import type {
  ComputedDocumentShareStatus,
  DocumentCategory,
  DocumentShare,
} from '@/api/document/model';
import type { VxeGridInstance, VxeGridProps } from 'vxe-table';

import { computed, onBeforeUnmount, onMounted, ref, useTemplateRef } from 'vue';

import {
  documentCategoryTree,
  documentShareCancel,
  documentShareList,
  documentShareRemove,
} from '@/api/document';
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
  errorMessage,
  getShareState,
  maskShareCode,
  shareStatusMeta,
} from '@/views/document/shared';
import { formatDateTime } from '@mud/foundation';
import { Button, message, Popconfirm, Space, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import ShareSearch from './share-search.vue';

defineOptions({ name: 'DocumentShare' });

const { hasAccessByCodes } = useAccess();
const canCancel = hasAccessByCodes(['document:share:cancel']);
const canRemove = hasAccessByCodes(['document:share:remove']);

const searchFormRef = ref<InstanceType<typeof ShareSearch>>();
const categories = ref<DocumentCategory[]>([]);
const tableLoading = ref(false);
const now = ref(Date.now());
let timer: number | undefined;

const categoryOptions = computed(() => categorySelectOptions(categories.value));

const columns: VxeGridProps['columns'] = [
  {
    field: 'documentName',
    title: '文档',
    minWidth: 200,
    align: 'left',
    slots: { default: 'documentName' },
  },
  { field: 'categoryName', title: '分类', width: 130 },
  {
    field: 'createByName',
    title: '分享人',
    width: 120,
    slots: { default: 'createByName' },
  },
  {
    field: 'shareCode',
    title: '分享码',
    width: 150,
    slots: { default: 'shareCode' },
  },
  {
    field: 'link',
    title: '链接',
    width: 120,
    slots: { default: 'link' },
    resizable: false,
  },
  {
    field: 'password',
    title: '提取码',
    width: 90,
    slots: { default: 'password' },
    resizable: false,
  },
  {
    field: 'visitCount',
    title: '访问次数',
    width: 110,
    slots: { default: 'visitCount' },
    resizable: false,
  },
  {
    field: 'expireTime',
    title: '过期时间',
    width: 170,
    slots: { default: 'expireTime' },
  },
  {
    field: 'status',
    title: '状态',
    width: 110,
    slots: { default: 'status' },
    resizable: false,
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

const gridOptions = withDefaultVxeGridOptions<DocumentShare>({
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        now.value = Date.now();
        tableLoading.value = true;
        try {
          return await documentShareList({
            categoryId:
              values.categoryId && values.categoryId !== 'ALL'
                ? values.categoryId
                : undefined,
            documentName: String(values.documentName ?? '').trim() || undefined,
            pageNum: page.currentPage,
            pageSize: page.pageSize,
            shareCode: String(values.shareCode ?? '').trim() || undefined,
            status: (values.status || undefined) as
              ComputedDocumentShareStatus | undefined,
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
  id: 'document-share-index',
});

const tableRef = useTemplateRef<VxeGridInstance<DocumentShare>>('tableRef');
const { query, reload } = useTableQuery(searchFormRef, tableRef);

function shareState(record: DocumentShare) {
  return getShareState(record, now.value);
}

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

async function handleCopyLink(record: DocumentShare) {
  try {
    const url = new URL(window.location.href);
    url.hash = `/s/${record.shareCode}`;
    url.search = '';
    await navigator.clipboard.writeText(url.toString());
    message.success('分享链接已复制');
  } catch (caught) {
    message.error(errorMessage(caught, '复制分享链接失败'));
  }
}

async function handleCancel(record: DocumentShare) {
  try {
    await documentShareCancel(record.id, record.version);
    message.success('分享已取消');
    await query();
  } catch (caught) {
    message.error(errorMessage(caught, '取消分享失败'));
  }
}

async function handleRemove(record: DocumentShare) {
  try {
    await documentShareRemove(record.id);
    message.success('分享记录已删除');
    await query();
  } catch (caught) {
    message.error(errorMessage(caught, '删除分享失败'));
  }
}

function formatTime(value?: null | string) {
  return formatDateTime(value ?? undefined) || '长期有效';
}

onMounted(() => {
  void loadCategories();
  timer = window.setInterval(() => {
    now.value = Date.now();
  }, 60_000);
});

onBeforeUnmount(() => {
  if (timer) {
    window.clearInterval(timer);
  }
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
        <ShareSearch
          ref="searchFormRef"
          :category-options="categoryOptions"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        />
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid ref="tableRef" class="pt-0 pb-2" v-bind="gridOptions">
            <template #toolbar-left>
              <div class="text-[16px] font-medium">分享记录</div>
            </template>
            <template #documentName="{ row }">
              <div class="font-medium">{{ row.documentName }}</div>
              <div class="text-muted-foreground text-xs">
                创建于 {{ formatTime(row.createTime) }}
              </div>
            </template>
            <template #createByName="{ row }">
              {{ row.createByName || '-' }}
            </template>
            <template #shareCode="{ row }">
              <span class="font-mono">{{ maskShareCode(row.shareCode) }}</span>
            </template>
            <template #link="{ row }">
              <Button size="small" type="link" @click="handleCopyLink(row)">
                复制链接
              </Button>
            </template>
            <template #password="{ row }">
              <Tag :color="row.hasPassword ? 'orange' : 'default'">
                {{ row.hasPassword ? '已设置' : '无' }}
              </Tag>
            </template>
            <template #visitCount="{ row }">
              {{ row.visitCount
              }}<span v-if="row.maxVisit"> / {{ row.maxVisit }}</span>
            </template>
            <template #expireTime="{ row }">
              {{ formatTime(row.expireTime) }}
            </template>
            <template #status="{ row }">
              <Tag :color="shareStatusMeta[shareState(row)].color">
                {{ shareStatusMeta[shareState(row)].label }}
              </Tag>
            </template>
            <template #action="{ row }">
              <Space size="small">
                <Popconfirm
                  v-if="canCancel && shareState(row) === 'Active'"
                  title="取消后匿名链接将立即失效，确认继续？"
                  @confirm="handleCancel(row)"
                >
                  <Button size="small" type="link">取消</Button>
                </Popconfirm>
                <Popconfirm
                  v-if="canRemove"
                  title="确认删除该分享记录？"
                  @confirm="handleRemove(row)"
                >
                  <Button danger size="small" type="link">删除</Button>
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
  </Page>
</template>
