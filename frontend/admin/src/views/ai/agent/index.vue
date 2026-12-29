<script setup lang="ts">
import type { AiAgent } from '@/api/ai/agent/model';
import type { ID } from '@/api/common';
import type { VxeGridInstance } from 'vxe-table';

import { h, onActivated, onMounted, ref, useTemplateRef } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { aiAgentList, aiAgentRemove, aiAgentUpdate } from '@/api/ai/agent';
import { aiAgentTemplates } from '@/api/ai/orchestration';
import { Page, useVbenModal } from '@/components';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { DownOutlined, PlusOutlined } from '@antdv-next/icons';
import { CardViewPanel } from '@mud/ui/business/card-view-panel';
import { ViewModeSwitch } from '@mud/ui/business/view-mode-switch';
import { useDualViewList } from '@mud/ui/grid/use-dual-view-list';
import { useI18n } from '@mud/ui/locales';
import { Button, Dropdown, Space, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import AgentSearchForm from './agent-search.vue';
import AgentVersionModal from './agent-version-modal.vue';
import AiAgentCard from './ai-agent-card.vue';
import { columns, domainLabels } from './data';
import { publishAgent } from './publish-action';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const tableRef = useTemplateRef<VxeGridInstance<AiAgent>>('tableRef');
const searchFormRef = ref<InstanceType<typeof AgentSearchForm>>();
const tableLoading = ref(false);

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

const [AgentVersionModalComponent, versionModalApi] = useVbenModal({
  connectedComponent: AgentVersionModal,
});

const { query, reload } = useTableQuery(searchFormRef, tableRef);

/** 卡片与表格共用同一份筛选条件；表格侧交给 vxe 代理查询 */
const {
  viewMode,
  cardRows,
  cardLoading,
  cardPage,
  totalPages,
  refresh,
  handleSearchSubmit,
  handleSearchReset,
  previousPage,
  nextPage,
} = useDualViewList<AiAgent>({
  buildQuery: (values, page) => {
    const keyword = String(values.keyword ?? '').trim();
    return {
      keyword: keyword || undefined,
      pageNum: page.pageNum,
      pageSize: page.pageSize,
      status: (values.status || undefined) as string | undefined,
    };
  },
  fetch: (params) => aiAgentList(params),
  onError: () => window.message.error(t('pages.ai.agent.listLoadFailed')),
  table: {
    refresh: () => query(),
    search: (values) => reload(values),
  },
});

const route = useRoute();
const router = useRouter();
const EDIT_PATH = '/ai/agent-edit/index';

function openEditPage(agentId: ID, view: 'config' | 'graph' = 'config') {
  void router.push({
    path: `${EDIT_PATH}/${String(agentId)}`,
    query: { view },
  });
}

onMounted(() => {
  // 模板库唯一来源是后端种子：菜单随页面加载一次，失败仅提示不阻断列表
  void loadTemplates();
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
  void router.replace({
    path: `${EDIT_PATH}/${String(agentId)}`,
    query: { view: 'config' },
  });
});

/**
 * KeepAlive 下首挂会紧跟 onMounted 触发一次 onActivated，首次进入由表格自动加载，
 * 这里跳过首激活，避免与首屏代理查询重复请求；仅在切回时刷新。
 */
let activatedOnce = false;
onActivated(() => {
  if (!activatedOnce) {
    activatedOnce = true;
    return;
  }
  void refresh();
});

function handleAdd() {
  void router.push(`${EDIT_PATH}/new`);
}

/** 模板入口：套用发生在新建编辑页向导内（见 edit/index.vue） */
function handleAddFromTemplate(templateKey: string) {
  void router.push({ path: `${EDIT_PATH}/new`, query: { templateKey } });
}

/**
 * 内置模板菜单：文案与分类由后端种子下发，前端不再持有本地模板资产；
 * 已加载过不重复请求，失败时保留空菜单并提示。
 */
const templateMenuItems = ref<{ key: string; label: string }[]>([]);

async function loadTemplates() {
  if (templateMenuItems.value.length > 0) {
    return;
  }
  try {
    const rows = await aiAgentTemplates();
    templateMenuItems.value = (rows ?? []).map((item) => ({
      key: item.templateKey,
      label: item.canvasCategory
        ? `${item.canvasCategory} · ${item.name}`
        : item.name,
    }));
  } catch (error) {
    console.error(error);
    window.message.error(t('pages.ai.agent.templateLoadFailed'));
  }
}

async function handleEdit(row: AiAgent) {
  openEditPage(row.id, 'config');
}

function handleOrchestrate(row: AiAgent) {
  openEditPage(row.id, 'graph');
}

function handleVersions(row: AiAgent) {
  versionModalApi.setData({ agentId: row.id, name: row.name });
  versionModalApi.open();
}

/** 发布：体检与确认流程见 publish-action（保持列表页脚本预算） */
async function handlePublish(row: AiAgent) {
  await publishAgent(row, { refresh, router, t });
}

/**
 * 删除预检：内置资产与已有草稿/已发布版本的资产不允许删除（后端同样拒绝）；
 * 「已被其它智能体引用为子智能体」无法从列表行得知，由后端报错兜底。
 */
function deleteBlockReason(row: AiAgent): null | string {
  if (row.isBuiltIn) {
    return t('pages.ai.agent.deleteBlockedBuiltIn');
  }
  if (row.draftVersionId || row.publishedVersionId) {
    return t('pages.ai.agent.deleteBlockedVersions');
  }
  return null;
}

async function handleDelete(row: AiAgent) {
  const blockReason = deleteBlockReason(row);
  if (blockReason) {
    window.message.warning(blockReason);
    return;
  }
  const version = row.version;
  if (!version) {
    window.message.warning(t('pages.ai.agent.deleteVersionMissing'));
    return;
  }
  window.modal.confirm({
    title: t('pages.ai.agent.deleteTitle'),
    okType: 'danger',
    content: t('pages.ai.agent.deleteConfirm', { name: row.name }),
    onOk: async () => {
      await aiAgentRemove({ ids: [row.id], versions: [version] });
      await refresh();
    },
  });
}

/** 启停：后端只允许通过 UpdateDetails 改状态，直接使用行内已加载版本参与 CAS，避免多余往返 */
async function handleToggleStatus(row: AiAgent) {
  await aiAgentUpdate({
    id: row.id,
    agentKey: row.agentKey,
    icon: row.icon ?? null,
    name: row.name,
    description: row.description ?? null,
    status: row.status === '0' ? '1' : '0',
    version: row.version,
    // 资产级字段必须原样回传，否则更新会按"保持不变"处理
    visibleDomains: row.visibleDomains ?? 'admin',
  });
  await refresh();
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
            <div class="flex min-w-0 flex-wrap items-center gap-2">
              <ViewModeSwitch v-model="viewMode" />
              <span class="bg-border mx-1 h-5 w-px shrink-0" />
              <Button
                v-access:code="['ai:agent:add']"
                :icon="h(PlusOutlined)"
                type="primary"
                @click="handleAdd"
              >
                {{ $t('pages.ai.agent.addTitle') }}
              </Button>
              <Dropdown
                v-access:code="['ai:agent:add']"
                :menu="{
                  items: templateMenuItems,
                  onClick: ({ key }) => handleAddFromTemplate(String(key)),
                }"
                :trigger="['click']"
              >
                <Button :icon="h(DownOutlined)">
                  {{ $t('pages.ai.agent.templateEntry') }}
                </Button>
              </Dropdown>
            </div>
          </template>
        </AgentSearchForm>

        <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            v-if="viewMode === 'table'"
            ref="tableRef"
            v-bind="gridOptions"
            class="pt-0 pb-2"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.ai.agent.listTitle') }}
              </div>
            </template>
            <template #empty>
              <div class="text-muted-foreground py-10 text-sm">
                {{ $t('pages.ai.agent.emptyTip') }}
              </div>
            </template>
            <template #status="{ row }">
              <Tag :color="row.status === '0' ? 'green' : 'default'">
                {{
                  row.status === '0'
                    ? $t('pages.ai.agent.enabled')
                    : $t('pages.ai.agent.disabled')
                }}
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
            <template #orchestration="{ row }">
              <Tag
                :color="
                  row.orchestrationMode === 'graph' ? 'purple' : 'default'
                "
              >
                {{
                  row.orchestrationMode === 'graph'
                    ? $t('pages.ai.agent.orchestrationTagGraph')
                    : $t('pages.ai.agent.orchestrationTagDefault')
                }}
              </Tag>
            </template>
            <template #published="{ row }">
              <span v-if="row.publishedVersionNo"
                >v{{ row.publishedVersionNo }}</span
              >
              <span v-else class="text-muted-foreground">{{
                $t('pages.ai.agent.unpublished')
              }}</span>
            </template>
            <template #action="{ row }">
              <Space>
                <action-button
                  v-access:code="['ai:agent:edit']"
                  @click="handleEdit(row)"
                >
                  {{ $t('pages.ai.agent.editConfig') }}
                </action-button>
                <action-button
                  v-access:code="['ai:agent:edit']"
                  @click="handleOrchestrate(row)"
                >
                  {{ $t('pages.ai.agent.orchestrationAction') }}
                </action-button>
                <action-button
                  v-access:code="['ai:agent:query']"
                  @click="handleVersions(row)"
                >
                  {{ $t('pages.ai.agent.versionHistory') }}
                </action-button>
                <action-button
                  v-access:code="['ai:agent:publish']"
                  :disabled="!row.draftVersionId"
                  @click="handlePublish(row)"
                >
                  {{ $t('pages.ai.agent.publish') }}
                </action-button>
                <action-button
                  v-access:code="['ai:agent:edit']"
                  @click="handleToggleStatus(row)"
                >
                  {{
                    row.status === '0'
                      ? $t('pages.ai.agent.disableAction')
                      : $t('pages.ai.agent.enableAction')
                  }}
                </action-button>
                <action-button
                  v-access:code="['ai:agent:remove']"
                  :disabled="deleteBlockReason(row) !== null"
                  :title="deleteBlockReason(row) ?? undefined"
                  @click="handleDelete(row)"
                >
                  {{ $t('pages.ai.agent.removeAction') }}
                </action-button>
              </Space>
            </template>
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>

          <CardViewPanel
            v-else
            :empty-text="$t('pages.ai.agent.emptyTip')"
            :loading="cardLoading"
            :page-num="cardPage.pageNum"
            :rows="cardRows"
            :total-pages="totalPages"
            @next="nextPage"
            @prev="previousPage"
          >
            <template #default="{ record }">
              <AiAgentCard
                :record="record"
                @delete="handleDelete"
                @edit="handleEdit"
                @orchestrate="handleOrchestrate"
                @publish="handlePublish"
                @toggle-status="handleToggleStatus"
                @versions="handleVersions"
              />
            </template>
          </CardViewPanel>
        </div>
      </div>
    </Spin>
    <AgentVersionModalComponent @reload="() => refresh()" />
  </Page>
</template>
