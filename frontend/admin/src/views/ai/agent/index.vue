<script setup lang="ts">
import type { AiAgent } from '@/api/ai/agent/model';
import type { VxeGridInstance } from 'vxe-table';

import { h, onMounted, ref, useTemplateRef } from 'vue';
import { useRoute } from 'vue-router';

import {
  aiAgentList,
  aiAgentPublish,
  aiAgentPublishCheck,
  aiAgentUpdate,
  aiAgentVersionInfo,
} from '@/api/ai/agent';
import { Page, useVbenModal } from '@/components';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { PlusOutlined } from '@antdv-next/icons';
import { Space, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import AgentDraftModal from './agent-draft-modal.vue';
import AgentSearchForm from './agent-search.vue';
import AgentVersionModal from './agent-version-modal.vue';
import { columns } from './data';

const tableRef = useTemplateRef<VxeGridInstance<AiAgent>>('tableRef');
const searchFormRef = ref<InstanceType<typeof AgentSearchForm>>();
const tableLoading = ref(false);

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

const gridOptions = withDefaultVxeGridOptions<AiAgent>({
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
          return await aiAgentList({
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
  toolbarConfig: { slots: { buttons: 'toolbar-left' } },
  id: 'ai-agent-index',
});

const [AgentDraftModalComponent, draftModalApi] = useVbenModal({
  connectedComponent: AgentDraftModal,
});

const [AgentVersionModalComponent, versionModalApi] = useVbenModal({
  connectedComponent: AgentVersionModal,
});

const { query, reload } = useTableQuery(searchFormRef, tableRef);

const route = useRoute();
onMounted(() => {
  const agentId = route.query.agentId;
  if (!agentId) {
    return;
  }
  if (route.query.versionId) {
    versionModalApi.setData({
      agentId: String(agentId),
      name: String(route.query.agentName ?? ''),
      versionId: String(route.query.versionId),
    });
    versionModalApi.open();
    return;
  }
  draftModalApi.setData({ agentId: String(agentId) });
  draftModalApi.open();
});

function handleSearchSubmit(data: Record<string, any>) {
  reload(data);
}

function handleSearchReset() {
  reload();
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
  const check = await aiAgentPublishCheck(row.id, row.draftVersionId);
  const blocking = check.issues.filter((item) => item.level === 'blocking');
  if (blocking.length > 0) {
    window.modal.error({
      title: '发布检查未通过',
      content: h(
        'div',
        blocking.map((item) => h('div', item.message)),
      ),
      okText: '知道了',
    });
    return;
  }
  const warnings = check.issues.filter((item) => item.level === 'warning');
  window.modal.confirm({
    title: '发布智能体',
    content:
      warnings.length > 0
        ? h('div', [
            h('div', '发布后以下问题可能影响召回效果，是否继续？'),
            ...warnings.map((item) => h('div', `· ${item.message}`)),
          ])
        : `将「${row.name}」的当前草稿发布到助手端？发布后助手页下拉立即可见。`,
    okText: '发布',
    onOk: async () => {
      await aiAgentPublish(row.id, {
        agentVersionId: row.draftVersionId!,
        version: draft.version!,
      });
      await query();
    },
  });
}

/** 启停：后端只允许通过 UpdateDetails 改状态，直接使用行内已加载版本参与 CAS，避免多余往返 */
async function handleToggleStatus(row: AiAgent) {
  await aiAgentUpdate({
    id: row.id,
    agentKey: row.agentKey,
    name: row.name,
    description: row.description ?? null,
    status: row.status === '0' ? '1' : '0',
    version: row.version,
    // 资产级字段必须原样回传，否则更新会按"保持不变"处理
    visibleDomains: row.visibleDomains ?? 'admin',
  });
  await query();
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
        <AgentSearchForm
          ref="searchFormRef"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        >
          <template #toolbar>
            <a-button
              v-access:code="['ai:agent:add']"
              :icon="h(PlusOutlined)"
              type="primary"
              @click="handleAdd"
            >
              新增智能体
            </a-button>
          </template>
        </AgentSearchForm>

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
