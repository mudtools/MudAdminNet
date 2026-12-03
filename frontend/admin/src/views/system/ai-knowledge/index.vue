<script setup lang="ts">
import type { AiKnowledge } from '@/api/ai/knowledge/model';
import type { TablePaginationConfig } from 'antdv-next';

import { onMounted, reactive, ref } from 'vue';

import {
  aiKnowledgeChangeStatus,
  aiKnowledgeList,
  aiKnowledgeRemove,
} from '@/api/ai/knowledge';
import { Page, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { formatDateTime } from '@mud/foundation';
import {
  Alert,
  Button,
  Input,
  message,
  Popconfirm,
  Select,
  Space,
  Spin,
  Switch,
  Table,
  Tag,
} from 'antdv-next';

import KnowledgeDetailDrawer from './knowledge-detail-drawer.vue';
import KnowledgeFormModal from './knowledge-form-modal.vue';
import KnowledgeGrantsModalComponent from './knowledge-grants-modal.vue';

const { hasAccessByCodes } = useAccess();
const canAdd = hasAccessByCodes(['ai:knowledge:add']);
const canEdit = hasAccessByCodes(['ai:knowledge:edit']);
const canChangeStatus = hasAccessByCodes(['ai:knowledge:status']);
const canRemove = hasAccessByCodes(['ai:knowledge:remove']);
const canManageDocuments = hasAccessByCodes(['ai:knowledge:document:list']);
const canSetPermission = hasAccessByCodes(['ai:knowledge:permission:set']);

const [KnowledgeGrantsModal, grantsModalApi] = useVbenModal({
  connectedComponent: KnowledgeGrantsModalComponent,
});

function handleGrants(record: AiKnowledge) {
  grantsModalApi.setData({ record }).open();
}

const rows = ref<AiKnowledge[]>([]);
const loading = ref(false);
const error = ref('');
const statusSavingId = ref<null | number | string>(null);
const formOpen = ref(false);
const editing = ref<AiKnowledge | null>(null);
const detailOpen = ref(false);
const selected = ref<AiKnowledge | null>(null);
const filters = reactive({
  keyword: '',
  name: '',
  status: null as null | string,
});
const page = reactive({ pageNum: 1, pageSize: 20, total: 0 });

const columns = [
  { title: '知识库', dataIndex: 'name', key: 'name', minWidth: 180 },
  {
    title: 'Embedding 模型',
    dataIndex: 'embeddingModelName',
    key: 'model',
    minWidth: 180,
  },
  { title: '文档', key: 'documents', width: 120 },
  { title: '状态', key: 'status', width: 100 },
  { title: '引用', key: 'referenced', width: 90 },
  { title: '更新时间', dataIndex: 'updateTime', key: 'updateTime', width: 170 },
  { title: '操作', key: 'action', width: 210 },
];

async function load() {
  loading.value = true;
  error.value = '';
  try {
    const result = await aiKnowledgeList({
      pageNum: page.pageNum,
      pageSize: page.pageSize,
      keyword: filters.keyword.trim() || undefined,
      name: filters.name.trim() || undefined,
      status: filters.status || undefined,
    });
    rows.value = result?.rows ?? [];
    page.total = Number(result?.total ?? 0);
    if (rows.value.length === 0 && page.pageNum > 1) {
      page.pageNum--;
      await load();
    }
  } catch (caught) {
    error.value =
      caught instanceof Error ? caught.message : '知识库列表加载失败';
  } finally {
    loading.value = false;
  }
}

function handleSearch() {
  page.pageNum = 1;
  void load();
}

function handleReset() {
  filters.keyword = '';
  filters.name = '';
  filters.status = null;
  handleSearch();
}

function handleAdd() {
  editing.value = null;
  formOpen.value = true;
}

function handleEdit(record: AiKnowledge) {
  editing.value = record;
  formOpen.value = true;
}

function handleManage(record: AiKnowledge) {
  selected.value = record;
  detailOpen.value = true;
}

async function handleChangeStatus(checked: boolean, record: AiKnowledge) {
  statusSavingId.value = record.id;
  try {
    await aiKnowledgeChangeStatus(record.id, checked, record.version ?? 1);
    await load();
    if (selected.value?.id === record.id) {
      selected.value =
        rows.value.find((item) => item.id === record.id) ?? selected.value;
    }
    message.success(checked ? '知识库已启用' : '知识库已停用');
  } catch (caught) {
    message.error(caught instanceof Error ? caught.message : '状态更新失败');
  } finally {
    statusSavingId.value = null;
  }
}

async function handleRemove(record: AiKnowledge) {
  try {
    await aiKnowledgeRemove(record.id, record.version ?? 1);
    message.success('知识库已删除');
    await load();
  } catch (caught) {
    message.error(caught instanceof Error ? caught.message : '知识库删除失败');
  }
}

function handleTableChange(pagination: TablePaginationConfig) {
  page.pageNum = pagination.current ?? 1;
  page.pageSize = pagination.pageSize ?? 20;
  void load();
}

function formatTime(value?: null | string) {
  return formatDateTime(value ?? undefined) || '-';
}

onMounted(load);
</script>

<template>
  <Page :auto-content-height="true">
    <div class="flex h-full flex-col gap-3">
      <div class="bg-card rounded-lg p-4">
        <div class="flex flex-wrap items-center gap-3">
          <Input
            v-model:value="filters.name"
            allow-clear
            placeholder="知识库名称"
            style="width: 180px"
            @press-enter="handleSearch"
          />
          <Input
            v-model:value="filters.keyword"
            allow-clear
            placeholder="名称或描述关键词"
            style="width: 220px"
            @press-enter="handleSearch"
          />
          <Select
            v-model:value="filters.status"
            allow-clear
            placeholder="全部状态"
            style="width: 130px"
            :options="[
              { label: '启用', value: '0' },
              { label: '停用', value: '1' },
            ]"
          />
          <Space>
            <Button type="primary" @click="handleSearch">查询</Button>
            <Button @click="handleReset">重置</Button>
          </Space>
          <Button
            v-if="canAdd"
            class="ml-auto"
            type="primary"
            @click="handleAdd"
          >
            新增知识库
          </Button>
        </div>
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
                <div
                  v-if="record.description"
                  class="text-muted-foreground max-w-[360px] truncate text-xs"
                  :title="record.description"
                >
                  {{ record.description }}
                </div>
              </template>
              <template v-else-if="column.key === 'model'">
                <div>{{ record.embeddingModelName }}</div>
                <div class="text-muted-foreground text-xs">
                  {{ record.embeddingModelKey }} ·
                  {{ record.embeddingDimension }} 维
                </div>
              </template>
              <template v-else-if="column.key === 'documents'">
                <Tag color="green">{{ record.readyDocumentCount }} 就绪</Tag>
                <span class="ml-1 text-xs"
                  >/ {{ record.documentCount }} 总数</span
                >
              </template>
              <template v-else-if="column.key === 'status'">
                <Switch
                  :checked="record.status === '0'"
                  :disabled="!canChangeStatus"
                  :loading="statusSavingId === record.id"
                  checked-children="启用"
                  un-checked-children="停用"
                  @change="
                    (checked: boolean) => handleChangeStatus(checked, record)
                  "
                />
              </template>
              <template v-else-if="column.key === 'referenced'">
                <Tag v-if="record.isReferenced" color="purple">已绑定</Tag>
                <span v-else class="text-muted-foreground text-sm">未绑定</span>
              </template>
              <template v-else-if="column.key === 'updateTime'">
                {{ formatTime(record.updateTime) }}
              </template>
              <template v-else-if="column.key === 'action'">
                <Space size="small">
                  <Button
                    v-if="canManageDocuments"
                    size="small"
                    type="link"
                    @click="handleManage(record)"
                  >
                    文档
                  </Button>
                  <Button
                    v-if="canSetPermission"
                    size="small"
                    type="link"
                    @click="handleGrants(record)"
                  >
                    授权
                  </Button>
                  <Button
                    v-if="canEdit"
                    size="small"
                    type="link"
                    @click="handleEdit(record)"
                  >
                    编辑
                  </Button>
                  <Popconfirm
                    :title="
                      record.isReferenced
                        ? '该知识库已被智能体引用，解除引用后才能删除。'
                        : '确认删除该知识库及其全部文档？'
                    "
                    :disabled="record.isReferenced"
                    @confirm="handleRemove(record)"
                  >
                    <Button
                      v-if="canRemove"
                      danger
                      :disabled="record.isReferenced"
                      size="small"
                      type="link"
                    >
                      删除
                    </Button>
                  </Popconfirm>
                </Space>
              </template>
            </template>
          </Table>
        </Spin>
      </div>
    </div>

    <KnowledgeFormModal
      v-model:open="formOpen"
      :record="editing"
      @reload="load"
    />
    <KnowledgeDetailDrawer
      v-if="selected"
      v-model:open="detailOpen"
      :knowledge="selected"
      @reload="load"
    />
    <KnowledgeGrantsModal @reload="load" />
  </Page>
</template>
