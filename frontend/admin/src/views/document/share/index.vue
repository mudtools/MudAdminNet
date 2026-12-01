<script setup lang="ts">
import type {
  ComputedDocumentShareStatus,
  DocumentCategory,
  DocumentShare,
} from '@/api/document/model';

import { onBeforeUnmount, onMounted, reactive, ref } from 'vue';

import {
  documentCategoryTree,
  documentShareCancel,
  documentShareList,
  documentShareRemove,
} from '@/api/document';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import {
  buildCategoryTree,
  categorySelectOptions,
  errorMessage,
  getShareState,
  maskShareCode,
  shareStatusMeta,
} from '@/views/document/shared';
import { formatDateTime } from '@mud/foundation';
import {
  Alert,
  Button,
  Empty,
  Input,
  message,
  Popconfirm,
  Select,
  Space,
  Spin,
  Table,
  Tag,
  TreeSelect,
} from 'antdv-next';

defineOptions({ name: 'DocumentShare' });

const { hasAccessByCodes } = useAccess();
const canCancel = hasAccessByCodes(['document:share:cancel']);
const canRemove = hasAccessByCodes(['document:share:remove']);

const rows = ref<DocumentShare[]>([]);
const categories = ref<DocumentCategory[]>([]);
const loading = ref(false);
const error = ref('');
const now = ref(Date.now());
let timer: number | undefined;

const filters = reactive({
  categoryId: 'ALL',
  documentName: '',
  shareCode: '',
  status: null as ComputedDocumentShareStatus | null,
});
const page = reactive({ pageNum: 1, pageSize: 20, total: 0 });

const columns = [
  {
    title: '文档',
    dataIndex: 'documentName',
    key: 'documentName',
    minWidth: 200,
  },
  { title: '分类', dataIndex: 'categoryName', key: 'categoryName', width: 130 },
  {
    title: '分享人',
    dataIndex: 'createByName',
    key: 'createByName',
    width: 120,
  },
  { title: '分享码', dataIndex: 'shareCode', key: 'shareCode', width: 150 },
  { title: '链接', key: 'link', width: 120 },
  { title: '提取码', key: 'password', width: 90 },
  { title: '访问次数', key: 'visitCount', width: 110 },
  { title: '过期时间', dataIndex: 'expireTime', key: 'expireTime', width: 170 },
  { title: '状态', key: 'status', width: 110 },
  { title: '操作', key: 'action', width: 140 },
];

function shareState(record: DocumentShare) {
  return getShareState(record, now.value);
}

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
    now.value = Date.now();
    const result = await documentShareList({
      categoryId: filters.categoryId === 'ALL' ? undefined : filters.categoryId,
      documentName: filters.documentName.trim() || undefined,
      pageNum: page.pageNum,
      pageSize: page.pageSize,
      shareCode: filters.shareCode.trim() || undefined,
      status: filters.status || undefined,
    });
    rows.value = result?.rows ?? [];
    page.total = Number(result?.total ?? 0);
    if (rows.value.length === 0 && page.pageNum > 1) {
      page.pageNum -= 1;
      await load();
    }
  } catch (caught) {
    error.value = errorMessage(caught, '分享列表加载失败');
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
  filters.documentName = '';
  filters.shareCode = '';
  filters.status = null;
  handleSearch();
}

function handleTableChange(pagination: {
  current?: number;
  pageSize?: number;
}) {
  page.pageNum = pagination.current ?? 1;
  page.pageSize = pagination.pageSize ?? 20;
  void load();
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
    await load();
  } catch (caught) {
    message.error(errorMessage(caught, '取消分享失败'));
  }
}

async function handleRemove(record: DocumentShare) {
  try {
    await documentShareRemove(record.id);
    message.success('分享记录已删除');
    await load();
  } catch (caught) {
    message.error(errorMessage(caught, '删除分享失败'));
  }
}

function formatTime(value?: null | string) {
  return formatDateTime(value ?? undefined) || '长期有效';
}

onMounted(() => {
  void loadCategories();
  void load();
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
    <div class="flex h-full flex-col gap-3">
      <div class="bg-card flex flex-wrap items-center gap-3 rounded-lg p-4">
        <Input
          v-model:value="filters.documentName"
          allow-clear
          placeholder="文档名称"
          style="width: 200px"
          @press-enter="handleSearch"
        />
        <Input
          v-model:value="filters.shareCode"
          allow-clear
          placeholder="分享码"
          style="width: 220px"
          @press-enter="handleSearch"
        />
        <TreeSelect
          v-model:value="filters.categoryId"
          class="w-48"
          :tree-data="[
            { label: '全部分类', value: 'ALL' },
            ...categorySelectOptions(categories),
          ]"
          tree-default-expand-all
        />
        <Select
          v-model:value="filters.status"
          class="w-32"
          allow-clear
          placeholder="全部状态"
          :options="[
            { label: '有效', value: 'Active' },
            { label: '已取消', value: 'Cancelled' },
            { label: '已过期', value: 'Expired' },
            { label: '已达上限', value: 'LimitReached' },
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
              <template v-if="column.key === 'documentName'">
                <div class="font-medium">{{ record.documentName }}</div>
                <div class="text-muted-foreground text-xs">
                  创建于 {{ formatTime(record.createTime) }}
                </div>
              </template>
              <template v-else-if="column.key === 'categoryName'">
                {{ record.categoryName || '-' }}
              </template>
              <template v-else-if="column.key === 'createByName'">
                {{ record.createByName || '-' }}
              </template>
              <template v-else-if="column.key === 'shareCode'">
                <span class="font-mono">{{
                  maskShareCode(record.shareCode)
                }}</span>
              </template>
              <template v-else-if="column.key === 'link'">
                <Button size="small" type="link" @click="handleCopyLink(record)"
                  >复制链接</Button
                >
              </template>
              <template v-else-if="column.key === 'password'">
                <Tag :color="record.hasPassword ? 'orange' : 'default'">
                  {{ record.hasPassword ? '已设置' : '无' }}
                </Tag>
              </template>
              <template v-else-if="column.key === 'visitCount'">
                {{ record.visitCount
                }}<span v-if="record.maxVisit"> / {{ record.maxVisit }}</span>
              </template>
              <template v-else-if="column.key === 'expireTime'">
                {{ formatTime(record.expireTime) }}
              </template>
              <template v-else-if="column.key === 'status'">
                <Tag :color="shareStatusMeta[shareState(record)].color">
                  {{ shareStatusMeta[shareState(record)].label }}
                </Tag>
              </template>
              <template v-else-if="column.key === 'action'">
                <Space size="small">
                  <Popconfirm
                    v-if="canCancel && shareState(record) === 'Active'"
                    title="取消后匿名链接将立即失效，确认继续？"
                    @confirm="handleCancel(record)"
                  >
                    <Button size="small" type="link">取消</Button>
                  </Popconfirm>
                  <Popconfirm
                    v-if="canRemove"
                    title="确认删除该分享记录？"
                    @confirm="handleRemove(record)"
                  >
                    <Button danger size="small" type="link">删除</Button>
                  </Popconfirm>
                </Space>
              </template>
            </template>
          </Table>
          <Empty
            v-if="!loading && rows.length === 0"
            description="暂无分享记录"
          />
        </Spin>
      </div>
    </div>
  </Page>
</template>
