<script setup lang="ts">
import type { AiAgentVersion } from '@/api/ai/agent/model';
import type { ID } from '@/api/common';

import { ref } from 'vue';

import { aiAgentVersionInfo, aiAgentVersions } from '@/api/ai/agent';
import { JsonPreview, useVbenModal } from '@/components';
import { Spin, Table, Tag } from 'antdv-next';

const loading = ref(false);
const rows = ref<AiAgentVersion[]>([]);
const agentName = ref('');
const snapshotTitle = ref('');
const snapshot = ref<Record<string, unknown>>();

const columns = [
  { dataIndex: 'versionNo', key: 'versionNo', title: '版本', width: 80 },
  { dataIndex: 'status', key: 'status', title: '状态', width: 100 },
  {
    dataIndex: 'publishedAt',
    key: 'publishedAt',
    title: '发布时间',
    width: 180,
  },
  { dataIndex: 'configHash', key: 'configHash', title: '配置哈希', width: 200 },
  { key: 'action', title: '操作', width: 110 },
];

const STATUS_LABEL: Record<string, string> = {
  Draft: '草稿',
  Published: '已发布',
  Archived: '已归档',
};

const STATUS_COLOR: Record<string, string> = {
  Draft: 'blue',
  Published: 'green',
  Archived: 'default',
};

function statusLabel(status: string) {
  return STATUS_LABEL[status] ?? status;
}

function statusColor(status: string) {
  return STATUS_COLOR[status] ?? 'default';
}

async function handleView(row: AiAgentVersion) {
  const version = await aiAgentVersionInfo(row.id);
  snapshotTitle.value = `${agentName.value} · 版本 v${row.versionNo}`;
  try {
    snapshot.value = JSON.parse(version?.configJson ?? '{}') as Record<
      string,
      unknown
    >;
  } catch {
    snapshot.value = { raw: version?.configJson };
  }
}

const [BasicModal, modalApi] = useVbenModal({
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const { agentId, name } = modalApi.getData() as {
      agentId?: ID;
      name?: string;
    };
    agentName.value = name ?? '';
    snapshot.value = undefined;
    snapshotTitle.value = '';
    rows.value = [];
    if (!agentId) {
      return null;
    }
    loading.value = true;
    try {
      rows.value = (await aiAgentVersions(agentId)) ?? [];
    } finally {
      loading.value = false;
    }
    return null;
  },
});
</script>

<template>
  <BasicModal :title="`版本历史 · ${agentName}`" :width="1000">
    <Spin :spinning="loading" size="large">
      <div class="flex flex-col gap-4">
        <Table
          :columns="columns"
          :data-source="rows"
          :pagination="false"
          row-key="id"
          bordered
          size="small"
        >
          <template #bodyCell="{ column, record }">
            <template v-if="column.key === 'status'">
              <Tag :color="statusColor(record.status)">{{
                statusLabel(record.status)
              }}</Tag>
            </template>
            <template v-else-if="column.key === 'publishedAt'">
              {{ record.publishedAt || '—' }}
            </template>
            <template v-else-if="column.key === 'configHash'">
              <span class="font-mono text-xs">{{
                (record.configHash || '').slice(0, 16)
              }}</span>
            </template>
            <template v-else-if="column.key === 'action'">
              <a-button size="small" type="link" @click="handleView(record)"
                >查看快照</a-button
              >
            </template>
          </template>
        </Table>
        <div
          v-if="rows.length === 0 && !loading"
          class="text-muted-foreground text-center text-sm"
        >
          该智能体还没有版本记录
        </div>
        <div v-if="snapshot" class="flex flex-col gap-2">
          <div class="text-[14px] font-medium">
            {{ snapshotTitle }}（只读快照）
          </div>
          <div class="max-h-[420px] overflow-auto rounded-md border p-3">
            <JsonPreview :data="snapshot" />
          </div>
        </div>
      </div>
    </Spin>
  </BasicModal>
</template>
