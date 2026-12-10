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
import { dateCell } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Button, Modal, Popconfirm, Spin, Tag, Upload } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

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
  columns: [
    { type: 'checkbox', width: 48 },
    {
      type: 'seq',
      title: 'pages.ai.skillPackage.columnSeq',
      width: 60,
      align: 'center',
    },
    {
      title: 'pages.ai.skillPackage.columnName',
      field: 'name',
      minWidth: 180,
      showOverflow: 'tooltip',
    },
    {
      title: 'pages.ai.skillPackage.columnVersion',
      field: 'version',
      width: 90,
      align: 'center',
    },
    {
      title: 'pages.ai.skillPackage.columnDescription',
      field: 'description',
      minWidth: 220,
      showOverflow: 'tooltip',
    },
    {
      title: 'pages.ai.skillPackage.columnResources',
      field: 'resources',
      width: 120,
      align: 'center',
      slots: { default: 'resources' },
    },
    {
      title: 'pages.ai.skillPackage.columnStatus',
      field: 'status',
      width: 100,
      align: 'center',
      slots: { default: 'status' },
    },
    {
      title: 'pages.ai.skillPackage.columnCreateTime',
      field: 'createTime',
      width: 170,
      formatter: dateCell,
    },
    {
      title: 'pages.ai.skillPackage.columnAction',
      field: 'action',
      fixed: 'right',
      width: 200,
      resizable: false,
      slots: { default: 'action' },
    },
  ],
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async (_params, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        const keyword = String(values.keyword ?? '').trim();
        tableLoading.value = true;
        try {
          const rows = await aiSkillPackageList({
            name: keyword || undefined,
            status: values.status || undefined,
          });
          return { result: rows, page: { total: rows.length } };
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: { keyField: 'id' },
  toolbarConfig: { slots: { buttons: 'toolbar-left', tools: 'toolbar-right' } },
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

function refreshAfterMutation() {
  tableRef.value?.commitProxy('reload');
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
    refreshAfterMutation();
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

async function handleSetStatus(row: AiSkillPackage, status: '0' | '1') {
  await aiSkillPackageSetStatus({ ids: [row.id], status });
  refreshAfterMutation();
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
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      refreshAfterMutation();
    },
  });
}

async function handleDelete(row: AiSkillPackage) {
  await aiSkillPackageRemove([row.id]);
  tableRef.value?.setCheckboxRow(row, false);
  refreshAfterMutation();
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
          @reset="() => reload()"
          @submit="() => query()"
        >
          <template #toolbar>
            <div class="flex min-w-0 flex-wrap items-center gap-2">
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
              <Button :icon="h(ReloadOutlined)" @click="() => reload()">
                {{ $t('pages.common.refresh') }}
              </Button>
            </div>
          </template>
        </SkillPackageSearch>

        <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            v-bind="gridOptions"
            v-on="gridEvents"
            class="pt-0 pb-2"
          >
            <template #toolbar-left>
              <div class="flex items-baseline gap-2">
                <span class="text-[16px] font-medium">
                  {{ $t('pages.ai.skillPackage.listTitle') }}
                </span>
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
              <div class="flex gap-1">
                <Button size="small" type="link" @click="openDetail(row)">
                  {{ $t('pages.common.view') }}
                </Button>
                <Button
                  v-access:code="['ai:skill:manage']"
                  size="small"
                  type="link"
                  @click="handleSetStatus(row, row.status === '0' ? '1' : '0')"
                >
                  {{
                    row.status === '0'
                      ? $t('pages.common.disable')
                      : $t('pages.common.enable')
                  }}
                </Button>
                <Popconfirm
                  placement="left"
                  :title="$t('pages.ai.skillPackage.deleteContent')"
                  @confirm="handleDelete(row)"
                >
                  <Button
                    v-access:code="['ai:skill:manage']"
                    danger
                    size="small"
                    type="link"
                    @click.stop=""
                  >
                    {{ $t('pages.common.delete') }}
                  </Button>
                </Popconfirm>
              </div>
            </template>
            <template #empty>
              <div class="text-muted-foreground py-10 text-sm">
                {{ $t('pages.ai.skillPackage.emptyHint') }}
              </div>
            </template>
          </VxeGrid>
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
