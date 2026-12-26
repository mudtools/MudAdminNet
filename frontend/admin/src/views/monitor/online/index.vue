<script setup lang="ts">
import type { OnlineUser } from '@/api/monitor/online/model';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import {
  h,
  onActivated,
  onDeactivated,
  onMounted,
  onUnmounted,
  ref,
  useTemplateRef,
} from 'vue';

import { forceLogout, onlineList } from '@/api/monitor/online';
import { Page } from '@/components';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { ReloadOutlined } from '@antdv-next/icons';
import { Button, Popconfirm, Spin, Tag, Tooltip } from 'antdv-next';
import dayjs from 'dayjs';
import { slice } from 'lodash-es';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';
import OnlineSearchForm from './online-search.vue';

/** 自动刷新间隔，与 server / scheduler 监控页保持一致的盯守节奏 */
const REFRESH_INTERVAL_MS = 30_000;

const searchFormRef = ref<InstanceType<typeof OnlineSearchForm>>();

const onlineCount = ref(0);
const tableLoading = ref(false);
const lastRefreshedAt = ref<string>();

let refreshTimer: ReturnType<typeof setInterval> | undefined;
// 首挂时 onMounted 与 onActivated 会连续触发，首激活只做计时器启动，避免双请求
let activatedOnce = false;

const gridOptions = withDefaultVxeGridOptions<OnlineUser>({
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      // 后端其实是一个假分页 返回的是全部数据
      query: async ({ page }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        tableLoading.value = true;
        try {
          const resp = await onlineList({
            ...values,
          });
          // 设置在线数
          onlineCount.value = resp.total;
          lastRefreshedAt.value = dayjs().format('YYYY-MM-DD HH:mm:ss');

          const { currentPage, pageSize } = page;
          // 当前需要截取的index -> 当前page-1 * 每页条数
          const currentIndex = (currentPage - 1) * pageSize;
          // 当前需要截取的endIndex -> currentIndex + 每页条数
          const endIndex = currentIndex + pageSize;
          // 截取区间内的数据
          const sliceRows = slice(resp.rows, currentIndex, endIndex);
          resp.rows = sliceRows;

          return resp;
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  scrollY: {
    enabled: true,
    gt: 0,
  },
  rowConfig: {
    keyField: 'tokenId',
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
      tools: 'toolbar-right',
    },
  },
  id: 'monitor-online-index',
});

const gridEvents: VxeGridListeners = {};

const tableRef = useTemplateRef<VxeGridInstance<OnlineUser>>('tableRef');
const { query, reload } = useTableQuery(searchFormRef, tableRef);

function stopAutoRefresh() {
  if (refreshTimer !== undefined) {
    clearInterval(refreshTimer);
    refreshTimer = undefined;
  }
}

function startAutoRefresh() {
  stopAutoRefresh();
  refreshTimer = setInterval(() => {
    void refresh();
  }, REFRESH_INTERVAL_MS);
}

/** 当前页刷新；失败保留上一次快照，错误提示由 runtime.http 统一给出 */
async function refresh() {
  try {
    await query();
  } catch {
    // 单次轮询失败不得中断盯守，也不得清空表格
  }
}

/** 手动刷新：拉取最新状态并重置自动刷新计时起点 */
async function handleManualRefresh() {
  await refresh();
  startAutoRefresh();
}

onMounted(startAutoRefresh);

onActivated(() => {
  if (!activatedOnce) {
    activatedOnce = true;
    startAutoRefresh();
    return;
  }
  void refresh();
  startAutoRefresh();
});

onDeactivated(stopAutoRefresh);

onUnmounted(stopAutoRefresh);

async function handleForceOffline(row: OnlineUser) {
  await forceLogout(row.tokenId);
  // 账号级全撤会清掉该账号所有行，回第一页刷新避免原页被清空后停在空白页码
  await reload();
}

function handleSearchSubmit(data: Record<string, any>) {
  reload(data);
}

function handleSearchReset() {
  reload();
}
</script>

<template>
  <Page :auto-content-height="true">
    <Spin
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
      :spinning="tableLoading"
      size="large"
      :delay="300"
    >
      <div class="flex h-full flex-col gap-3">
        <OnlineSearchForm
          ref="searchFormRef"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        />
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            class="pt-0 pb-2"
            v-bind="gridOptions"
            v-on="gridEvents"
          >
            <template #toolbar-left>
              <div class="mr-1 pl-1 text-[1rem]">
                <div>
                  {{ $t('pages.monitor.online.list') }}
                  <span class="text-primary font-bold">
                    {{
                      $t('pages.monitor.online.onlineCount', {
                        count: onlineCount,
                      })
                    }}
                  </span>
                </div>
              </div>
            </template>
            <template #toolbar-right>
              <div class="flex items-center gap-2">
                <span class="text-muted-foreground text-xs">
                  {{
                    $t('pages.monitor.online.lastRefresh', {
                      time: lastRefreshedAt ?? '-',
                    })
                  }}
                </span>
                <Button
                  :icon="h(ReloadOutlined)"
                  size="small"
                  @click="handleManualRefresh"
                >
                  {{ $t('pages.common.refresh') }}
                </Button>
              </div>
            </template>
            <template #current="{ row }">
              <Tag v-if="row.isCurrent" color="blue">
                {{ $t('pages.monitor.online.current') }}
              </Tag>
              <span v-else class="text-muted-foreground">-</span>
            </template>
            <template #action="{ row }">
              <Tooltip
                :title="
                  row.isCurrent
                    ? $t('pages.monitor.online.forceLogoutDisabledTip')
                    : undefined
                "
              >
                <Popconfirm
                  :disabled="row.isCurrent"
                  :title="
                    $t('pages.monitor.online.forceLogoutConfirm', {
                      userName: row.userName,
                      deptName: row.deptName || '-',
                    })
                  "
                  placement="left"
                  @confirm="handleForceOffline(row)"
                >
                  <action-button danger :disabled="row.isCurrent">
                    {{ $t('pages.monitor.online.forceLogout') }}
                  </action-button>
                </Popconfirm>
              </Tooltip>
            </template>
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>
        </div>
      </div>
    </Spin>
  </Page>
</template>
