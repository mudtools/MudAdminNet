<script setup lang="ts">
import type { PageQuery } from '@/api/common';
import type { JobLog } from '@/api/monitor/joblog/model';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import type { JobLogFilter } from '../shared';

import { computed, h, ref, useTemplateRef, watch } from 'vue';
import { useRouter } from 'vue-router';

import {
  jobLogClean,
  jobLogDelete,
  jobLogExport,
  jobLogList,
} from '@/api/monitor/joblog';
import { ExportButton, useVbenDrawer } from '@/components';
import {
  addSortParams,
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { $t } from '@/locales';
import { confirmDeleteModal } from '@/utils/modal';
import {
  ClearOutlined,
  DeleteOutlined,
  RobotOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Space, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { aiChatRoute, buildLogAskPrompt } from '../ask-ai';
import { columns } from './job-log-columns';
import JobLogDetailDrawer from './job-log-detail-drawer.vue';
import JobLogSearchForm from './job-log-search.vue';

const props = defineProps<{
  /** 父级带入的任务预筛（任务名 + 分组，来自「任务」或「概览-失败 Top5」下钻） */
  jobFilter?: JobLogFilter;
}>();

const emit = defineEmits<{
  /** 手动改填任务预筛：同步回父级路由 query */
  changeFilter: [filter: JobLogFilter];
  /** 清除任务预筛（关闭标签 / 重置 / 清空任务条件提交） */
  clearFilter: [];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const router = useRouter();
const searchFormRef = ref<InstanceType<typeof JobLogSearchForm>>();
const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<JobLog>({
  checkboxConfig: {
    highlight: true,
    reserve: true,
    trigger: 'row',
  },
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page, sorts }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        tableLoading.value = true;
        try {
          const params: PageQuery = {
            pageNum: page.currentPage,
            pageSize: page.pageSize,
            ...values,
          };
          addSortParams(params, sorts);
          return await jobLogList(params);
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: {
    keyField: 'jobLogId',
  },
  sortConfig: {
    remote: true,
    multiple: true,
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
    },
  },
  id: 'monitor-scheduler-joblog',
});

const tableRef = useTemplateRef<VxeGridInstance<JobLog>>('tableRef');
const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);
const checkedRows = ref<JobLog[]>([]);

const gridEvents: VxeGridListeners = {
  checkboxAll: syncCheckedRows,
  checkboxChange: syncCheckedRows,
  sortChange: () => query(),
};

const [JobLogDetailDrawerComp, drawerApi] = useVbenDrawer({
  connectedComponent: JobLogDetailDrawer,
});

const presetChipText = computed(() => {
  const name = props.jobFilter?.jobName;
  const group = props.jobFilter?.jobGroup;
  if (name && group) {
    return t('pages.monitor.scheduler.log.presetChipWithGroup', {
      group,
      name,
    });
  }
  if (name) {
    return t('pages.monitor.scheduler.log.presetChip', { name });
  }
  return group
    ? t('pages.monitor.scheduler.log.presetChipGroup', { group })
    : '';
});

// 父级带入预筛：写入搜索表单后重新查询（Tab 首次渲染时也生效）。
// flush:'post' 必须保留：immediate + 默认 pre 时子组件（搜索表单/表格）尚未挂载，
// setJobFilter 与 commitProxy 都会静默失效，随后的 autoLoad 会丢掉任务筛选。
watch(
  () => props.jobFilter,
  (filter, previous) => {
    if (!filter) {
      // 仅从「有预筛」变为「无预筛」时清理表单并重查；首次挂载无预筛交给 autoLoad
      if (previous) {
        searchFormRef.value?.setJobFilter?.({});
        void reload();
      }
      return;
    }
    const jobGroup = filter.jobGroup ?? '';
    const jobName = filter.jobName ?? '';
    searchFormRef.value?.setJobFilter?.({ jobGroup, jobName });
    void reload({
      jobGroup: jobGroup || undefined,
      jobName: jobName || undefined,
    });
  },
  { flush: 'post', immediate: true },
);

function handlePreview(record: JobLog) {
  drawerApi.setData({ record });
  drawerApi.open();
}

/** 深链到 AI 对话并预置日志上下文（不直接发送，由用户确认） */
function askAi(record: JobLog) {
  void router.push(aiChatRoute(buildLogAskPrompt(record)));
}

function handleClear() {
  confirmDeleteModal({
    onValidated: async () => {
      await jobLogClean();
      await reload();
    },
  });
}

async function handleDelete() {
  const rows = getCheckedRows();
  const ids = rows.map((row: JobLog) => row.jobLogId);
  window.modal.confirm({
    title: t('pages.common.tip'),
    okType: 'danger',
    content: t('pages.monitor.scheduler.log.deleteConfirm', {
      count: ids.length,
    }),
    onOk: async () => {
      await jobLogDelete(ids);
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      await query();
    },
  });
}

function handleSearchSubmit(data: Record<string, any>) {
  const jobName = String(data.jobName ?? '').trim();
  const jobGroup = String(data.jobGroup ?? '').trim();
  const preset = props.jobFilter;
  if (preset) {
    if (!jobName && !jobGroup) {
      emit('clearFilter');
      return;
    }
    if (
      jobName !== (preset.jobName ?? '') ||
      jobGroup !== (preset.jobGroup ?? '')
    ) {
      emit('changeFilter', {
        jobGroup: jobGroup || undefined,
        jobName: jobName || undefined,
      });
      return;
    }
  }
  void reload(data);
}

async function buildExportParams() {
  return (await searchFormRef.value?.getValues()) ?? {};
}

function handleSearchReset() {
  if (props.jobFilter) {
    emit('clearFilter');
    return;
  }
  void reload();
}

function getCheckedRows() {
  const table = tableRef.value;
  if (!table) {
    return [];
  }
  return [
    ...table.getCheckboxRecords(),
    ...table.getCheckboxReserveRecords(),
  ] as JobLog[];
}

function syncCheckedRows() {
  checkedRows.value = getCheckedRows();
}

defineExpose({ reload });
</script>

<template>
  <div class="h-full min-h-0">
    <Spin
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
      :spinning="tableLoading"
      size="large"
      :delay="300"
    >
      <div class="flex h-full min-h-0 flex-col gap-3">
        <JobLogSearchForm
          ref="searchFormRef"
          class="shrink-0"
          @submit="handleSearchSubmit"
          @reset="handleSearchReset"
        >
          <template #toolbar>
            <Space>
              <ExportButton
                :api="jobLogExport"
                :file-name="$t('pages.monitor.scheduler.log.exportName')"
                :permission="['monitor:jobLog:export']"
                :params="buildExportParams"
              />
              <a-button
                v-access:code="['monitor:jobLog:remove']"
                :icon="h(ClearOutlined)"
                @click="handleClear"
              >
                {{ $t('pages.common.clear') }}
              </a-button>
              <a-button
                :disabled="checkedRows.length === 0"
                danger
                type="primary"
                v-access:code="['monitor:jobLog:remove']"
                :icon="h(DeleteOutlined)"
                @click="handleDelete"
              >
                {{ $t('pages.common.delete') }}
              </a-button>
            </Space>
          </template>
        </JobLogSearchForm>
        <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            class="pt-0 pb-2"
            v-bind="gridOptions"
            v-on="gridEvents"
          >
            <template #toolbar-left>
              <div class="flex min-w-0 flex-wrap items-center gap-2">
                <div class="text-[16px] font-medium">
                  {{ $t('pages.monitor.scheduler.log.list') }}
                </div>
                <Tag
                  v-if="presetChipText"
                  closable
                  color="blue"
                  @close="emit('clearFilter')"
                >
                  {{ presetChipText }}
                </Tag>
              </div>
            </template>
            <template #action="{ row }">
              <action-button
                v-access:code="['monitor:jobLog:list']"
                @click.stop="handlePreview(row)"
              >
                {{ $t('pages.common.preview') }}
              </action-button>
              <action-button
                v-access:code="['ai:chat:use']"
                :icon="h(RobotOutlined)"
                @click.stop="askAi(row)"
              >
                {{ $t('pages.monitor.scheduler.log.askAi') }}
              </action-button>
            </template>
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>
        </div>
      </div>
    </Spin>
    <JobLogDetailDrawerComp />
  </div>
</template>
