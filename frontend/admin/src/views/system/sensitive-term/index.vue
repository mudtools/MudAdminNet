<script setup lang="ts">
import type { SysSensitiveTermRule } from '@/api/system/sensitive-term/model';
import type { SwitchProps } from 'antdv-next';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { h, ref, useTemplateRef } from 'vue';

import {
  sensitiveTermList,
  sensitiveTermUpdate,
} from '@/api/system/sensitive-term';
import { Page, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { ApiSwitch } from '@/components/global';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { EyeOutlined, PlusOutlined } from '@antdv-next/icons';
import { formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Space, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';
import previewModal from './preview-modal.vue';
import SensitiveTermModal from './sensitive-term-modal.vue';
import SensitiveTermSearchForm from './sensitive-term-search.vue';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const searchFormRef = ref<InstanceType<typeof SensitiveTermSearchForm>>();

const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<SysSensitiveTermRule>({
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
          return await sensitiveTermList({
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
  rowConfig: {
    keyField: 'ruleId',
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
    },
  },
  id: 'system-sensitive-term-index',
  showOverflow: false,
});

const tableRef =
  useTemplateRef<VxeGridInstance<SysSensitiveTermRule>>('tableRef');
const { query, reload } = useTableQuery(searchFormRef, tableRef);
const gridEvents: VxeGridListeners = {};

const [TermModal, modalApi] = useVbenModal({
  connectedComponent: SensitiveTermModal,
});

const [PreviewModal, previewModalApi] = useVbenModal({
  connectedComponent: previewModal,
});

const { hasAccessByCodes } = useAccess();

function handleAdd() {
  modalApi.setData({});
  modalApi.open();
}

function handleEdit(record: SysSensitiveTermRule) {
  modalApi.setData({ id: record.ruleId });
  modalApi.open();
}

function handlePreview(text?: string) {
  previewModalApi.setData({ text: text ?? '' });
  previewModalApi.open();
}

function windowText(row: SysSensitiveTermRule) {
  if (!row.effectiveFrom && !row.effectiveTo) {
    return t('pages.system.sensitiveTerm.longTermEffective');
  }
  const from = row.effectiveFrom
    ? formatDateTime(row.effectiveFrom)
    : t('pages.system.sensitiveTerm.immediate');
  const to = row.effectiveTo
    ? formatDateTime(row.effectiveTo)
    : t('pages.system.sensitiveTerm.longTerm');
  return `${from} ~ ${to}`;
}

async function handleChangeEnabled(
  checked: SwitchProps['checked'],
  row: SysSensitiveTermRule,
) {
  await sensitiveTermUpdate({
    ruleId: row.ruleId,
    term: row.term,
    alias: row.alias,
    enabled: !!checked,
    // 列表返回值已是 UTC ISO，原样回传即可
    effectiveFrom: row.effectiveFrom,
    effectiveTo: row.effectiveTo,
    exemptRoleKeys: row.exemptRoleKeys,
    exemptPerms: row.exemptPerms,
    remark: row.remark,
    version: row.version,
  });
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
        <SensitiveTermSearchForm
          ref="searchFormRef"
          @submit="handleSearchSubmit"
          @reset="handleSearchReset"
        >
          <template #toolbar>
            <Space>
              <a-button
                :icon="h(PlusOutlined)"
                type="primary"
                v-access:code="['system:sensitiveTerm:add']"
                @click="handleAdd"
              >
                {{ $t('pages.common.add') }}
              </a-button>
              <a-button
                v-access:code="['system:sensitiveTerm:list']"
                :icon="h(EyeOutlined)"
                @click="handlePreview()"
              >
                {{ $t('pages.system.sensitiveTerm.effectPreview') }}
              </a-button>
            </Space>
          </template>
        </SensitiveTermSearchForm>
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            class="pt-0 pb-2"
            v-bind="gridOptions"
            v-on="gridEvents"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.system.sensitiveTerm.list') }}
              </div>
            </template>
            <template #enabled="{ row }">
              <ApiSwitch
                :value="row.enabled"
                :api="(checked) => handleChangeEnabled(checked, row)"
                :disabled="!hasAccessByCodes(['system:sensitiveTerm:edit'])"
                @reload="() => query()"
              />
            </template>
            <template #effective="{ row }">
              <span>{{ windowText(row) }}</span>
            </template>
            <template #exemptRoleKeys="{ row }">
              <Tag v-if="!row.exemptRoleKeys">
                {{ $t('pages.system.sensitiveTerm.notConfigured') }}
              </Tag>
              <Tag v-else color="processing">{{ row.exemptRoleKeys }}</Tag>
            </template>
            <template #exemptPerms="{ row }">
              <Tag v-if="!row.exemptPerms">
                {{ $t('pages.system.sensitiveTerm.notConfigured') }}
              </Tag>
              <Tag v-else color="processing">{{ row.exemptPerms }}</Tag>
            </template>
            <template #action="{ row }">
              <Space>
                <action-button
                  v-access:code="['system:sensitiveTerm:edit']"
                  @click.stop="handleEdit(row)"
                >
                  {{ $t('pages.common.edit') }}
                </action-button>
                <action-button
                  v-access:code="['system:sensitiveTerm:list']"
                  @click.stop="handlePreview(row.term)"
                >
                  {{ $t('pages.common.preview') }}
                </action-button>
              </Space>
            </template>
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>
        </div>
      </div>
    </Spin>
    <TermModal @reload="() => query()" />
    <PreviewModal />
  </Page>
</template>
