<script setup lang="ts">
import type { AiAgent } from '@/api/ai/agent/model';
import type { ID } from '@/api/common';
import type { VxeGridInstance } from 'vxe-table';

import { h, onMounted, reactive, ref, useTemplateRef, watch } from 'vue';
import { useRoute } from 'vue-router';

import {
  aiAgentInfo,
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
import {
  AppstoreOutlined,
  BarsOutlined,
  LeftOutlined,
  PlusOutlined,
  RightOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Button, Segmented, Space, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import AgentDraftModal from './agent-draft-modal.vue';
import AgentSearchForm from './agent-search.vue';
import AgentVersionModal from './agent-version-modal.vue';
import AiAgentCard from './ai-agent-card.vue';
import { columns, domainLabels } from './data';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const tableRef = useTemplateRef<VxeGridInstance<AiAgent>>('tableRef');
const searchFormRef = ref<InstanceType<typeof AgentSearchForm>>();
const tableLoading = ref(false);
/** 卡片视图（面板）：与表格视图共用同一份筛选条件 */
const viewMode = ref<'card' | 'table'>('card');
const cardRows = ref<AiAgent[]>([]);
const cardLoading = ref(false);
const cardPage = reactive({ pageNum: 1, pageSize: 12, total: 0 });
/** 最近一次提交的筛选条件，卡片模式翻页时复用 */
const currentValues = ref<Record<string, any>>({});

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

/** 视图切换：表格由 VxeGrid 重建后 autoLoad，卡片视图需主动按当前筛选拉取 */
watch(viewMode, async (mode) => {
  if (mode === 'card') {
    await loadCards();
  }
});

const route = useRoute();
onMounted(() => {
  void loadCards();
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

async function handleSearchSubmit(data: Record<string, any>) {
  currentValues.value = data;
  if (viewMode.value === 'table') {
    await reload(data);
    return;
  }
  cardPage.pageNum = 1;
  await loadCards();
}

async function handleSearchReset() {
  currentValues.value = {};
  if (viewMode.value === 'table') {
    await reload();
    return;
  }
  cardPage.pageNum = 1;
  await loadCards();
}

function buildCardQuery(
  values: Record<string, any>,
  pageNum: number,
  pageSize: number,
) {
  const keyword = String(values.keyword ?? '').trim();
  return {
    keyword: keyword || undefined,
    pageNum,
    pageSize,
    status: (values.status || undefined) as string | undefined,
  };
}

async function loadCards() {
  cardLoading.value = true;
  try {
    const resp = await aiAgentList(
      buildCardQuery(currentValues.value, cardPage.pageNum, cardPage.pageSize),
    );
    cardRows.value = resp?.rows ?? [];
    cardPage.total = Number(resp?.total ?? 0);
    // 删除末页最后一条时回退一页，避免停在空页
    if (cardRows.value.length === 0 && cardPage.pageNum > 1) {
      cardPage.pageNum -= 1;
      await loadCards();
    }
  } catch {
    window.message.error(t('pages.ai.agent.listLoadFailed'));
  } finally {
    cardLoading.value = false;
  }
}

/** 列表刷新入口：表格走代理查询，卡片走分页加载 */
async function refresh() {
  if (viewMode.value === 'table') {
    await query();
    return;
  }
  await loadCards();
}

function previousPage() {
  if (cardPage.pageNum <= 1) {
    return;
  }
  cardPage.pageNum -= 1;
  void loadCards();
}

function nextPage() {
  if (cardPage.pageNum * cardPage.pageSize >= cardPage.total) {
    return;
  }
  cardPage.pageNum += 1;
  void loadCards();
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
    window.message.warning(t('pages.ai.agent.notPublishableDraft'));
    return;
  }
  const draft = await aiAgentVersionInfo(row.draftVersionId);
  if (!draft?.version) {
    window.message.warning(t('pages.ai.agent.draftVersionMissing'));
    return;
  }
  const check = await aiAgentPublishCheck(row.id, row.draftVersionId);
  const blocking = check.issues.filter((item) => item.level === 'blocking');
  if (blocking.length > 0) {
    window.modal.error({
      title: t('pages.ai.agent.publishCheckFailedTitle'),
      content: h(
        'div',
        blocking.map((item) => h('div', item.message)),
      ),
      okText: t('pages.ai.agent.gotIt'),
    });
    return;
  }
  const warnings = check.issues.filter((item) => item.level === 'warning');
  window.modal.confirm({
    title: t('pages.ai.agent.publishTitle'),
    content:
      warnings.length > 0
        ? h('div', [
            h('div', t('pages.ai.agent.publishWarningsTip')),
            ...warnings.map((item) => h('div', `· ${item.message}`)),
          ])
        : t('pages.ai.agent.publishConfirm', { name: row.name }),
    okText: t('pages.ai.agent.publish'),
    onOk: async () => {
      await aiAgentPublish(row.id, {
        agentVersionId: row.draftVersionId!,
        version: draft.version!,
      });
      await refresh();
    },
  });
}

/** 保存草稿后的发布引导：复用列表的发布体检与二次确认 */
async function handlePublishById(agentId: ID) {
  const row = await aiAgentInfo(agentId);
  if (row) {
    await handlePublish(row);
  }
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
              <Segmented
                v-model:value="viewMode"
                class="shrink-0"
                :options="[
                  {
                    label: $t('pages.ai.agent.viewCard'),
                    value: 'card',
                    icon: h(AppstoreOutlined),
                  },
                  {
                    label: $t('pages.ai.agent.viewList'),
                    value: 'table',
                    icon: h(BarsOutlined),
                  },
                ]"
              />
              <span class="bg-border mx-1 h-5 w-px shrink-0" />
              <Button
                v-access:code="['ai:agent:add']"
                :icon="h(PlusOutlined)"
                type="primary"
                @click="handleAdd"
              >
                {{ $t('pages.ai.agent.addTitle') }}
              </Button>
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
              </Space>
            </template>
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>

          <div v-else class="flex h-full flex-col gap-3 overflow-auto p-3">
            <div class="min-h-0 flex-1">
              <Spin :spinning="cardLoading">
                <div
                  v-if="!cardLoading && cardRows.length === 0"
                  class="text-muted-foreground py-10 text-sm"
                >
                  {{ $t('pages.ai.agent.emptyTip') }}
                </div>
                <div
                  v-else-if="cardRows.length > 0"
                  class="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-3 2xl:grid-cols-4"
                >
                  <AiAgentCard
                    v-for="record in cardRows"
                    :key="record.id"
                    :record="record"
                    @edit="handleEdit"
                    @publish="handlePublish"
                    @toggle-status="handleToggleStatus"
                    @versions="handleVersions"
                  />
                </div>
              </Spin>
            </div>

            <div v-if="cardRows.length > 0" class="flex shrink-0 justify-end">
              <Space>
                <Button
                  :disabled="cardPage.pageNum <= 1"
                  :icon="h(LeftOutlined)"
                  @click="previousPage"
                >
                  {{ $t('pages.ai.agent.previousPage') }}
                </Button>
                <span class="text-sm">
                  {{ cardPage.pageNum }} /
                  {{
                    Math.max(1, Math.ceil(cardPage.total / cardPage.pageSize))
                  }}
                </span>
                <Button
                  :disabled="
                    cardPage.pageNum * cardPage.pageSize >= cardPage.total
                  "
                  :icon="h(RightOutlined)"
                  @click="nextPage"
                >
                  {{ $t('pages.ai.agent.nextPage') }}
                </Button>
              </Space>
            </div>
          </div>
        </div>
      </div>
    </Spin>
    <AgentDraftModalComponent
      @publish="handlePublishById"
      @reload="() => refresh()"
    />
    <AgentVersionModalComponent @reload="() => refresh()" />
  </Page>
</template>
