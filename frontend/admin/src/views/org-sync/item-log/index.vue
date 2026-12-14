<script setup lang="ts">
import type { OrgSyncItemLogVo } from '@/api/org-sync/model';
import type { VxeGridInstance } from 'vxe-table';

import { ref, useTemplateRef } from 'vue';

import { orgSyncRunItems } from '@/api/org-sync';
import { Page } from '@/components';
import {
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { $t } from '@/locales';
import { Button, Input, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';

defineOptions({ name: 'OrgSyncItemLog' });

const tableLoading = ref(false);
const runId = ref('');

const gridOptions = withDefaultVxeGridOptions<OrgSyncItemLogVo>({
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {
    enabled: false,
  },
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async () => {
        if (!runId.value) {
          return { rows: [] };
        }
        tableLoading.value = true;
        try {
          const rows = await orgSyncRunItems(runId.value);
          return { rows: rows ?? [] };
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: {
    keyField: 'id',
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
      tools: 'toolbar-right',
    },
  },
  id: 'system-org-sync-item-log-index',
});

const tableRef = useTemplateRef<VxeGridInstance<OrgSyncItemLogVo>>('tableRef');
const { query } = useTableQuery(ref(), tableRef);

function handleQuery() {
  void query();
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
      <div class="bg-card flex h-full flex-col overflow-hidden rounded-lg">
        <VxeGrid ref="tableRef" v-bind="gridOptions">
          <template #toolbar-left>
            <div class="text-[16px] font-medium">
              {{ $t('pages.system.orgSync.itemLogList') }}
            </div>
          </template>
          <template #toolbar-right>
            <Space>
              <Input
                v-model:value="runId"
                :placeholder="$t('pages.system.orgSync.runIdPlaceholder')"
                style="width: 220px"
                @press-enter="handleQuery"
              />
              <Button type="primary" @click="handleQuery">
                {{ $t('pages.common.query') }}
              </Button>
            </Space>
          </template>
        </VxeGrid>
      </div>
    </Spin>
  </Page>
</template>
