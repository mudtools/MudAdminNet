<script setup lang="ts">
import type {
  VxeGridInstance,
  VxeGridListeners,
  VxeGridProps,
} from 'vxe-table';

import { useTemplateRef } from 'vue';

import { forceLogout2, onlineDeviceList } from '@/api/monitor/online';
import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import { columns } from '@/views/monitor/online/data';
import { Popconfirm, Spin, Tag, Tooltip } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

const onlineDeviceColumns: VxeGridProps['columns'] = [
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 60,
  },
  // 个人中心不需要显示重复字段
  ...(columns?.filter(
    (item) => !['deptName', 'userName'].includes(item.field ?? ''),
  ) ?? []),
];

const gridOptions = withDefaultVxeGridOptions({
  columns: onlineDeviceColumns,
  keepSource: true,
  pagerConfig: {
    enabled: false,
  },
  maxHeight: 600,
  proxyConfig: {
    ajax: {
      query: async () => {
        return await onlineDeviceList();
      },
    },
  },
  rowConfig: {
    keyField: 'tokenId',
    isCurrent: true,
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
      tools: 'toolbar-right',
    },
  },
});

const gridEvents: VxeGridListeners = {};

const tableRef = useTemplateRef<VxeGridInstance>('tableRef');

async function handleForceOffline(row: Record<string, any>) {
  await forceLogout2(row.tokenId);
  await query();
}

async function query(params: Record<string, any> = {}) {
  await tableRef.value?.commitProxy('query', params);
}
</script>

<template>
  <div>
    <VxeGrid
      ref="tableRef"
      class="pt-0 pb-2"
      v-bind="gridOptions"
      v-on="gridEvents"
    >
      <template #toolbar-left>
        <div class="text-[16px] font-medium">
          {{ $t('pages.core.profile.onlineDevice.title') }}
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
              $t('pages.core.profile.onlineDevice.forceOfflineConfirm', {
                userName: row.userName,
              })
            "
            placement="left"
            @confirm="handleForceOffline(row)"
          >
            <a-button danger size="small" type="link" :disabled="row.isCurrent">
              {{ $t('pages.core.profile.onlineDevice.forceOffline') }}
            </a-button>
          </Popconfirm>
        </Tooltip>
      </template>
      <template #loading>
        <Spin :spinning="true" size="large" />
      </template>
    </VxeGrid>
  </div>
</template>
