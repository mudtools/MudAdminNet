<script setup lang="ts">
import type { AiKnowledge } from '@/api/ai/knowledge/model';
import type { ID } from '@/api/common';
import type { VxeGridInstance } from 'vxe-table';

import { h, onMounted, reactive, ref, useTemplateRef, watch } from 'vue';
import { useRouter } from 'vue-router';

import {
  aiKnowledgeChangeStatus,
  aiKnowledgeList,
  aiKnowledgeRemove,
} from '@/api/ai/knowledge';
import { Page, useVbenDrawer, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import {
  AppstoreOutlined,
  BarsOutlined,
  PlusOutlined,
  ReloadOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import {
  Button,
  Empty,
  message,
  Pagination,
  Popconfirm,
  Segmented,
  Space,
  Spin,
  Switch,
  Tag,
  Tooltip,
} from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import KnowledgeGrantsModalComponent from '../components/knowledge-grants-modal.vue';
import { columns, isReferenceBlocked, referenceNames } from './data';
import KnowledgeCard from './knowledge-card.vue';
import KnowledgeFormDrawerComponent from './knowledge-form-drawer.vue';
import KnowledgeSearchForm from './knowledge-search.vue';

defineOptions({ name: 'AiKnowledgeLibrary' });

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const { hasAccessByCodes } = useAccess();
const canChangeStatus = hasAccessByCodes(['ai:knowledge:status']);

const [KnowledgeGrantsModal, grantsModalApi] = useVbenModal({
  connectedComponent: KnowledgeGrantsModalComponent,
});

function handleGrants(record: AiKnowledge) {
  grantsModalApi.setData({ record }).open();
}

const router = useRouter();
const statusSavingId = ref<ID | null>(null);
/** 知识库表单：16 个字段的配置型任务用抽屉承载，高度全屏、底部按钮常驻 */
const [KnowledgeFormDrawer, knowledgeFormApi] = useVbenDrawer({
  connectedComponent: KnowledgeFormDrawerComponent,
});
const tableLoading = ref(false);
/** 卡片视图加载失败：与"暂无数据"区分，展示内联错误占位 + 重试 */
const cardError = ref(false);

/** 卡片视图（面板）：与表格视图共用同一份筛选条件 */
const viewMode = ref<'card' | 'table'>('card');
const cardRows = ref<AiKnowledge[]>([]);
const cardLoading = ref(false);
const cardPage = reactive({ pageNum: 1, pageSize: 20, total: 0 });
/** 最近一次提交的筛选条件，卡片模式翻页时复用 */
const currentValues = ref<Record<string, any>>({});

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
  id: 'ai-knowledge-library-index',
  toolbarConfig: {
    slots: { buttons: 'toolbar-left' },
  },
});

const { query, reload } = useTableQuery(searchFormRef, tableRef);

/** 视图切换：表格由 VxeGrid 重建后 autoLoad，卡片视图需主动按当前筛选拉取 */
watch(viewMode, async (mode) => {
  if (mode === 'card') {
    await loadCards();
  }
});

