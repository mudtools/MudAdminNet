<script setup lang="ts">
import type { ID } from '@/api/common';
import type { AiEvalCaseView } from '@mud/contracts/ai';

import { ref } from 'vue';

import { aiEvalSetDetail } from '@/api/ai/eval';
import { useVbenDrawer } from '@/components';
import { useI18n } from '@mud/ui/locales';
import { Empty, Spin, Table, Tag } from 'antdv-next';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

interface DrawerData {
  setId?: ID;
}

const loading = ref(false);
const cases = ref<AiEvalCaseView[]>([]);

const columns = [
  {
    dataIndex: 'title',
    ellipsis: true,
    title: t('pages.ai.eval.caseTitle'),
  },
  {
    dataIndex: 'threshold',
    title: t('pages.ai.eval.threshold'),
    width: 100,
  },
  {
    dataIndex: 'sourceRunId',
    title: t('pages.ai.eval.columnSourceRun'),
    width: 160,
  },
  {
    dataIndex: 'inputJson',
    ellipsis: true,
    title: 'Input',
  },
  {
    dataIndex: 'expectationJson',
    ellipsis: true,
    title: 'Expectation',
  },
];

const [BasicDrawer, drawerApi] = useVbenDrawer({
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const data = drawerApi.getData() as DrawerData;
    if (data?.setId == null) {
      return null;
    }
    loading.value = true;
    try {
      const detail = await aiEvalSetDetail(data.setId);
      cases.value = detail?.cases ?? [];
    } catch (error) {
      console.error(error);
      cases.value = [];
    } finally {
      loading.value = false;
    }
    return null;
  },
});
</script>

<template>
  <BasicDrawer :title="$t('pages.ai.eval.viewCases')" :width="1100">
    <Spin :spinning="loading" size="large">
      <Empty
        v-if="!loading && cases.length === 0"
        :description="$t('pages.ai.eval.casesEmpty')"
      />
      <Table
        v-else
        :columns="columns"
        :data-source="cases"
        :pagination="false"
        row-key="id"
        size="small"
      >
        <template #bodyCell="{ column, record }">
          <template v-if="column.dataIndex === 'threshold'">
            <Tag color="blue">{{ record.threshold }}</Tag>
          </template>
          <template v-else-if="column.dataIndex === 'sourceRunId'">
            <span class="font-mono text-xs">
              {{ record.sourceRunId ?? '-' }}
            </span>
          </template>
        </template>
      </Table>
    </Spin>
  </BasicDrawer>
</template>
