<script setup lang="ts">
import type { JobInstance } from '@/api/monitor/job/model';
import type { VxeGridInstance, VxeGridProps } from 'vxe-table';

import { onMounted, ref, useTemplateRef } from 'vue';

import { jobInstances } from '@/api/monitor/job';
import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import { Button, Spin, Tag } from 'antdv-next';
import dayjs from 'dayjs';
import { VxeGrid } from 'vxe-table';

const roleLabel: Record<string, string> = {
  api: '管理端（Api）',
  worker: '执行端（Worker）',
  unknown: '未知',
};

const columns: VxeGridProps['columns'] = [
  { field: 'instanceId', title: '实例 ID', minWidth: 200 },
  { field: 'role', title: '角色', width: 160, slots: { default: 'role' } },
  {
    field: 'lastHeartbeatAt',
    title: '最后心跳',
    width: 190,
    slots: { default: 'heartbeat' },
  },
  { field: 'online', title: '状态', width: 120, slots: { default: 'status' } },
  { field: 'current', title: '本机', width: 90, slots: { default: 'current' } },
];

const rows = ref<JobInstance[]>([]);
const loading = ref(false);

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

async function load() {
  loading.value = true;
  try {
    rows.value = await jobInstances();
    await tableRef.value?.loadData(rows.value);
  } finally {
    loading.value = false;
  }
}

onMounted(load);

function formatTime(value?: null | string) {
  return value ? dayjs(value).format('YYYY-MM-DD HH:mm:ss') : '-';
}

defineExpose({ load });
</script>

<template>
  <div
    class="border-border bg-card flex h-full min-h-0 flex-col overflow-hidden rounded-lg border"
  >
    <Spin
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
      :spinning="loading"
      size="large"
      :delay="300"
    >
      <VxeGrid ref="tableRef" class="pt-0 pb-2" v-bind="gridOptions">
        <template #toolbar-left>
          <div class="text-[16px] font-medium">调度实例</div>
        </template>
        <template #toolbar-right>
          <Button @click="load">刷新</Button>
        </template>
        <template #role="{ row }">
          {{ roleLabel[row.role] ?? row.role }}
        </template>
        <template #heartbeat="{ row }">
          {{ formatTime(row.lastHeartbeatAt) }}
        </template>
        <template #status="{ row }">
          <Tag :color="row.online ? 'green' : 'red'">
            {{ row.online ? '在线' : '已失联' }}
          </Tag>
        </template>
        <template #current="{ row }">
          <Tag v-if="row.current" color="blue">本机</Tag>
          <span v-else class="text-muted-foreground">-</span>
        </template>
        <template #empty>
          <div class="text-muted-foreground py-10 text-sm">
            暂无调度实例注册信息：当前为单机内存调度模式（Scheduling:InstanceRegistry=Single），仅注册本机实例
          </div>
        </template>
      </VxeGrid>
    </Spin>
  </div>
</template>