onMounted(() => {
  void loadCards();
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
  const name = String(values.name ?? '').trim();
  return {
    keyword: keyword || undefined,
    name: name || undefined,
    pageNum,
    pageSize,
    status: (values.status || undefined) as string | undefined,
  };
}

async function loadCards() {
  cardLoading.value = true;
  cardError.value = false;
  try {
    const resp = await aiKnowledgeList(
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
    cardError.value = true;
    cardRows.value = [];
    message.error(t('pages.ai.knowledge.listLoadFailed'));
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

function handleAdd() {
  knowledgeFormApi.setData({ record: null }).open();
}

function handleEdit(record: AiKnowledge) {
  knowledgeFormApi.setData({ record }).open();
}

/** 文档工作台：以 ?knowledgeId= 打开工作区标签页（同库复用同一 tab） */
function openWorkspaceById(id: ID) {
  void router.push({
    path: '/ai-knowledge/workspace',
    query: { knowledgeId: String(id) },
  });
}

function openWorkspace(record: AiKnowledge) {
  openWorkspaceById(record.id);
}

/** 新建成功：给出「去上传文档」的下一步，避免建完库不知道该做什么 */
function handleCreated(id: ID) {
  message.success({
    content: h('span', [
      t('pages.ai.knowledge.createdTip'),
      h(
        'a',
        { class: 'ml-2', onClick: () => openWorkspaceById(id) },
        t('pages.ai.knowledge.goUpload'),
      ),
    ]),
    duration: 5,
  });
}

async function handleChangeStatus(checked: boolean, record: AiKnowledge) {
  statusSavingId.value = record.id;
  try {
    await aiKnowledgeChangeStatus(record.id, checked, record.version ?? 1);
    await refresh();
    message.success(
      checked
        ? t('pages.ai.knowledge.enabledMessage')
        : t('pages.ai.knowledge.disabledMessage'),
    );
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.statusUpdateFailed'),
    );
  } finally {
    statusSavingId.value = null;
  }
}

async function handleRemove(record: AiKnowledge) {
  try {
    await aiKnowledgeRemove(record.id, record.version ?? 1);
    message.success(t('pages.ai.knowledge.deletedMessage'));
    await refresh();
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.deleteFailed'),
    );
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
            <div class="flex min-w-0 flex-wrap items-center gap-2">
              <Segmented
                v-model:value="viewMode"
                class="shrink-0"
                :options="[
                  {
                    label: $t('pages.ai.knowledge.viewCard'),
                    value: 'card',
                    icon: h(AppstoreOutlined),
                  },
                  {
                    label: $t('pages.ai.knowledge.viewList'),
                    value: 'table',
                    icon: h(BarsOutlined),
                  },
                ]"
              />
              <span class="bg-border mx-1 h-5 w-px shrink-0" />
              <Button
                v-access:code="['ai:knowledge:add']"
                :icon="h(PlusOutlined)"
                type="primary"
                @click="handleAdd"
              >
                {{ $t('pages.ai.knowledge.addTitle') }}
              </Button>
              <Button :icon="h(ReloadOutlined)" @click="() => refresh()">
                {{ $t('pages.ai.knowledge.refreshStatus') }}
              </Button>
            </div>
          </template>
        </KnowledgeSearchForm>

        <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            v-if="viewMode === 'table'"
            ref="tableRef"
            v-bind="gridOptions"
            class="pt-0 pb-2"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.ai.knowledge.listTitle') }}
              </div>
            </template>
            <template #empty>
              <Empty :description="$t('pages.ai.knowledge.emptyTip')" />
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
              <div
                v-if="row.activePipelineName || row.chunkingEffectiveSource"
                class="max-w-[360px] truncate text-xs text-emerald-600"
                :title="
                  row.activePipelineName || row.chunkingEffectiveSource || ''
                "
              >
                {{
                  $t('pages.ai.knowledge.chunkingSourcePrefix', {
                    source:
                      row.activePipelineName ||
                      row.chunkingEffectiveSource ||
                      '',
                  })
                }}
              </div>
            </template>
            <template #owner="{ row }">
              <div>{{ row.ownerName || '—' }}</div>
              <div
                v-if="row.deptName"
                class="text-muted-foreground truncate text-xs"
              >
                {{ row.deptName }}
              </div>
            </template>
            <template #model="{ row }">
              <div>{{ row.embeddingModelName }}</div>
              <div class="text-muted-foreground text-xs">
                {{ row.embeddingModelKey }} ·
                {{
                  $t('pages.ai.knowledge.dimension', {
                    count: row.embeddingDimension,
                  })
                }}
              </div>
            </template>
            <template #documents="{ row }">
              <Tag color="green">
                {{
                  $t('pages.ai.knowledge.readyCount', {
                    count: row.readyDocumentCount,
                  })
                }}
              </Tag>
              <span class="ml-1 text-xs">
                {{
                  $t('pages.ai.knowledge.totalCount', {
                    count: row.documentCount,
                  })
                }}
              </span>
              <Tag v-if="row.failedDocumentCount > 0" class="ml-1" color="red">
                {{
                  $t('pages.ai.knowledge.failedCount', {
                    count: row.failedDocumentCount,
                  })
                }}
              </Tag>
              <Tag
                v-else-if="row.syncingDocumentCount > 0"
                class="ml-1"
                color="blue"
              >
                {{
                  $t('pages.ai.knowledge.syncingCount', {
                    count: row.syncingDocumentCount,
                  })
                }}
              </Tag>
            </template>
            <template #status="{ row }">
              <span
                :title="
                  isReferenceBlocked(row)
                    ? $t('pages.ai.knowledge.referenceBlockedTip', {
                        names: referenceNames(row),
                      })
                    : undefined
                "
              >
                <Switch
                  :checked="row.status === '0'"
                  :disabled="
                    !canChangeStatus ||
                    !row.canManage ||
                    isReferenceBlocked(row)
                  "
                  :loading="statusSavingId === row.id"
                  :checked-children="$t('pages.ai.knowledge.enabled')"
                  :un-checked-children="$t('pages.ai.knowledge.disabled')"
                  @change="
                    (checked: boolean) => handleChangeStatus(checked, row)
                  "
                />
              </span>
            </template>
            <template #referenced="{ row }">
              <div
                v-if="
                  row.publishedReferenceCount +
                    row.draftReferenceCount +
                    row.archivedReferenceCount ===
                  0
                "
                class="text-muted-foreground text-sm"
              >
                {{ $t('pages.ai.knowledge.unbound') }}
              </div>
              <div v-else class="flex flex-wrap justify-center gap-1">
                <Tag v-if="row.publishedReferenceCount > 0" color="purple">
                  {{
                    $t('pages.ai.knowledge.publishedCount', {
                      count: row.publishedReferenceCount,
                    })
                  }}
                </Tag>
                <Tag v-if="row.draftReferenceCount > 0" color="orange">
                  {{
                    $t('pages.ai.knowledge.draftCount', {
                      count: row.draftReferenceCount,
                    })
                  }}
                </Tag>
                <Tag v-if="row.archivedReferenceCount > 0">
                  {{
                    $t('pages.ai.knowledge.archivedCount', {
                      count: row.archivedReferenceCount,
                    })
                  }}
                </Tag>
              </div>
            </template>
            <template #action="{ row }">
              <Space size="small">
                <action-button
                  v-access:code="['ai:knowledge:document:list']"
                  :disabled="!row.canQuery"
                  @click="openWorkspace(row)"
                >
                  {{ $t('pages.ai.knowledge.documents') }}
                </action-button>
                <action-button
                  v-access:code="['ai:knowledge:permission:set']"
                  :disabled="!row.canManage"
                  @click="handleGrants(row)"
                >
                  {{ $t('pages.ai.knowledge.grantsAction') }}
                </action-button>
                <action-button
                  v-access:code="['ai:knowledge:edit']"
                  :disabled="!row.canManage"
                  @click="handleEdit(row)"
                >
                  {{ $t('pages.common.edit') }}
                </action-button>
                <Tooltip
                  :title="
                    isReferenceBlocked(row)
                      ? $t('pages.ai.knowledge.referenceBlockedTip', {
                          names: referenceNames(row),
                        })
                      : undefined
                  "
                >
                  <Popconfirm
                    :title="
                      isReferenceBlocked(row)
                        ? $t('pages.ai.knowledge.referenceBlockedConfirm', {
                            names: referenceNames(row),
                            draft: row.draftReferenceCount,
                            published: row.publishedReferenceCount,
                          })
                        : $t('pages.ai.knowledge.deleteConfirm')
                    "
                    :disabled="!row.canManage || isReferenceBlocked(row)"
                    @confirm="handleRemove(row)"
                  >
                    <action-button
                      v-access:code="['ai:knowledge:remove']"
                      danger
                      :disabled="!row.canManage || isReferenceBlocked(row)"
                    >
                      {{ $t('pages.common.delete') }}
                    </action-button>
                  </Popconfirm>
                </Tooltip>
              </Space>
            </template>
          </VxeGrid>

          <div v-else class="flex h-full flex-col gap-3 overflow-auto p-3">
            <div class="min-h-0 flex-1">
              <Spin :spinning="cardLoading">
                <div
                  v-if="!cardLoading && cardError"
                  class="text-muted-foreground flex flex-col items-center gap-2 py-10 text-sm"
                >
                  <span>{{ $t('pages.ai.knowledge.loadFailedRetry') }}</span>
                  <Button size="small" @click="() => loadCards()">
                    {{ $t('pages.ai.knowledge.retryLoad') }}
                  </Button>
                </div>
                <div
                  v-else-if="!cardLoading && cardRows.length === 0"
                  class="flex min-h-[240px] items-center justify-center"
                >
                  <Empty :description="$t('pages.ai.knowledge.emptyTip')" />
                </div>
                <div
                  v-else-if="cardRows.length > 0"
                  class="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-3 2xl:grid-cols-4"
                >
                  <KnowledgeCard
                    v-for="record in cardRows"
                    :key="record.id"
                    :record="record"
                    :status-saving="statusSavingId === record.id"
                    @documents="openWorkspace"
                    @edit="handleEdit"
                    @grants="handleGrants"
                    @remove="handleRemove"
                    @toggle-status="
                      (record, checked) => handleChangeStatus(checked, record)
                    "
                  />
                </div>
              </Spin>
            </div>

            <div v-if="cardRows.length > 0" class="flex shrink-0 justify-end">
              <Pagination
                v-model:current="cardPage.pageNum"
                v-model:page-size="cardPage.pageSize"
                :page-size-options="['12', '20', '50', '100']"
                :total="cardPage.total"
                show-quick-jumper
                show-size-changer
                size="small"
                @change="() => loadCards()"
              />
            </div>
          </div>
        </div>
      </div>
    </Spin>

    <KnowledgeFormDrawer @created="handleCreated" @reload="() => refresh()" />
    <KnowledgeGrantsModal @reload="() => refresh()" />
  </Page>
</template>
