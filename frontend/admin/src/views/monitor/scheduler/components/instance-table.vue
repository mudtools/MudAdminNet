<script setup lang="ts">
import type { JobInstance } from '@/api/monitor/job/model';
import type { VxeGridInstance, VxeGridProps } from 'vxe-table';

import {
  computed,
  h,
  onActivated,
  onDeactivated,
  onMounted,
  onUnmounted,
  ref,
  useTemplateRef,
} from 'vue';

import { jobInstances } from '@/api/monitor/job';
import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import { dictLabel, getDictOptions } from '@/utils/dict';
import { ReloadOutlined } from '@antdv-next/icons';
import { DictEnum } from '@mud/foundation';
import { Button, Spin, Tag } from 'antdv-next';
import dayjs from 'dayjs';
import { VxeGrid } from 'vxe-table';

/** 实例角色取值由心跳上报（api / worker / ai-worker），文案集中在字典 */
const roleOptions = computed(() =>
  getDictOptions(DictEnum.SCHED_INSTANCE_ROLE),
);

const columns: VxeGridProps['columns'] = [
  {
    field: 'instanceId',
    title: 'pages.monitor.scheduler.instance.id',
    minWidth: 200,
  },
  {
    field: 'role',
    title: 'pages.monitor.scheduler.instance.role',
    width: 160,
    slots: { default: 'role' },
  },
  {
    field: 'lastHeartbeatAt',
    title: 'pages.monitor.scheduler.instance.lastHeartbeat',
    width: 190,
    slots: { default: 'heartbeat' },
  },
  {
    field: 'online',
    title: 'pages.common.status',
    width: 120,
    slots: { default: 'status' },
  },
  {
    field: 'current',
    title: 'pages.monitor.scheduler.instance.current',
    width: 90,
    slots: { default: 'current' },
  },
];

const rows = ref<JobInstance[]>([]);
const loading = ref(false);
const lastRefreshedAt = ref<string>();
let activatedOnce = false;

const gridOptions = withDefaultVxeGridOptions<JobInstance>({
  columns,
  height: 'auto',
  keepSource: true,
  // 实例注册表不分页，禁用全局分页条以免出现无意义的「共 0 条记录」
  pagerConfig: { enabled: false },
  // 数据由 load() 手动灌入，关闭全局 proxyConfig.autoLoad 的代理查询
  proxyConfig: { autoLoad: false },
  rowConfig: { keyField: 'instanceId' },
  toolbarConfig: { slots: { buttons: 'toolbar-left', tools: 'toolbar-right' } },
  id: 'monitor-scheduler-instances',
});

const tableRef = useTemplateRef<VxeGridInstance<JobInstance>>('tableRef');

/**
 * 实例页自动刷新间隔（运维盯守执行端上线/失联）。
 * 切内层 Tab 随 destroy-on-hidden 销毁停表；切菜单页由 KeepAlive 的
 * onDeactivated/onActivated 暂停与恢复，避免后台空跑。
 */
const REFRESH_INTERVAL_MS = 30_000;
let refreshTimer: ReturnType<typeof setInterval> | undefined;

function stopAutoRefresh() {
  if (refreshTimer !== undefined) {
    clearInterval(refreshTimer);
    refreshTimer = undefined;
  }
}

function startAutoRefresh() {
  stopAutoRefresh();
  refreshTimer = setInterval(() => {
    void load();
  }, REFRESH_INTERVAL_MS);
}

async function load() {
  loading.value = true;
  try {
    rows.value = await jobInstances();
    await tableRef.value?.loadData(rows.value);
    lastRefreshedAt.value = dayjs().format('YYYY-MM-DD HH:mm:ss');
  } catch {
    // 轮询失败保留上一次快照：自动刷新不得因单次网络异常抛出未处理拒绝或中断计时器，
    // 错误提示由请求层统一给出（errorMessageMode 默认 message）
  } finally {
    loading.value = false;
  }
}

/** 手动刷新：拉取最新状态并重置自动刷新计时起点 */
async function refresh() {
  await load();
  startAutoRefresh();
}

onMounted(async () => {
  await load();
  startAutoRefresh();
});

onActivated(() => {
  // 首挂时 onMounted 已完成加载与计时，跳过重复请求
  if (!activatedOnce) {
    activatedOnce = true;
    return;
  }
  void load();
  startAutoRefresh();
});

onDeactivated(stopAutoRefresh);
onUnmounted(stopAutoRefresh);

function formatTime(value?: null | string) {
  return value ? dayjs(value).format('YYYY-MM-DD HH:mm:ss') : '-';
}

defineExpose({ load, refresh });
</script>

<template>
  <div class="bg-card flex h-full min-h-0 flex-col overflow-hidden rounded-lg">
    <Spin
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
      :spinning="loading"
      size="large"
      :delay="300"
    >
      <VxeGrid ref="tableRef" class="pt-0 pb-2" v-bind="gridOptions">
        <template #toolbar-left>
          <div class="text-[16px] font-medium">
            {{ $t('pages.monitor.scheduler.instance.list') }}
          </div>
        </template>
        <template #toolbar-right>
          <div class="flex items-center gap-2">
            <span class="text-muted-foreground text-xs">
              {{
                $t('pages.monitor.scheduler.instance.lastRefresh', {
                  time: lastRefreshedAt ?? '-',
                })
              }}
            </span>
            <Button :icon="h(ReloadOutlined)" @click="refresh">
              {{ $t('pages.common.refresh') }}
            </Button>
          </div>
        </template>
        <template #role="{ row }">
          {{ dictLabel(roleOptions, row.role) }}
        </template>
        <template #heartbeat="{ row }">
          {{ formatTime(row.lastHeartbeatAt) }}
        </template>
        <template #status="{ row }">
          <Tag :color="row.online ? 'green' : 'red'">
            {{
              $t(
                row.online
                  ? 'pages.monitor.scheduler.enum.online'
                  : 'pages.monitor.scheduler.enum.offline',
              )
            }}
          </Tag>
        </template>
        <template #current="{ row }">
          <Tag v-if="row.current" color="blue">
            {{ $t('pages.monitor.scheduler.instance.current') }}
          </Tag>
          <span v-else class="text-muted-foreground">-</span>
        </template>
        <template #empty>
          <div class="text-muted-foreground py-10 text-sm">
            {{ $t('pages.monitor.scheduler.instance.empty') }}
          </div>
        </template>
      </VxeGrid>
    </Spin>
  </div>
</template>
