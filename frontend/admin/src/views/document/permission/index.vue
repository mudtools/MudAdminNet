<script setup lang="ts">
import type {
  DocumentCategory,
  DocumentItem,
  DocumentStatus,
} from '@/api/document/model';

import { onMounted, reactive, ref } from 'vue';

import { documentCategoryTree, documentPermissionList } from '@/api/document';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import {
  buildCategoryTree,
  categorySelectOptions,
  documentStatusMeta,
  errorMessage,
} from '@/views/document/shared';
import { formatDateTime } from '@mud/foundation';
import {
  Alert,
  Button,
  Empty,
  Input,
  Select,
  Space,
  Spin,
  Table,
  Tag,
  TreeSelect,
} from 'antdv-next';

import PermissionModal from './permission-modal.vue';

defineOptions({ name: 'DocumentPermission' });

const { hasAccessByCodes } = useAccess();
const canSet = hasAccessByCodes(['document:permission:set']);
const rows = ref<DocumentItem[]>([]);
const categories = ref<DocumentCategory[]>([]);
const loading = ref(false);
const error = ref('');
const modalOpen = ref(false);
const selected = ref<DocumentItem | null>(null);
const filters = reactive({
  categoryId: 'ALL',
  keyword: '',
  status: null as DocumentStatus | null,
});
const page = reactive({ pageNum: 1, pageSize: 20, total: 0 });

const columns = [
  { title: '文档名称', dataIndex: 'name', key: 'name', minWidth: 220 },
  { title: '业务编号', dataIndex: 'code', key: 'code', width: 150 },
  { title: '分类', dataIndex: 'categoryName', key: 'categoryName', width: 140 },
  { title: '所有者', dataIndex: 'ownerName', key: 'ownerName', width: 120 },
  { title: '状态', dataIndex: 'status', key: 'status', width: 100 },
  { title: '更新时间', dataIndex: 'updateTime', key: 'updateTime', width: 170 },
  { title: '操作', key: 'action', width: 120 },
];

async function loadCategories() {
  try {
    categories.value = buildCategoryTree((await documentCategoryTree()) ?? []);
  } catch (caught) {
    error.value = errorMessage(caught, '分类加载失败');
  }
}

async function load() {
  loading.value = true;
  error.value = '';
  try {
    const result = await documentPermissionList({
      categoryId: filters.categoryId === 'ALL' ? undefined : filters.categoryId,
      keyword: filters.keyword.trim() || undefined,
      pageNum: page.pageNum,
      pageSize: page.pageSize,
      status: filters.status || undefined,
    });
    rows.value = result?.rows ?? [];
    page.total = Number(result?.total ?? 0);
    if (rows.value.length === 0 && page.pageNum > 1) {
      page.pageNum -= 1;
      await load();
    }
  } catch (caught) {
    error.value = errorMessage(caught, '权限文档列表加载失败');
  } finally {
    loading.value = false;
  }
}

function handleSearch() {
  page.pageNum = 1;
  void load();
}

function handleReset() {
  filters.categoryId = 'ALL';
  filters.keyword = '';
  filters.status = null;
  handleSearch();
}

function handleSet(record: DocumentItem) {
  selected.value = record;
  modalOpen.value = true;
}

function handleTableChange(pagination: {
  current?: number;
  pageSize?: number;
}) {
  page.pageNum = pagination.current ?? 1;
  page.pageSize = pagination.pageSize ?? 20;
  void load();
}

function formatTime(value?: null | string) {
  return formatDateTime(value ?? undefined) || '-';
}

onMounted(() => {
  void loadCategories();
  void load();
});
</script>

<template>
  <Page :auto-content-height="true">
    <div class="flex h-full flex-col gap-3">
      <div class="bg-card flex flex-wrap items-center gap-3 rounded-lg p-4">
        <Input
          v-model:value="filters.keyword"
          allow-clear
          placeholder="文档名称或编号"
          style="width: 220px"
          @press-enter="handleSearch"
        />
        <TreeSelect
          v-model:value="filters.categoryId"
          class="w-52"
          :tree-data="[
            { label: '全部分类', value: 'ALL' },
            ...categorySelectOptions(categories),
          ]"
          tree-default-expand-all
        />
        <Select
          v-model:value="filters.status"
          allow-clear
          class="w-32"
          placeholder="全部状态"
          :options="[
            { label: '草稿', value: 'Draft' },
            { label: '已发布', value: 'Published' },
            { label: '已归档', value: 'Archived' },
          ]"
        />
        <Space>
          <Button type="primary" @click="handleSearch">查询</Button>
          <Button @click="handleReset">重置</Button>
        </Space>
      </div>

      <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg p-3">
        <Alert
          v-if="error"
          class="mb-3"
          :message="error"
          type="error"
          show-icon
        />
        <Spin :spinning="loading">
          <Table
            :columns="columns"
            :data-source="rows"
            :loading="loading"
            :pagination="{
              current: page.pageNum,
              pageSize: page.pageSize,
              total: page.total,
              showSizeChanger: true,
              showTotal: (total: number) => `共 ${total} 条`,
            }"
            row-key="id"
            size="small"
            @change="handleTableChange"
          >
            <template #bodyCell="{ column, record }">
              <template v-if="column.key === 'name'">
                <div class="font-medium">{{ record.name }}</div>
                <div class="text-muted-foreground text-xs">
                  {{ record.code }}
                </div>
              </template>
              <template v-else-if="column.key === 'categoryName'">
                {{ record.categoryName || '-' }}
              </template>
              <template v-else-if="column.key === 'ownerName'">
                {{ record.ownerName || record.ownerId }}
              </template>
              <template v-else-if="column.key === 'status'">
                <Tag :color="documentStatusMeta[record.status].color">
                  {{ documentStatusMeta[record.status].label }}
                </Tag>
              </template>
              <template v-else-if="column.key === 'updateTime'">
                {{ formatTime(record.updateTime) }}
              </template>
              <template v-else-if="column.key === 'action'">
                <Button
                  v-if="canSet"
                  size="small"
                  type="link"
                  @click="handleSet(record)"
                >
                  设置权限
                </Button>
                <span v-else class="text-muted-foreground text-xs">无权限</span>
              </template>
            </template>
          </Table>
          <Empty
            v-if="!loading && rows.length === 0"
            description="暂无可管理文档"
          />
        </Spin>
      </div>
    </div>

    <PermissionModal
      v-model:open="modalOpen"
      :document="selected"
      @saved="load"
    />
  </Page>
</template>
