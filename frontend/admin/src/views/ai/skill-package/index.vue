<script setup lang="ts">
import type { AiSkillPackage } from '@/api/ai/skill-package/model';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { h, ref, useTemplateRef } from 'vue';

import {
  aiSkillPackageInfo,
  aiSkillPackageList,
  aiSkillPackageRemove,
  aiSkillPackageSetStatus,
  aiSkillPackageUpload,
} from '@/api/ai/skill-package';
import { Page } from '@/components';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { PlusOutlined, ReloadOutlined } from '@antdv-next/icons';
import { CardViewPanel } from '@mud/ui/business/card-view-panel';
import { ViewModeSwitch } from '@mud/ui/business/view-mode-switch';
import { useDualViewList } from '@mud/ui/grid/use-dual-view-list';
import { useI18n } from '@mud/ui/locales';
import {
  Button,
  Modal,
  Popconfirm,
  Space,
  Spin,
  Tag,
  Upload,
} from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import AiSkillPackageCard from './ai-skill-package-card.vue';
import { columns } from './data';
import SkillPackageSearch from './skill-package-search.vue';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

/** ZIP 上限与后端 Ai:Skill:MaxPackageBytes 对齐（2MB） */
const MAX_ZIP_BYTES = 2 * 1024 * 1024;

const searchFormRef = ref<InstanceType<typeof SkillPackageSearch>>();
const tableRef = useTemplateRef<VxeGridInstance<AiSkillPackage>>('tableRef');
const tableLoading = ref(false);
const checkedRows = ref<AiSkillPackage[]>([]);
const uploading = ref(false);

