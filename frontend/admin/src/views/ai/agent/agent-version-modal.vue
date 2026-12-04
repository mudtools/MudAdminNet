<script setup lang="ts">
import type {
  AiAgentConfigDiff,
  AiAgentVersion,
  AiAgentVersionCompareResult,
} from '@/api/ai/agent/model';
import type { ID } from '@/api/common';

import { ref, watch } from 'vue';

import {
  aiAgentArchive,
  aiAgentCompare,
  aiAgentDiscardDraft,
  aiAgentInfo,
  aiAgentRollback,
  aiAgentVersionInfo,
  aiAgentVersions,
} from '@/api/ai/agent';
import { JsonPreview, useVbenModal } from '@/components';
import { formatDateTime } from '@mud/foundation';
import { Button, Select, Spin, Table, Tag } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

const loading = ref(false);
const comparing = ref(false);
const rows = ref<AiAgentVersion[]>([]);
const agentId = ref<ID>();
const agentName = ref('');
const highlightVersionId = ref<string>();
const snapshotTitle = ref('');
const snapshot = ref<Record<string, unknown>>();
const baseVersionId = ref<ID>();
const targetVersionId = ref<ID>();
const comparison = ref<AiAgentVersionCompareResult>();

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
  { key: 'action', title: '操作', width: 340 },
];

const diffColumns = [
  { dataIndex: 'path', key: 'path', title: '配置路径', width: 260 },
  { dataIndex: 'type', key: 'type', title: '差异', width: 100 },
  { dataIndex: 'before', key: 'before', title: '基准版本' },
  { dataIndex: 'after', key: 'after', title: '目标版本' },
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

const DIFF_LABEL: Record<AiAgentConfigDiff['type'], string> = {
  added: '新增',
  removed: '移除',
  changed: '修改',
};

const DIFF_COLOR: Record<AiAgentConfigDiff['type'], string> = {
  added: 'green',
  removed: 'red',
  changed: 'orange',
};

const versionOptions = ref<{ label: string; value: ID }[]>([]);

function statusLabel(status: string) {
  return STATUS_LABEL[status] ?? status;
}

function statusColor(status: string) {
  return STATUS_COLOR[status] ?? 'default';
}

function formatValue(value: unknown) {
  if (value === undefined) {
    return '—';
  }
  return typeof value === 'string'
    ? value
    : (JSON.stringify(value, null, 2) ?? String(value));
}

function resetInspection() {
  snapshot.value = undefined;
  snapshotTitle.value = '';
  comparison.value = undefined;
}

function rowClassName(record: AiAgentVersion) {
  return String(record.id) === highlightVersionId.value ? 'bg-yellow-50' : '';
}

watch([baseVersionId, targetVersionId], resetInspection);

async function handleView(row: AiAgentVersion) {
  const version = await aiAgentVersionInfo(row.id);
  snapshotTitle.value = `${agentName.value} · 版本 v${row.versionNo}`;
  try {
    const parsed = JSON.parse(version?.configJson ?? '{}') as Record<
      string,
      unknown
    >;
    const knowledge =
      parsed.knowledge && typeof parsed.knowledge === 'object'
        ? (parsed.knowledge as Record<string, unknown>)
        : {};
    knowledge.ids = version?.knowledgeIds ?? [];
    parsed.knowledge = knowledge;
    snapshot.value = parsed;
  } catch {
    snapshot.value = { raw: version?.configJson };
  }
}

async function handleCompare() {
  if (!baseVersionId.value || !targetVersionId.value) {
    return;
  }
  comparing.value = true;
  try {
    comparison.value = await aiAgentCompare(
      baseVersionId.value,
      targetVersionId.value,
    );
  } finally {
    comparing.value = false;
  }
}

async function refreshVersions() {
  if (!agentId.value) {
    return;
  }
  rows.value = (await aiAgentVersions(agentId.value)) ?? [];
  versionOptions.value = rows.value.map((row) => ({
    label: `v${row.versionNo} · ${statusLabel(row.status)}`,
    value: row.id,
  }));
}

async function handleRollback(row: AiAgentVersion) {
  if (!agentId.value) {
    window.message.warning('智能体信息缺失，请刷新后重试');
    return;
  }
  window.modal.confirm({
    title: '回滚为新草稿',
    content: `将版本 v${row.versionNo} 复制为新草稿？当前已发布版本保持不变，发布新草稿后才会切换助手端配置。`,
    okText: '创建草稿',
    onOk: async () => {
      const agent = await aiAgentInfo(agentId.value!);
      if (!agent?.version) {
        throw new Error('智能体版本信息缺失，请刷新后重试');
      }
      await aiAgentRollback(agentId.value!, {
        agentVersion: agent.version,
        sourceVersionId: row.id,
      });
      resetInspection();
      await refreshVersions();
      emit('reload');
    },
  });
}

async function handleArchive(row: AiAgentVersion) {
  if (!agentId.value || !row.version) {
    window.message.warning('版本信息缺失，请刷新后重试');
    return;
  }
  window.modal.confirm({
    title: '归档已发布版本',
    content: `归档版本 v${row.versionNo} 后，该智能体将从助手入口移除；历史快照和知识引用仍保留。`,
    okText: '归档',
    onOk: async () => {
      await aiAgentArchive(agentId.value!, {
        agentVersionId: row.id,
        version: row.version!,
      });
      resetInspection();
      await refreshVersions();
      emit('reload');
    },
  });
}

async function handleDiscard(row: AiAgentVersion) {
  if (!agentId.value || !row.version) {
    window.message.warning('版本信息缺失，请刷新后重试');
    return;
  }
  window.modal.confirm({
    title: '丢弃草稿',
    content: `丢弃版本 v${row.versionNo} 后，该草稿及其知识引用将被删除；当前已发布版本不受影响。`,
    okText: '丢弃草稿',
    onOk: async () => {
      await aiAgentDiscardDraft(agentId.value!, {
        agentVersionId: row.id,
        version: row.version!,
      });
      resetInspection();
      await refreshVersions();
      emit('reload');
    },
  });
}

const [BasicModal, modalApi] = useVbenModal({
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const {
      agentId: id,
      name,
      versionId,
    } = modalApi.getData() as {
      agentId?: ID;
      name?: string;
      versionId?: ID;
    };
    agentId.value = id;
    agentName.value = name ?? '';
    highlightVersionId.value =
      versionId != null ? String(versionId) : undefined;
    baseVersionId.value = undefined;
    targetVersionId.value = undefined;
    rows.value = [];
    resetInspection();
    if (!id) {
      return null;
    }
    loading.value = true;
    try {
      await refreshVersions();
      // 从知识库引用跳转而来：定位到指定版本并展开其只读快照
      const located = rows.value.find(
        (row) => String(row.id) === highlightVersionId.value,
      );
      if (located) {
        await handleView(located);
      }
    } finally {
      loading.value = false;
    }
    return null;
  },
});
</script>

