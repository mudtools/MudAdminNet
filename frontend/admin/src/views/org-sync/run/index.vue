<script setup lang="ts">
import type { OrgSyncRunVo } from '@/api/org-sync/model';
import type { VxeGridInstance } from 'vxe-table';

import { ref, useTemplateRef } from 'vue';

import { orgSyncRunList } from '@/api/org-sync';
import { Page, useVbenModal } from '@/components';
import {
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { $t } from '@/locales';
import { Button, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';
import runDetailModal from './run-detail-modal.vue';

defineOptions({ name: 'OrgSyncRun' });

const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<OrgSyncRunVo>({
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page }) => {
        tableLoading.value = true;
        try {
          return await orgSyncRunList({
            pageNum: page.currentPage,
            pageSize: page.pageSize,
          });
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
    },
  },
  id: 'system-org-sync-run-index',
});

const tableRef = useTemplateRef<VxeGridInstance<OrgSyncRunVo>>('tableRef');
useTableQuery(ref(), tableRef);

const [RunDetailModal, detailApi] = useVbenModal({
  connectedComponent: runDetailModal,
});

function handleDetail(record: OrgSyncRunVo) {
  detailApi.setData({ id: record.id });
  detailApi.open();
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
              {{ $t('pages.system.orgSync.runList') }}
            </div>
          </template>
          <template #action="{ row }">
            <Space>
              <Button
                size="small"
                type="primary"
                ghost
                @click="handleDetail(row)"
              >
                {{ $t('pages.common.info') }}
              </Button>
            </Space>
          </template>
        </VxeGrid>
      </div>
    </Spin>
    <RunDetailModal />
  </Page>
</template>
