<script setup lang="ts">
import type { AiAgent } from '@/api/ai/agent/model';
import type { PageQuery } from '@/api/common';
import type { VxeGridInstance, VxeGridProps } from 'vxe-table';

import { h, ref, useTemplateRef } from 'vue';

import {
  aiAgentInfo,
  aiAgentList,
  aiAgentPublish,
  aiAgentUpdate,
  aiAgentVersionInfo,
} from '@/api/ai/agent';
import { Page, useVbenModal } from '@/components';
import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import { PlusOutlined } from '@antdv-next/icons';
import { dateCell } from '@mud/foundation';
import { Input, Select, Space, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import AgentDraftModal from './agent-draft-modal.vue';
import AgentVersionModal from './agent-version-modal.vue';

const tableRef = useTemplateRef<VxeGridInstance<AiAgent>>('tableRef');
const tableLoading = ref(false);

const filters = ref<{ agentKey?: string; name?: string; status?: string }>({});

const statusOptions = [
  { label: '启用', value: '0' },
  { label: '停用', value: '1' },
];

/** 适用端展示名（与后端 admin/biz/app 对齐） */
const DOMAIN_LABELS: Record<string, string> = {
  admin: '管理端',
  app: '移动端',
  biz: '业务端',
};

function domainLabels(value?: null | string) {
  const items = (value ?? 'admin')
    .split(',')
    .map((item) => item.trim())
    .filter(Boolean);
  return items.map((item) => DOMAIN_LABELS[item] ?? item);
}

const columns: VxeGridProps['columns'] = [
  { field: 'agentKey', minWidth: 180, title: '智能体标识' },
  { field: 'name', minWidth: 160, title: '名称' },
  {
    field: 'description',
    minWidth: 240,
    showOverflow: 'tooltip',
    title: '说明',
  },
  {
    align: 'center',
    field: 'status',
    slots: { default: 'status' },
    title: '状态',
    width: 100,
  },
  {
    align: 'center',
    field: 'visibleDomains',
    slots: { default: 'domains' },
    title: '适用端',
    width: 160,
  },
  {
    align: 'center',
    field: 'publishedVersionNo',
    slots: { default: 'published' },
    title: '已发布版本',
    width: 120,
  },
  { field: 'updateTime', title: '更新时间', width: 180, formatter: dateCell },
  {
    align: 'center',
    fixed: 'right',
    slots: { default: 'action' },
    title: '操作',
    width: 260,
  },
];

const gridOptions = withDefaultVxeGridOptions<AiAgent>({
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page }, formValues) => {
        const params: Record<string, unknown> = {
          pageNum: page.currentPage,
          pageSize: page.pageSize,
        };
        for (const [key, value] of Object.entries(
          (formValues ?? {}) as Record<string, unknown>,
        )) {
          if (value !== undefined && value !== null && value !== '') {
            params[key] = value;
          }
        }
        tableLoading.value = true;
        try {
          return await aiAgentList(params as PageQuery);
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: { keyField: 'id' },
  toolbarConfig: { slots: { buttons: 'toolbar-left' } },
  id: 'ai-agent-index',
});

const [AgentDraftModalComponent, draftModalApi] = useVbenModal({
  connectedComponent: AgentDraftModal,
});

const [AgentVersionModalComponent, versionModalApi] = useVbenModal({
  connectedComponent: AgentVersionModal,
});

function reload() {
  return tableRef.value?.commitProxy('query', { ...filters.value });
}

function handleReset() {
  filters.value = {};
  return tableRef.value?.commitProxy('query', {});
}

function handleAdd() {
  draftModalApi.setData({});
  draftModalApi.open();
}

async function handleEdit(row: AiAgent) {
  draftModalApi.setData({ agentId: row.id });
  draftModalApi.open();
}

function handleVersions(row: AiAgent) {
  versionModalApi.setData({ agentId: row.id, name: row.name });
  versionModalApi.open();
}

/** 发布：后端用草稿版本自身的乐观锁版本号，故必须先取草稿版本 */
async function handlePublish(row: AiAgent) {
  if (!row.draftVersionId) {
    window.message.warning('该智能体还没有可发布的草稿，请先保存配置');
    return;
  }
  const draft = await aiAgentVersionInfo(row.draftVersionId);
  if (!draft?.version) {
    window.message.warning('草稿版本信息缺失，请刷新后重试');
    return;
  }
  window.modal.confirm({
    title: '发布智能体',
    content: `将「${row.name}」的当前草稿发布到助手端？发布后助手页下拉立即可见。注意：草稿所选模型必须处于启用状态，否则助手端不会出现该智能体。`,
    okText: '发布',
    onOk: async () => {
      await aiAgentPublish(row.id, {
        agentVersionId: row.draftVersionId!,
        version: draft.version!,
      });
      await reload();
    },
  });
}

/** 启停：后端只允许通过 UpdateDetails 改状态，需带名称与资产版本（CAS） */
async function handleToggleStatus(row: AiAgent) {
  const agent = await aiAgentInfo(row.id);
  await aiAgentUpdate({
    id: agent.id,
    agentKey: agent.agentKey,
    name: agent.name,
    description: agent.description ?? null,
    status: agent.status === '0' ? '1' : '0',
    version: agent.version,
    // 资产级字段必须原样回传，否则更新会按"保持不变"处理（本字段不传即不改，仍显式带回更清晰）
    visibleDomains: agent.visibleDomains ?? 'admin',
  });
  await reload();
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
        <div
          class="bg-card flex flex-wrap items-center justify-between gap-3 rounded-lg px-4 py-3"
        >
          <Space wrap>
            <Input
              v-model:value="filters.agentKey"
              allow-clear
              placeholder="智能体标识"
              style="width: 180px"
              @press-enter="reload"
            />
            <Input
              v-model:value="filters.name"
              allow-clear
              placeholder="名称"
              style="width: 180px"
              @press-enter="reload"
            />
            <Select
              v-model:value="filters.status"
              allow-clear
              :options="statusOptions"
              placeholder="状态"
              style="width: 120px"
            />
            <a-button type="primary" @click="reload">查询</a-button>
            <a-button @click="handleReset">重置</a-button>
          </Space>
          <Space>
            <a-button
              v-access:code="['ai:agent:add']"
              :icon="h(PlusOutlined)"
              type="primary"
              @click="handleAdd"
            >
              新增智能体
            </a-button>
          </Space>
        </div>

        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid ref="tableRef" v-bind="gridOptions" class="pt-0 pb-2">
            <template #toolbar-left>
              <div class="text-[16px] font-medium">智能体列表</div>
            </template>
            <template #empty>
              <div class="text-muted-foreground py-10 text-sm">
                暂无智能体，新增后保存草稿并发布，助手页顶部下拉即可选择
              </div>
            </template>
            <template #status="{ row }">
              <Tag :color="row.status === '0' ? 'green' : 'default'">
                {{ row.status === '0' ? '启用' : '停用' }}
              </Tag>
            </template>
            <template #domains="{ row }">
              <Space :size="4" wrap>
                <Tag
                  v-for="domain in domainLabels(row.visibleDomains)"
                  :key="domain"
                  color="blue"
                >
                  {{ domain }}
                </Tag>
              </Space>
            </template>
            <template #published="{ row }">
              <span v-if="row.publishedVersionNo"
                >v{{ row.publishedVersionNo }}</span
              >
              <span v-else class="text-muted-foreground">未发布</span>
            </template>
            <template #action="{ row }">
              <Space>
                <action-button
                  v-access:code="['ai:agent:edit']"
                  @click="handleEdit(row)"
                >
                  编辑配置
                </action-button>
                <action-button
                  v-access:code="['ai:agent:query']"
                  @click="handleVersions(row)"
                >
                  版本历史
                </action-button>
                <action-button
                  v-access:code="['ai:agent:publish']"
                  :disabled="!row.draftVersionId"
                  @click="handlePublish(row)"
                >
                  发布
                </action-button>
                <action-button
                  v-access:code="['ai:agent:edit']"
                  @click="handleToggleStatus(row)"
                >
                  {{ row.status === '0' ? '停用' : '启用' }}
                </action-button>
              </Space>
            </template>
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>
        </div>
      </div>
    </Spin>
    <AgentDraftModalComponent @reload="reload" />
    <AgentVersionModalComponent @reload="reload" />
  </Page>
</template>