<template>
  <BasicModal :title="`版本历史 · ${agentName}`" :width="1200">
    <Spin :spinning="loading" size="large">
      <div class="flex flex-col gap-4">
        <div class="flex flex-wrap items-end gap-3">
          <div>
            <div class="text-muted-foreground mb-1 text-xs">基准版本</div>
            <Select
              v-model:value="baseVersionId"
              :options="versionOptions"
              :disabled="comparing"
              allow-clear
              placeholder="选择基准版本"
              style="width: 220px"
            />
          </div>
          <div>
            <div class="text-muted-foreground mb-1 text-xs">目标版本</div>
            <Select
              v-model:value="targetVersionId"
              :options="versionOptions"
              :disabled="comparing"
              allow-clear
              placeholder="选择目标版本"
              style="width: 220px"
            />
          </div>
          <Button
            :disabled="
              !baseVersionId ||
              !targetVersionId ||
              baseVersionId === targetVersionId
            "
            :loading="comparing"
            type="primary"
            @click="handleCompare"
          >
            对比配置
          </Button>
        </div>

        <Table
          :columns="columns"
          :data-source="rows"
          :pagination="false"
          :row-class-name="rowClassName"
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
              {{ formatDateTime(record.publishedAt ?? undefined) || '—' }}
            </template>
            <template v-else-if="column.key === 'configHash'">
              <span class="font-mono text-xs">{{
                (record.configHash || '').slice(0, 16)
              }}</span>
            </template>
            <template v-else-if="column.key === 'action'">
              <Button size="small" type="link" @click="handleView(record)"
                >查看快照</Button
              >
              <Button
                v-if="
                  record.status === 'Published' || record.status === 'Archived'
                "
                v-access:code="['ai:agent:rollback']"
                size="small"
                type="link"
                @click="handleRollback(record)"
                >回滚</Button
              >
              <Button
                v-if="record.status === 'Published'"
                v-access:code="['ai:agent:archive']"
                danger
                size="small"
                type="link"
                @click="handleArchive(record)"
                >归档</Button
              >
              <Button
                v-if="record.status === 'Draft'"
                v-access:code="['ai:agent:remove']"
                danger
                size="small"
                type="link"
                @click="handleDiscard(record)"
                >丢弃草稿</Button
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

        <div v-if="comparison" class="flex flex-col gap-2">
          <div class="text-[14px] font-medium">
            v{{ comparison.baseVersionNo }} → v{{ comparison.targetVersionNo }}
            <span class="text-muted-foreground ml-2 text-xs">
              共 {{ comparison.differences.length }} 处语义差异
            </span>
          </div>
          <div
            v-if="comparison.differences.length === 0"
            class="text-muted-foreground rounded-md border p-3 text-sm"
          >
            两个版本配置一致
          </div>
          <Table
            v-else
            :columns="diffColumns"
            :data-source="comparison.differences"
            :pagination="false"
            row-key="path"
            bordered
            size="small"
          >
            <template #bodyCell="{ column, record }">
              <template v-if="column.key === 'path'">
                <span class="font-mono text-xs">{{ record.path }}</span>
              </template>
              <template v-else-if="column.key === 'type'">
                <Tag :color="DIFF_COLOR[record.type]">{{
                  DIFF_LABEL[record.type]
                }}</Tag>
              </template>
              <template v-else>
                <pre
                  class="max-h-40 overflow-auto text-xs whitespace-pre-wrap"
                  >{{
                    formatValue(
                      column.key === 'before' ? record.before : record.after,
                    )
                  }}</pre>
              </template>
            </template>
          </Table>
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
