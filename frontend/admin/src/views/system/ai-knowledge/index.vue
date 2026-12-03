<script setup lang="ts">
import type { AiKnowledge } from '@/api/ai/knowledge/model';
import type { VxeGridInstance } from 'vxe-table';

import { h, ref, useTemplateRef } from 'vue';

import {
  aiKnowledgeChangeStatus,
  aiKnowledgeList,
  aiKnowledgeRemove,
} from '@/api/ai/knowledge';
import { Page, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { PlusOutlined } from '@antdv-next/icons';
import {
  Button,
  message,
  Popconfirm,
  Space,
  Spin,
  Switch,
  Tag,
} from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';
import KnowledgeDetailDrawer from './knowledge-detail-drawer.vue';
import KnowledgeFormModal from './knowledge-form-modal.vue';
import KnowledgeGrantsModalComponent from './knowledge-grants-modal.vue';
import KnowledgeSearchForm from './knowledge-search.vue';

defineOptions({ name: 'SystemAiKnowledge' });

const { hasAccessByCodes } = useAccess();
const canChangeStatus = hasAccessByCodes(['ai:knowledge:status']);

const [KnowledgeGrantsModal, grantsModalApi] = useVbenModal({
  connectedComponent: KnowledgeGrantsModalComponent,
});

function handleGrants(record: AiKnowledge) {
  grantsModalApi.setData({ record }).open();
}

const statusSavingId = ref<null | number | string>(null);
const formOpen = ref(false);
const editing = ref<AiKnowledge | null>(null);
const detailOpen = ref(false);
const selected = ref<AiKnowledge | null>(null);
const tableLoading = ref(false);

const searchFormRef = ref<InstanceType<typeof KnowledgeSearchForm>>();
const tableRef = useTemplateRef<VxeGridInstance<AiKnowledge>>('tableRef');

const gridOptions = withDefaultVxeGridOptions<AiKnowledge>({
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: { pageSize: 20 },
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        tableLoading.value = true;
        try {
          return await aiKnowledgeList({
            pageNum: page.currentPage,
            pageSize: page.pageSize,
            ...values,
          });
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: { keyField: 'id' },
  id: 'system-ai-knowledge-index',
  toolbarConfig: {
    slots: { buttons: 'toolbar-left' },
  },
});

const { query, reload } = useTableQuery(searchFormRef, tableRef);

function handleSearchSubmit(data: Record<string, any>) {
  reload(data);
}

function handleSearchReset() {
  reload();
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
    await query();
    // 文档抽屉若正打开该知识库，同步其状态避免展示旧值
    if (selected.value?.id === record.id) {
      selected.value = { ...selected.value, status: checked ? '0' : '1' };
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
    await query();
  } catch (caught) {
    message.error(caught instanceof Error ? caught.message : '知识库删除失败');
  }
}
</script>

<template>
  <Page :auto-content-height="true">
    <Spin
      :delay="300"
      size="large"
      :spinning="tableLoading"
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
    >
      <div class="flex h-full flex-col gap-3">
        <KnowledgeSearchForm
          ref="searchFormRef"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        >
          <template #toolbar>
            <Button
              v-access:code="['ai:knowledge:add']"
              :icon="h(PlusOutlined)"
              type="primary"
              @click="handleAdd"
            >
              新增知识库
            </Button>
          </template>
        </KnowledgeSearchForm>

        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid ref="tableRef" class="pt-0 pb-2" v-bind="gridOptions">
            <template #toolbar-left>
              <div class="text-[16px] font-medium">知识库</div>
            </template>
            <template #name="{ row }">
              <div class="font-medium">{{ row.name }}</div>
              <div
                v-if="row.description"
                class="text-muted-foreground max-w-[360px] truncate text-xs"
                :title="row.description"
              >
                {{ row.description }}
              </div>
            </template>
            <template #model="{ row }">
              <div>{{ row.embeddingModelName }}</div>
              <div class="text-muted-foreground text-xs">
                {{ row.embeddingModelKey }} · {{ row.embeddingDimension }} 维
              </div>
            </template>
            <template #documents="{ row }">
              <Tag color="green">{{ row.readyDocumentCount }} 就绪</Tag>
              <span class="ml-1 text-xs">/ {{ row.documentCount }} 总数</span>
            </template>
            <template #status="{ row }">
              <Switch
                :checked="row.status === '0'"
                :disabled="!canChangeStatus"
                :loading="statusSavingId === row.id"
                checked-children="启用"
                un-checked-children="停用"
                @change="(checked: boolean) => handleChangeStatus(checked, row)"
              />
            </template>
            <template #referenced="{ row }">
              <Tag v-if="row.isReferenced" color="purple">已绑定</Tag>
              <span v-else class="text-muted-foreground text-sm">未绑定</span>
            </template>
            <template #action="{ row }">
              <Space size="small">
                <action-button
                  v-access:code="['ai:knowledge:document:list']"
                  @click="handleManage(row)"
                >
                  文档
                </action-button>
                <action-button
                  v-access:code="['ai:knowledge:permission:set']"
                  @click="handleGrants(row)"
                >
                  授权
                </action-button>
                <action-button
                  v-access:code="['ai:knowledge:edit']"
                  @click="handleEdit(row)"
                >
                  编辑
                </action-button>
                <Popconfirm
                  :title="
                    row.isReferenced
                      ? '该知识库已被智能体引用，解除引用后才能删除。'
                      : '确认删除该知识库及其全部文档？'
                  "
                  :disabled="row.isReferenced"
                  @confirm="handleRemove(row)"
                >
                  <action-button
                    v-access:code="['ai:knowledge:remove']"
                    danger
                    :disabled="row.isReferenced"
                  >
                    删除
                  </action-button>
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

    <KnowledgeFormModal
      v-model:open="formOpen"
      :record="editing"
      @reload="query"
    />
    <KnowledgeDetailDrawer
      v-if="selected"
      v-model:open="detailOpen"
      :knowledge="selected"
      @reload="query"
    />
    <KnowledgeGrantsModal @reload="query" />
  </Page>
</template>
