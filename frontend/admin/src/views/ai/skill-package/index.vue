<script setup lang="ts">
import type {
  AiSkillPackage,
  AiSkillReference,
  AiSkillUploadResult,
  AiSkillVersion,
} from '@/api/ai/skill-package/model';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { defineAsyncComponent, h, ref, useTemplateRef } from 'vue';

import {
  aiSkillPackageDownloadUrl,
  aiSkillPackageInfo,
  aiSkillPackageList,
  aiSkillPackageReferences,
  aiSkillPackageRemove,
  aiSkillPackageSetStatus,
  aiSkillPackageUpload,
  aiSkillPackageVersions,
} from '@/api/ai/skill-package';
import { Page } from '@/components';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { downloadByUrl } from '@/utils/file/download';
import {
  DownloadOutlined,
  HistoryOutlined,
  LinkOutlined,
  PlusOutlined,
  ReloadOutlined,
} from '@antdv-next/icons';
import { CardViewPanel } from '@mud/ui/business/card-view-panel';
import { ViewModeSwitch } from '@mud/ui/business/view-mode-switch';
import { useDualViewList } from '@mud/ui/grid/use-dual-view-list';
import { useI18n } from '@mud/ui/locales';
import {
  Button,
  Drawer,
  Empty,
  Input,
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
import { displayTime, formatBytes, shortSha256 } from './helpers';
import SkillPackageSearch from './skill-package-search.vue';

import '@antdv-next/x-markdown/themes/index.css';

/** Markdown 渲染器（含 markdown-it）独立成异步 chunk，不占首屏体积 */
const XMarkdown = defineAsyncComponent(
  async () => (await import('@antdv-next/x-markdown')).XMarkdown,
);

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const { TextArea } = Input;

/** ZIP 上限与后端 Ai:Skill:MaxPackageBytes 对齐（2MB） */
const MAX_ZIP_BYTES = 2 * 1024 * 1024;

const searchFormRef = ref<InstanceType<typeof SkillPackageSearch>>();
const tableRef = useTemplateRef<VxeGridInstance<AiSkillPackage>>('tableRef');
const tableLoading = ref(false);
const checkedRows = ref<AiSkillPackage[]>([]);
/** 当前正在执行的启停/删除行 ID：按钮 loading + 防止重复点击（失败由运行时统一提示） */
const actionBusyId = ref<null | string>(null);

const gridOptions = withDefaultVxeGridOptions<AiSkillPackage>({
  checkboxConfig: { highlight: true, reserve: true },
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
          return await aiSkillPackageList({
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
 * 卡片与表格共用同一份筛选条件；真分页由后端 PageResult 承载。
 * dayRange 搜索值被转换为 params[beginTime] / params[endTime]（半开区间由后端解释）。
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
  buildQuery: (values, page) => ({
    pageNum: page.pageNum,
    pageSize: page.pageSize,
    name: String(values.keyword ?? '').trim() || undefined,
    status: (values.status || undefined) as '0' | '1' | '-1' | undefined,
    params: values.params,
  }),
  fetch: async (query) => await aiSkillPackageList(query),
  onError: () =>
    window.message.error(t('pages.ai.skillPackage.listLoadFailed')),
  pageSize: 10,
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

// ---------------------------------------------------------------- 上传

const uploadOpen = ref(false);
const uploading = ref(false);
const pendingFile = ref<File | null>(null);
const changeNote = ref('');

/** 前端只做体积预检；包结构、白名单、路径安全由后端校验并给出可翻译错误。 */
function handleUploadFile(file: File) {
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
  pendingFile.value = file;
  changeNote.value = '';
  uploadOpen.value = true;
}

async function confirmUpload() {
  const file = pendingFile.value;
  if (!file) {
    return;
  }
  uploading.value = true;
  try {
    const result = await aiSkillPackageUpload(file, changeNote.value);
    window.message.success(uploadResultText(result));
    uploadOpen.value = false;
    pendingFile.value = null;
    await refresh();
  } catch {
    // 运行时已统一弹出后端返回的可读错误
  } finally {
    uploading.value = false;
  }
}

/** 新建版本 / 幂等命中使用不同文案，避免用户把重复上传误判为失败 */
function uploadResultText(result: AiSkillUploadResult) {
  return result.created
    ? t('pages.ai.skillPackage.uploadCreated', { version: result.version })
    : t('pages.ai.skillPackage.uploadIdempotent', {
        version: result.version,
      });
}

// ---------------------------------------------------------------- 详情

type DetailTab = 'content' | 'overview' | 'resources';

const detailOpen = ref(false);
const detailLoading = ref(false);
const detailRow = ref<AiSkillPackage | null>(null);
const detailTab = ref<DetailTab>('overview');

async function openDetail(row: AiSkillPackage) {
  detailRow.value = row;
  detailTab.value = 'overview';
  detailOpen.value = true;
  detailLoading.value = true;
  try {
    const detail = await aiSkillPackageInfo(row.id);
    if (detail) {
      detailRow.value = detail;
    }
  } catch {
    // 详情拉取失败时保留列表字段展示
  } finally {
    detailLoading.value = false;
  }
}

// ---------------------------------------------------------------- 版本历史

const versionsOpen = ref(false);
const versionsLoading = ref(false);
const versions = ref<AiSkillVersion[]>([]);
const versionActionId = ref<null | string>(null);
const versionsName = ref('skill-package');
/** 版本列表按 Name 聚合，重新拉取需要任一版本行 ID 作为锚点 */
const versionsAnchorId = ref<null | string>(null);

async function openVersionsById(id: string, name?: string) {
  versionsAnchorId.value = id;
  versionsName.value = name ?? 'skill-package';
  versionsOpen.value = true;
  versionsLoading.value = true;
  versions.value = [];
  try {
    versions.value = await aiSkillPackageVersions(id);
  } catch {
    window.message.error(t('pages.ai.skillPackage.loadVersionsFailed'));
  } finally {
    versionsLoading.value = false;
  }
}

async function reloadVersions() {
  const anchor = versionsAnchorId.value;
  if (!anchor) {
    return;
  }
  try {
    versions.value = await aiSkillPackageVersions(anchor);
  } catch {
    window.message.error(t('pages.ai.skillPackage.loadVersionsFailed'));
  }
}

async function handleToggleVersion(version: AiSkillVersion) {
  const status = version.status === '0' ? '1' : '0';
  versionActionId.value = version.id;
  try {
    // 版本抽屉=单版本治理：仅作用于该版本行
    await aiSkillPackageSetStatus({
      ids: [version.id],
      status,
      scope: 'version',
    });
    await reloadVersions();
    await refresh();
  } catch {
    // 引用保护等错误已由运行时统一提示
  } finally {
    versionActionId.value = null;
  }
}

async function handleDeleteVersion(version: AiSkillVersion) {
  versionActionId.value = version.id;
  try {
    await aiSkillPackageRemove([version.id], 'version');
    await reloadVersions();
    await refresh();
  } catch {
    // 被引用时后端消息包含影响面，由运行时统一提示
  } finally {
    versionActionId.value = null;
  }
}

// ---------------------------------------------------------------- 引用影响面

const referencesOpen = ref(false);
const referencesLoading = ref(false);
const references = ref<AiSkillReference[]>([]);

async function openReferences(row: AiSkillPackage) {
  referencesOpen.value = true;
  referencesLoading.value = true;
  references.value = [];
  try {
    references.value = await aiSkillPackageReferences(row.id);
  } catch {
    window.message.error(t('pages.ai.skillPackage.loadReferencesFailed'));
  } finally {
    referencesLoading.value = false;
  }
}

// ---------------------------------------------------------------- 下载

async function handleDownload(
  row: AiSkillPackage | AiSkillVersion,
  name?: string,
) {
  const id = String(row.id);
  try {
    const url = await aiSkillPackageDownloadUrl(id);
    downloadByUrl({
      fileName: `${name ?? 'skill-package'}-v${row.version}.zip`,
      url,
    });
  } catch {
    window.message.error(t('pages.ai.skillPackage.downloadFailed'));
  }
}

// ---------------------------------------------------------------- 启停 / 删除

async function handleToggleStatus(row: AiSkillPackage) {
  await handleSetStatus(row, row.status === '0' ? '1' : '0');
}

async function handleSetStatus(row: AiSkillPackage, status: '0' | '1') {
  if (actionBusyId.value) {
    return;
  }
  actionBusyId.value = row.id;
  try {
    // 列表/卡片=整包：作用于该技能名下全部版本，避免漏掉被引用的旧版本
    await aiSkillPackageSetStatus({ ids: [row.id], status, scope: 'package' });
    await refresh();
  } catch {
    // 引用保护等可读错误已由运行时统一提示，这里只负责复位 loading
  } finally {
    actionBusyId.value = null;
  }
}

function handleBatchStatus(status: '0' | '1') {
  const records = getCheckedRows();
  if (records.length === 0 || actionBusyId.value) {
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
      actionBusyId.value = records[0]?.id ?? null;
      try {
        await aiSkillPackageSetStatus({
          ids: records.map((item) => item.id),
          status,
          scope: 'package',
        });
        // 清空表格选中态后同步本地引用，否则批量按钮仍持有已操作行
        tableRef.value?.clearCheckboxRow();
        tableRef.value?.clearCheckboxReserve();
        checkedRows.value = [];
        window.message.success(
          t('pages.ai.skillPackage.batchDone', { count: records.length }),
        );
        await refresh();
      } catch {
        // 失败保留选中态，便于用户调整后重试
      } finally {
        actionBusyId.value = null;
      }
    },
  });
}

function confirmDelete(done: () => Promise<void>) {
  window.modal.confirm({
    title: t('pages.ai.skillPackage.deleteContent'),
    okType: 'danger',
    onOk: async () => {
      try {
        await done();
        await refresh();
      } catch {
        // 被引用时后端返回影响面，运行时已统一提示
      }
    },
  });
}

async function handleDelete(row: AiSkillPackage) {
  confirmDelete(async () => {
    actionBusyId.value = row.id;
    try {
      await aiSkillPackageRemove([row.id], 'package');
      tableRef.value?.setCheckboxRow(row, false);
      checkedRows.value = checkedRows.value.filter(
        (item) => item.id !== row.id,
      );
    } finally {
      actionBusyId.value = null;
    }
  });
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
                    handleUploadFile(file);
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
                  v-access:code="['ai:skill:list']"
                  :icon="h(HistoryOutlined)"
                  @click="openVersionsById(row.id, row.name)"
                >
                  {{ $t('pages.ai.skillPackage.versionHistory') }}
                </action-button>
                <action-button
                  v-access:code="['ai:skill:list']"
                  :icon="h(DownloadOutlined)"
                  @click="handleDownload(row, row.name)"
                >
                  {{ $t('pages.ai.skillPackage.actionDownload') }}
                </action-button>
                <action-button
                  v-access:code="['ai:skill:manage']"
                  :loading="actionBusyId === row.id"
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
                    :loading="actionBusyId === row.id"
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
                :busy="actionBusyId === record.id"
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

    <!-- 上传确认：选文件后先确认，changeNote 作为版本备注 -->
    <Modal
      v-model:open="uploadOpen"
      :confirm-loading="uploading"
      :title="$t('pages.ai.skillPackage.uploadConfirmTitle')"
      :width="520"
      @ok="confirmUpload"
    >
      <div class="flex flex-col gap-3 pt-2 text-sm">
        <div class="text-muted-foreground">
          {{ $t('pages.ai.skillPackage.uploadConfirmContent') }}
        </div>
        <div class="font-mono text-xs">{{ pendingFile?.name }}</div>
        <TextArea
          v-model:value="changeNote"
          :placeholder="$t('pages.ai.skillPackage.changeNotePlaceholder')"
          :maxlength="500"
          :rows="2"
        />
      </div>
    </Modal>

    <!-- 详情：概览 / 正文 / 资源 -->
    <Modal
      v-model:open="detailOpen"
      :footer="null"
      :title="$t('pages.ai.skillPackage.detailTitle')"
      :width="760"
    >
      <Spin v-if="detailLoading" :spinning="true" />
      <div v-else-if="detailRow" class="flex flex-col gap-3 text-sm">
        <div class="flex flex-wrap items-center gap-2">
          <span class="text-base font-medium">{{ detailRow.name }}</span>
          <Tag color="blue">v{{ detailRow.version }}</Tag>
          <Tag :color="detailRow.status === '0' ? 'green' : 'default'">
            {{
              $t(
                detailRow.status === '0'
                  ? 'pages.ai.skillPackage.statusEnabled'
                  : 'pages.ai.skillPackage.statusDisabled',
              )
            }}
          </Tag>
          <span class="flex-1" />
          <Button
            v-access:code="['ai:skill:list']"
            :icon="h(LinkOutlined)"
            size="small"
            @click="openReferences(detailRow)"
          >
            {{ $t('pages.ai.skillPackage.references') }}
          </Button>
          <Button
            v-access:code="['ai:skill:list']"
            :icon="h(HistoryOutlined)"
            size="small"
            @click="openVersionsById(detailRow.id, detailRow.name)"
          >
            {{ $t('pages.ai.skillPackage.versionHistory') }}
          </Button>
          <Button
            v-access:code="['ai:skill:list']"
            :icon="h(DownloadOutlined)"
            size="small"
            @click="handleDownload(detailRow, detailRow.name)"
          >
            {{ $t('pages.ai.skillPackage.actionDownload') }}
          </Button>
        </div>

        <div class="flex gap-4 text-xs font-medium">
          <button
            v-for="tab in ['overview', 'content', 'resources'] as DetailTab[]"
            :key="tab"
            class="border-b-2 pb-1"
            :class="
              detailTab === tab
                ? 'border-primary text-primary'
                : 'text-muted-foreground border-transparent'
            "
            @click="detailTab = tab"
          >
            {{
              $t(
                `pages.ai.skillPackage.tab${tab.slice(0, 1).toUpperCase()}${tab.slice(1)}`,
              )
            }}
          </button>
        </div>

        <div v-if="detailTab === 'overview'" class="flex flex-col gap-2">
          <div class="text-muted-foreground">{{ detailRow.description }}</div>
          <dl class="grid grid-cols-2 gap-x-6 gap-y-2 text-xs md:grid-cols-3">
            <div>
              <dt class="text-muted-foreground">
                {{ $t('pages.ai.skillPackage.columnVersion') }}
              </dt>
              <dd>v{{ detailRow.version }}</dd>
            </div>
            <div>
              <dt class="text-muted-foreground">
                {{ $t('pages.ai.skillPackage.overviewVersionCount') }}
              </dt>
              <dd>{{ detailRow.versionCount ?? 1 }}</dd>
            </div>
            <div>
              <dt class="text-muted-foreground">
                {{ $t('pages.ai.skillPackage.overviewSize') }}
              </dt>
              <dd>{{ formatBytes(detailRow.sizeBytes) }}</dd>
            </div>
            <div>
              <dt class="text-muted-foreground">
                {{ $t('pages.ai.skillPackage.overviewCreateTime') }}
              </dt>
              <dd>{{ displayTime(null, detailRow.createTime) }}</dd>
            </div>
            <div>
              <dt class="text-muted-foreground">
                {{ $t('pages.ai.skillPackage.overviewUpdateTime') }}
              </dt>
              <dd>
                {{ displayTime(detailRow.updateTime, detailRow.createTime) }}
              </dd>
            </div>
            <div class="col-span-2 md:col-span-3">
              <dt class="text-muted-foreground">
                {{ $t('pages.ai.skillPackage.overviewSha256') }}
              </dt>
              <dd class="font-mono break-all">{{ detailRow.sha256 }}</dd>
            </div>
            <div v-if="detailRow.remark" class="col-span-2 md:col-span-3">
              <dt class="text-muted-foreground">
                {{ $t('pages.ai.skillPackage.overviewRemark') }}
              </dt>
              <dd>{{ detailRow.remark }}</dd>
            </div>
          </dl>
        </div>

        <div
          v-else-if="detailTab === 'content'"
          class="x-markdown-light max-h-[52vh] overflow-auto rounded border p-3 text-sm"
        >
          <XMarkdown
            v-if="detailRow.content"
            :content="detailRow.content"
            class="x-markdown-light"
          />
          <span v-else class="text-muted-foreground">
            {{ $t('pages.ai.skillPackage.contentEmpty') }}
          </span>
        </div>

        <div v-else class="max-h-[52vh] overflow-auto">
          <table
            v-if="detailRow.resourceDetails?.length"
            class="w-full text-left text-xs"
          >
            <thead class="text-muted-foreground">
              <tr>
                <th class="py-1 pr-3 font-normal">
                  {{ $t('pages.ai.skillPackage.resourcePath') }}
                </th>
                <th class="py-1 pr-3 font-normal">
                  {{ $t('pages.ai.skillPackage.resourceBytes') }}
                </th>
                <th class="py-1 font-normal">
                  {{ $t('pages.ai.skillPackage.resourceSummary') }}
                </th>
              </tr>
            </thead>
            <tbody>
              <tr
                v-for="resource in detailRow.resourceDetails"
                :key="resource.path"
                class="border-t"
              >
                <td class="py-1 pr-3 font-mono">{{ resource.path }}</td>
                <td class="py-1 pr-3">{{ formatBytes(resource.bytes) }}</td>
                <td class="text-muted-foreground py-1">
                  {{ resource.summary || '-' }}
                </td>
              </tr>
            </tbody>
          </table>
          <Empty
            v-else
            :description="$t('pages.ai.skillPackage.resourcesEmpty')"
          />
        </div>
      </div>
    </Modal>

    <!-- 版本历史 -->
    <Drawer
      v-model:open="versionsOpen"
      :title="$t('pages.ai.skillPackage.versionHistory')"
      :width="720"
    >
      <Spin :spinning="versionsLoading" />
      <div class="flex flex-col gap-2">
        <div
          v-for="version in versions"
          :key="version.id"
          class="flex flex-wrap items-center gap-2 rounded border p-2 text-sm"
        >
          <span class="font-mono font-medium">v{{ version.version }}</span>
          <Tag v-if="version.isLatest" color="blue">
            {{ $t('pages.ai.skillPackage.versionLatest') }}
          </Tag>
          <Tag :color="version.status === '0' ? 'green' : 'default'">
            {{
              $t(
                version.status === '0'
                  ? 'pages.ai.skillPackage.statusEnabled'
                  : 'pages.ai.skillPackage.statusDisabled',
              )
            }}
          </Tag>
          <span class="text-muted-foreground text-xs">
            {{ shortSha256(version.sha256) }} ·
            {{ formatBytes(version.sizeBytes) }}
          </span>
          <span class="text-muted-foreground text-xs">
            {{ displayTime(null, version.createTime) }}
          </span>
          <span class="flex-1" />
          <Button
            v-access:code="['ai:skill:list']"
            :icon="h(DownloadOutlined)"
            size="small"
            @click="handleDownload(version, versionsName)"
          >
            {{ $t('pages.ai.skillPackage.actionDownload') }}
          </Button>
          <Button
            v-access:code="['ai:skill:manage']"
            :disabled="versionActionId === version.id"
            :loading="versionActionId === version.id"
            size="small"
            @click="handleToggleVersion(version)"
          >
            {{
              version.status === '0'
                ? $t('pages.common.disable')
                : $t('pages.common.enable')
            }}
          </Button>
          <Popconfirm
            placement="left"
            :title="$t('pages.ai.skillPackage.deleteContent')"
            @confirm="handleDeleteVersion(version)"
          >
            <Button
              v-access:code="['ai:skill:manage']"
              danger
              :disabled="versionActionId === version.id"
              :loading="versionActionId === version.id"
              size="small"
              @click.stop=""
            >
              {{ $t('pages.common.delete') }}
            </Button>
          </Popconfirm>
        </div>
      </div>
    </Drawer>

    <!-- 引用影响面 -->
    <Drawer
      v-model:open="referencesOpen"
      :title="$t('pages.ai.skillPackage.references')"
      :width="560"
    >
      <Spin :spinning="referencesLoading" />
      <div class="flex flex-col gap-2">
        <div
          v-for="reference in references"
          :key="`${reference.agentId}-${reference.versionNo}`"
          class="flex items-center gap-2 rounded border p-2 text-sm"
        >
          <span class="font-medium">{{ reference.agentName }}</span>
          <span class="text-muted-foreground text-xs">
            v{{ reference.versionNo }}
          </span>
          <Tag :color="reference.status === '0' ? 'green' : 'default'">
            {{
              $t(
                reference.status === '0'
                  ? 'pages.ai.skillPackage.statusEnabled'
                  : 'pages.ai.skillPackage.statusDisabled',
              )
            }}
          </Tag>
        </div>
        <Empty
          v-if="!referencesLoading && references.length === 0"
          :description="$t('pages.ai.skillPackage.referencesEmpty')"
        />
        <div class="text-muted-foreground text-xs">
          {{ $t('pages.ai.skillPackage.deleteReferencedHint') }}
        </div>
      </div>
    </Drawer>
  </Page>
</template>
