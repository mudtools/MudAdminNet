<script setup lang="ts">
import type {
  AiAgentConfigDiff,
  AiAgentVersion,
  AiAgentVersionCompareResult,
} from '@/api/ai/agent/model';
import type { ID } from '@/api/common';

import { computed, ref, watch } from 'vue';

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
import { useI18n } from '@mud/ui/locales';
import { Button, Select, Spin, Table, Tag } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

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

const columns = computed(() => [
  {
    dataIndex: 'versionNo',
    key: 'versionNo',
    title: t('pages.ai.agent.columnVersion'),
    width: 80,
  },
  {
    dataIndex: 'status',
    key: 'status',
    title: t('pages.common.status'),
    width: 100,
  },
  {
    dataIndex: 'publishedAt',
    key: 'publishedAt',
    title: t('pages.ai.agent.columnPublishedAt'),
    width: 180,
  },
  {
    dataIndex: 'configHash',
    key: 'configHash',
    title: t('pages.ai.agent.columnConfigHash'),
    width: 200,
  },
  {
    key: 'action',
    title: t('pages.common.action'),
    width: 340,
  },
]);

const diffColumns = computed(() => [
  {
    dataIndex: 'path',
    key: 'path',
    title: t('pages.ai.agent.columnConfigPath'),
    width: 260,
  },
  {
    dataIndex: 'type',
    key: 'type',
    title: t('pages.ai.agent.columnDiffType'),
    width: 100,
  },
  {
    dataIndex: 'before',
    key: 'before',
    title: t('pages.ai.agent.columnBaseVersion'),
  },
  {
    dataIndex: 'after',
    key: 'after',
    title: t('pages.ai.agent.columnTargetVersion'),
  },
]);

const STATUS_COLOR: Record<string, string> = {
  Draft: 'blue',
  Published: 'green',
  Archived: 'default',
};

const DIFF_COLOR: Record<AiAgentConfigDiff['type'], string> = {
  added: 'green',
  removed: 'red',
  changed: 'orange',
};

const versionOptions = ref<{ label: string; value: ID }[]>([]);

function statusLabel(status: string) {
  const labels: Record<string, string> = {
    Draft: t('pages.ai.agent.statusDraft'),
    Published: t('pages.ai.agent.statusPublished'),
    Archived: t('pages.ai.agent.statusArchived'),
  };
  return labels[status] ?? status;
}

function diffLabel(type: AiAgentConfigDiff['type']) {
  const labels: Record<AiAgentConfigDiff['type'], string> = {
    added: t('pages.ai.agent.diffAdded'),
    removed: t('pages.ai.agent.diffRemoved'),
    changed: t('pages.ai.agent.diffChanged'),
  };
  return labels[type];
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
  snapshotTitle.value = t('pages.ai.agent.snapshotTitle', {
    name: agentName.value,
    version: row.versionNo,
  });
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
    window.message.warning(t('pages.ai.agent.agentInfoMissing'));
    return;
  }
  window.modal.confirm({
    title: t('pages.ai.agent.rollbackTitle'),
    content: t('pages.ai.agent.rollbackConfirm', { version: row.versionNo }),
    okText: t('pages.ai.agent.createDraft'),
    onOk: async () => {
      const agent = await aiAgentInfo(agentId.value!);
      if (!agent?.version) {
        throw new Error(t('pages.ai.agent.agentVersionMissing'));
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
    window.message.warning(t('pages.ai.agent.versionInfoMissing'));
    return;
  }
  window.modal.confirm({
    title: t('pages.ai.agent.archiveTitle'),
    content: t('pages.ai.agent.archiveConfirm', { version: row.versionNo }),
    okText: t('pages.ai.agent.archiveAction'),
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
    window.message.warning(t('pages.ai.agent.versionInfoMissing'));
    return;
  }
  window.modal.confirm({
    title: t('pages.ai.agent.discardTitle'),
    content: t('pages.ai.agent.discardConfirm', { version: row.versionNo }),
    okText: t('pages.ai.agent.discardAction'),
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
  <BasicModal
    :title="$t('pages.ai.agent.versionHistoryTitle', { name: agentName })"
    :width="1200"
  >
    <Spin :spinning="loading" size="large">
      <div class="flex flex-col gap-4">
        <div class="flex flex-wrap items-end gap-3">
          <div>
            <div class="text-muted-foreground mb-1 text-xs">
              {{ $t('pages.ai.agent.baseVersion') }}
            </div>
            <Select
              v-model:value="baseVersionId"
              :options="versionOptions"
              :disabled="comparing"
              allow-clear
              :placeholder="$t('pages.ai.agent.selectBaseVersion')"
              style="width: 220px"
            />
          </div>
          <div>
            <div class="text-muted-foreground mb-1 text-xs">
              {{ $t('pages.ai.agent.targetVersion') }}
            </div>
            <Select
              v-model:value="targetVersionId"
              :options="versionOptions"
              :disabled="comparing"
              allow-clear
              :placeholder="$t('pages.ai.agent.selectTargetVersion')"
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
            {{ $t('pages.ai.agent.compareConfig') }}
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
              <Button size="small" type="link" @click="handleView(record)">{{
                $t('pages.ai.agent.viewSnapshot')
              }}</Button>
              <Button
                v-if="
                  record.status === 'Published' || record.status === 'Archived'
                "
                v-access:code="['ai:agent:rollback']"
                size="small"
                type="link"
                @click="handleRollback(record)"
                >{{ $t('pages.ai.agent.rollbackAction') }}</Button
              >
              <Button
                v-if="record.status === 'Published'"
                v-access:code="['ai:agent:archive']"
                danger
                size="small"
                type="link"
                @click="handleArchive(record)"
                >{{ $t('pages.ai.agent.archiveAction') }}</Button
              >
              <Button
                v-if="record.status === 'Draft'"
                v-access:code="['ai:agent:remove']"
                danger
                size="small"
                type="link"
                @click="handleDiscard(record)"
                >{{ $t('pages.ai.agent.discardAction') }}</Button
              >
            </template>
          </template>
        </Table>
        <div
          v-if="rows.length === 0 && !loading"
          class="text-muted-foreground text-center text-sm"
        >
          {{ $t('pages.ai.agent.noVersions') }}
        </div>

        <div v-if="comparison" class="flex flex-col gap-2">
          <div class="text-[14px] font-medium">
            v{{ comparison.baseVersionNo }} → v{{ comparison.targetVersionNo }}
            <span class="text-muted-foreground ml-2 text-xs">
              {{
                $t('pages.ai.agent.semanticDiffCount', {
                  count: comparison.differences.length,
                })
              }}
            </span>
          </div>
          <div
            v-if="comparison.differences.length === 0"
            class="text-muted-foreground rounded-md border p-3 text-sm"
          >
            {{ $t('pages.ai.agent.configsIdentical') }}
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
                  diffLabel(record.type)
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
            {{
              $t('pages.ai.agent.readonlySnapshot', { title: snapshotTitle })
            }}
          </div>
          <div class="max-h-[420px] overflow-auto rounded-md border p-3">
            <JsonPreview :data="snapshot" />
          </div>
        </div>
      </div>
    </Spin>
  </BasicModal>
</template>
