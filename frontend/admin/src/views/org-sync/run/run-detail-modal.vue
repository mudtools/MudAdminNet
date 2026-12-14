<script setup lang="ts">
import type { OrgSyncItemLogVo, OrgSyncRunVo } from '@/api/org-sync/model';

import { ref } from 'vue';

import { orgSyncRunInfo, orgSyncRunItems } from '@/api/org-sync';
import { useVbenModal } from '@/components';
import { $t } from '@/locales';
import { formatDateTime } from '@mud/foundation';
import { Descriptions, DescriptionsItem, Table, Tag } from 'antdv-next';

defineOptions({ name: 'OrgSyncRunDetail' });

const [BasicModal, modalApi] = useVbenModal({
  width: 960,
  onConfirm: async () => {
    await modalApi.close();
  },
  onOpenChange: (isOpen) => {
    if (!isOpen) {
      run.value = null;
      items.value = [];
      return;
    }
    const { id } = modalApi.getData() as { id?: string };
    if (id) {
      void load(id);
    }
  },
});

const run = ref<null | OrgSyncRunVo>(null);
const items = ref<OrgSyncItemLogVo[]>([]);

// item_log.result 取 ok / warn / fail，与异常明细列表保持同一套展示口径
const RESULT_META: Record<string, { color: string; key: string }> = {
  ok: { color: 'green', key: 'pages.system.orgSync.resultOk' },
  warn: { color: 'orange', key: 'pages.system.orgSync.resultWarn' },
  fail: { color: 'red', key: 'pages.system.orgSync.resultFail' },
};

function resultColor(result: string) {
  return RESULT_META[result]?.color ?? 'default';
}

function resultLabel(result: string) {
  const meta = RESULT_META[result];
  return meta ? $t(meta.key) : result;
}

async function load(id: string) {
  modalApi.modalLoading(true);
  try {
    const [detail, logs] = await Promise.all([
      orgSyncRunInfo(id),
      orgSyncRunItems(id),
    ]);
    run.value = detail;
    items.value = logs ?? [];
  } finally {
    modalApi.modalLoading(false);
  }
}

const itemColumns = [
  {
    title: 'pages.system.orgSync.phase',
    dataIndex: 'phase',
    width: 120,
  },
  {
    title: 'pages.system.orgSync.action',
    dataIndex: 'action',
    width: 120,
  },
  {
    title: 'pages.system.orgSync.objectKey',
    dataIndex: 'objectKey',
    ellipsis: true,
  },
  {
    title: 'pages.system.orgSync.subjectName',
    dataIndex: 'subjectName',
    width: 140,
  },
  {
    title: 'pages.system.orgSync.message',
    dataIndex: 'message',
    ellipsis: true,
  },
  {
    title: 'pages.system.orgSync.result',
    dataIndex: 'result',
    key: 'result',
    width: 100,
  },
];
</script>

<template>
  <BasicModal :title="$t('pages.system.orgSync.runDetail')">
    <Descriptions v-if="run" :column="2" bordered size="small">
      <DescriptionsItem :label="$t('pages.system.orgSync.sourceId')">
        {{ run.sourceId }}
      </DescriptionsItem>
      <DescriptionsItem :label="$t('pages.system.orgSync.triggerType')">
        {{ run.triggerType }}
      </DescriptionsItem>
      <DescriptionsItem :label="$t('pages.system.orgSync.dryRunFlag')">
        <Tag :color="run.dryRun ? 'orange' : 'green'">
          {{
            run.dryRun
              ? $t('pages.system.orgSync.yes')
              : $t('pages.system.orgSync.no')
          }}
        </Tag>
      </DescriptionsItem>
      <DescriptionsItem :label="$t('pages.system.orgSync.status')">
        {{ run.status }}
      </DescriptionsItem>
      <DescriptionsItem :label="$t('pages.system.orgSync.startedAt')">
        {{ run.startedAt ? formatDateTime(run.startedAt) : '-' }}
      </DescriptionsItem>
      <DescriptionsItem :label="$t('pages.system.orgSync.finishedAt')">
        {{ run.finishedAt ? formatDateTime(run.finishedAt) : '-' }}
      </DescriptionsItem>
      <DescriptionsItem
        v-if="run.errorMessage"
        :label="$t('pages.system.orgSync.errorMessage')"
        :span="2"
      >
        {{ run.errorMessage }}
      </DescriptionsItem>
    </Descriptions>
    <Table
      :columns="itemColumns"
      :data-source="items"
      :pagination="false"
      row-key="id"
      size="small"
    >
      <template #bodyCell="{ column, record }">
        <Tag v-if="column.key === 'result'" :color="resultColor(record.result)">
          {{ resultLabel(record.result) }}
        </Tag>
      </template>
    </Table>
  </BasicModal>
</template>