const gridOptions = withDefaultVxeGridOptions<AiSkillPackage>({
  checkboxConfig: { highlight: true, reserve: true },
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async (_params, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        tableLoading.value = true;
        try {
          const rows = await aiSkillPackageList({
            name: String(values.keyword ?? '').trim() || undefined,
            status: (values.status || undefined) as '0' | '1' | undefined,
          });
          return { result: rows, page: { total: rows.length } };
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: { keyField: 'id' },
  toolbarConfig: { slots: { buttons: 'toolbar-left' } },
  id: 'ai-skill-package-index',
});

const gridEvents: VxeGridListeners = {
  checkboxAll: syncCheckedRows,
  checkboxChange: syncCheckedRows,
};

const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);

/**
 * 卡片与表格共用同一份筛选条件；表格侧交给 vxe 代理查询。
 * 技能包清单由后端一次下发全量，不做分页。
 */
const {
  viewMode,
  cardRows,
  cardLoading,
  cardPage,
  refresh,
  handleSearchSubmit,
  handleSearchReset,
  nextPage,
  previousPage,
  totalPages,
} = useDualViewList<AiSkillPackage>({
  buildQuery: (values) => ({
    name: String(values.keyword ?? '').trim() || undefined,
    status: (values.status || undefined) as '0' | '1' | undefined,
  }),
  fetch: async (params) => ({ rows: await aiSkillPackageList(params) }),
  onError: () =>
    window.message.error(t('pages.ai.skillPackage.listLoadFailed')),
  paged: false,
  // 表格被销毁后选中态失效，清空避免批量按钮持有过期行
  onViewChange: (mode) => {
    if (mode === 'card') {
      checkedRows.value = [];
    }
  },
  table: {
    refresh: () => query(),
    search: (values) => reload(values),
  },
});

function getCheckedRows() {
  const table = tableRef.value;
  if (!table) {
    return [];
  }
  return [
    ...table.getCheckboxRecords(),
    ...table.getCheckboxReserveRecords(),
  ] as AiSkillPackage[];
}

function syncCheckedRows() {
  checkedRows.value = getCheckedRows();
}

/** 前端只做体积预检；包结构、白名单、路径安全由后端校验并给出可翻译错误。 */
async function handleUploadFile(file: File) {
  if (file.size <= 0) {
    window.message.error(t('pages.ai.skillPackage.uploadEmpty'));
    return;
  }
  if (file.size > MAX_ZIP_BYTES) {
    window.message.error(
      t('pages.ai.skillPackage.uploadTooLarge', {
        max: `${MAX_ZIP_BYTES / 1024 / 1024}MB`,
      }),
    );
    return;
  }
  uploading.value = true;
  try {
    await aiSkillPackageUpload(file);
    await refresh();
  } catch {
    // 运行时已统一弹出后端返回的可读错误
  } finally {
    uploading.value = false;
  }
}

const detailOpen = ref(false);
const detailRow = ref<AiSkillPackage | null>(null);

async function openDetail(row: AiSkillPackage) {
  detailRow.value = row;
  detailOpen.value = true;
  try {
    const detail = await aiSkillPackageInfo(row.id);
    if (detail) {
      detailRow.value = detail;
    }
  } catch {
    // 详情拉取失败时保留列表字段展示
  }
}

async function handleToggleStatus(row: AiSkillPackage) {
  await handleSetStatus(row, row.status === '0' ? '1' : '0');
}

async function handleSetStatus(row: AiSkillPackage, status: '0' | '1') {
  await aiSkillPackageSetStatus({ ids: [row.id], status });
  await refresh();
}

function handleBatchStatus(status: '0' | '1') {
  const records = getCheckedRows();
  if (records.length === 0) {
    return;
  }
  window.modal.confirm({
    title: t('pages.ai.skillPackage.batchStatusTitle', {
      status: t(
        status === '0'
          ? 'pages.ai.skillPackage.statusEnabled'
          : 'pages.ai.skillPackage.statusDisabled',
      ),
    }),
    content: t('pages.ai.skillPackage.batchStatusConfirm', {
      count: records.length,
    }),
    okText: t('pages.common.ok'),
    cancelText: t('pages.common.cancel'),
    onOk: async () => {
      await aiSkillPackageSetStatus({
        ids: records.map((item) => item.id),
        status,
      });
      // 清空表格选中态后同步本地引用，否则批量按钮仍持有已操作行
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      checkedRows.value = [];
      await refresh();
    },
  });
}

async function handleDelete(row: AiSkillPackage) {
  await aiSkillPackageRemove([row.id]);
  tableRef.value?.setCheckboxRow(row, false);
  checkedRows.value = checkedRows.value.filter((item) => item.id !== row.id);
  await refresh();
}
</script>

<template>
  <Page :auto-content-height="true">
    <Spin
      :delay="200"
      size="large"
      :spinning="tableLoading"
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
    >
      <div class="flex h-full flex-col gap-3">
        <SkillPackageSearch
          ref="searchFormRef"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        >
          <template #toolbar>
            <div class="flex min-w-0 flex-wrap items-center gap-2">
              <ViewModeSwitch v-model="viewMode" />
              <span class="bg-border mx-1 h-5 w-px shrink-0" />
              <Upload
                v-access:code="['ai:skill:manage']"
                accept=".zip"
                :before-upload="
                  (file: File) => {
                    void handleUploadFile(file);
                    return false;
                  }
                "
                :show-upload-list="false"
              >
                <Button
                  :icon="h(PlusOutlined)"
                  :loading="uploading"
                  type="primary"
                >
                  {{ $t('pages.ai.skillPackage.upload') }}
                </Button>
              </Upload>
              <!-- 批量启停依赖表格勾选，仅表格视图提供入口 -->
              <template v-if="viewMode === 'table'">
                <Button
                  v-access:code="['ai:skill:manage']"
                  :disabled="checkedRows.length === 0"
                  @click="() => handleBatchStatus('0')"
                >
                  {{ $t('pages.ai.skillPackage.batchEnable') }}
                </Button>
                <Button
                  v-access:code="['ai:skill:manage']"
                  danger
                  :disabled="checkedRows.length === 0"
                  @click="() => handleBatchStatus('1')"
                >
                  {{ $t('pages.ai.skillPackage.batchDisable') }}
                </Button>
              </template>
              <Button :icon="h(ReloadOutlined)" @click="() => refresh()">
                {{ $t('pages.common.refresh') }}
              </Button>
            </div>
          </template>
        </SkillPackageSearch>

        <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            v-if="viewMode === 'table'"
            ref="tableRef"
            v-bind="gridOptions"
            v-on="gridEvents"
            class="pt-0 pb-2"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.ai.skillPackage.listTitle') }}
              </div>
            </template>
            <template #resources="{ row }">
              {{ row.resources?.length ?? 0 }}
            </template>
            <template #status="{ row }">
              <Tag :color="row.status === '0' ? 'green' : 'default'">
                {{
                  $t(
                    row.status === '0'
                      ? 'pages.ai.skillPackage.statusEnabled'
                      : 'pages.ai.skillPackage.statusDisabled',
                  )
                }}
              </Tag>
            </template>
            <template #action="{ row }">
              <Space>
                <action-button @click="openDetail(row)">
                  {{ $t('pages.common.info') }}
                </action-button>
                <action-button
                  v-access:code="['ai:skill:manage']"
                  @click="handleToggleStatus(row)"
                >
                  {{
                    row.status === '0'
                      ? $t('pages.common.disable')
                      : $t('pages.common.enable')
                  }}
                </action-button>
                <Popconfirm
                  placement="left"
                  :title="$t('pages.ai.skillPackage.deleteContent')"
                  @confirm="handleDelete(row)"
                >
                  <action-button
                    v-access:code="['ai:skill:manage']"
                    danger
                    @click.stop=""
                  >
                    {{ $t('pages.common.delete') }}
                  </action-button>
                </Popconfirm>
              </Space>
            </template>
            <template #empty>
              <div class="text-muted-foreground py-10 text-sm">
                {{ $t('pages.ai.skillPackage.emptyHint') }}
              </div>
            </template>
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>

          <CardViewPanel
            v-else
            :empty-text="$t('pages.ai.skillPackage.emptyHint')"
            :loading="cardLoading"
            :page-num="cardPage.pageNum"
            :rows="cardRows"
            :total-pages="totalPages"
            @next="nextPage"
            @prev="previousPage"
          >
            <template #default="{ record }">
              <AiSkillPackageCard
                :record="record"
                @detail="openDetail"
                @remove="handleDelete"
                @toggle-status="handleToggleStatus"
              />
            </template>
          </CardViewPanel>
        </div>
      </div>
    </Spin>

    <Modal
      v-model:open="detailOpen"
      :footer="null"
      :title="$t('pages.ai.skillPackage.detailTitle')"
      width="640px"
    >
      <div v-if="detailRow" class="flex flex-col gap-2 text-sm">
        <div class="font-medium">{{ detailRow.name }}</div>
        <div class="text-muted-foreground">{{ detailRow.description }}</div>
        <div class="text-muted-foreground text-xs">
          {{ $t('pages.ai.skillPackage.resourceCount') }}：{{
            detailRow.resources?.length ?? 0
          }}
        </div>
        <ul class="text-muted-foreground list-disc pl-5 text-xs">
          <li v-for="path in detailRow.resources ?? []" :key="path">
            {{ path }}
          </li>
        </ul>
      </div>
    </Modal>
  </Page>
</template>
