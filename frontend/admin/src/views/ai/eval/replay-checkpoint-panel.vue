<script setup lang="ts">
import type { AiCheckpointSummary } from '@mud/contracts/ai';

import { computed, ref, watch } from 'vue';

import { aiEvalCheckpoints, aiEvalForkCheckpoint } from '@/api/ai/eval';
import { useAccess } from '@/components/access';
import { formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  Empty,
  Input,
  message,
  Modal,
  Table,
  Tag,
  Tooltip,
} from 'antdv-next';

defineOptions({ name: 'AiEvalReplayCheckpointPanel' });

const props = defineProps<{ runId?: string }>();
const emit = defineEmits<{ forked: [] }>();

const { TextArea } = Input;

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};
const { hasAccessByCodes } = useAccess();

const rows = ref<AiCheckpointSummary[]>([]);
const loading = ref(false);
const canFork = computed(() => hasAccessByCodes(['ai:eval:manage']));

const modalOpen = ref(false);
const submitting = ref(false);
const activeCheckpoint = ref<AiCheckpointSummary>();
const variablesText = ref('');
const nodeOutputsText = ref('');

const columns = computed(() => [
  {
    dataIndex: 'checkpointId',
    title: t('pages.ai.eval.checkpointId'),
    width: 180,
  },
  { dataIndex: 'nodeId', title: t('pages.ai.eval.checkpointNode'), width: 160 },
  {
    dataIndex: 'cursor',
    title: t('pages.ai.eval.checkpointCursor'),
    width: 150,
  },
  {
    dataIndex: 'createTime',
    title: t('pages.ai.eval.checkpointTime'),
    width: 180,
  },
  {
    dataIndex: 'status',
    title: t('pages.ai.eval.checkpointStatus'),
    width: 120,
  },
  {
    dataIndex: 'action',
    title: t('pages.ai.eval.checkpointAction'),
    width: 140,
  },
]);

function isSuspended(record: AiCheckpointSummary) {
  return record.status?.toLowerCase() === 'suspended';
}

async function loadCheckpoints() {
  if (!props.runId) {
    rows.value = [];
    return;
  }
  loading.value = true;
  try {
    rows.value = (await aiEvalCheckpoints(props.runId)) ?? [];
  } catch (error) {
    console.error(error);
    rows.value = [];
  } finally {
    loading.value = false;
  }
}

watch(
  () => props.runId,
  (runId) => {
    rows.value = [];
    modalOpen.value = false;
    if (runId) {
      void loadCheckpoints();
    }
  },
);

function openFork(record: AiCheckpointSummary) {
  activeCheckpoint.value = record;
  variablesText.value = '';
  nodeOutputsText.value = '';
  modalOpen.value = true;
}

function parseObject(
  text: string,
  nestedContentOnly: boolean,
): Record<string, unknown> | undefined {
  const trimmed = text.trim();
  if (!trimmed) {
    return undefined;
  }
  const parsed: unknown = JSON.parse(trimmed);
  if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
    throw new Error('Expected a JSON object');
  }
  if (nestedContentOnly) {
    for (const value of Object.values(parsed)) {
      if (!value || typeof value !== 'object' || Array.isArray(value)) {
        throw new Error('Expected node output override objects');
      }
    }
  }
  return parsed as Record<string, unknown>;
}

async function submitFork() {
  const checkpoint = activeCheckpoint.value;
  if (!props.runId || !checkpoint || submitting.value) {
    return;
  }
  let variables: Record<string, unknown> | undefined;
  let nodeOutputs: Record<string, { content?: null | string }> | undefined;
  try {
    variables = parseObject(variablesText.value, false);
    const rawNodeOutputs = parseObject(nodeOutputsText.value, true);
    if (rawNodeOutputs) {
      nodeOutputs = Object.fromEntries(
        Object.entries(rawNodeOutputs).map(([key, value]) => [
          key,
          (value ?? {}) as { content?: null | string },
        ]),
      );
    }
  } catch {
    message.warning(t('pages.ai.eval.forkInvalidJson'));
    return;
  }

  submitting.value = true;
  try {
    const result = await aiEvalForkCheckpoint({
      runId: props.runId,
      checkpointId: checkpoint.checkpointId,
      ...(variables ? { variables } : {}),
      ...(nodeOutputs ? { nodeOutputs } : {}),
    });
    message.success(
      t('pages.ai.eval.forkSuccess', { runKey: result.newRunKey }),
    );
    modalOpen.value = false;
    emit('forked');
  } catch (error) {
    console.error(error);
  } finally {
    submitting.value = false;
  }
}
</script>

<template>
  <div class="flex flex-col gap-2">
    <div class="flex items-center justify-between">
      <span class="text-[15px] font-medium">
        {{ $t('pages.ai.eval.checkpointTitle') }}
      </span>
      <Button
        :disabled="!runId"
        :loading="loading"
        size="small"
        @click="loadCheckpoints"
      >
        {{ $t('pages.ai.eval.checkpointLoad') }}
      </Button>
    </div>
    <Empty
      v-if="rows.length === 0 && !loading"
      :description="$t('pages.ai.eval.checkpointEmpty')"
    />
    <Table
      v-else
      :columns="columns"
      :data-source="rows"
      :loading="loading"
      :pagination="false"
      row-key="checkpointId"
      size="small"
    >
      <template #bodyCell="{ column, record }">
        <template v-if="column.dataIndex === 'nodeId'">
          {{ record.nodeId ?? '-' }}
        </template>
        <template v-else-if="column.dataIndex === 'cursor'">
          {{ record.cursor }} / {{ record.usedNodes }}
        </template>
        <template v-else-if="column.dataIndex === 'createTime'">
          {{ formatDateTime(record.createTime ?? undefined) }}
        </template>
        <template v-else-if="column.dataIndex === 'status'">
          <Tag v-if="record.status">{{ record.status }}</Tag>
          <span v-else>-</span>
        </template>
        <template v-else-if="column.dataIndex === 'action'">
          <Tooltip
            :title="
              isSuspended(record)
                ? $t('pages.ai.eval.forkSuspendedDisabled')
                : undefined
            "
          >
            <Button
              :disabled="!canFork || isSuspended(record)"
              size="small"
              type="link"
              @click="openFork(record)"
            >
              {{ $t('pages.ai.eval.forkAction') }}
            </Button>
          </Tooltip>
        </template>
      </template>
    </Table>

    <Modal
      v-model:open="modalOpen"
      :confirm-loading="submitting"
      :title="$t('pages.ai.eval.forkModalTitle')"
      @ok="submitFork"
    >
      <div class="flex flex-col gap-3">
        <Alert
          :message="$t('pages.ai.eval.forkConfirmHint')"
          type="info"
          show-icon
        />
        <div class="flex flex-col gap-1">
          <span class="text-sm">{{ $t('pages.ai.eval.forkVariables') }}</span>
          <TextArea
            v-model:value="variablesText"
            :placeholder="$t('pages.ai.eval.forkVariablesPlaceholder')"
            :rows="3"
          />
        </div>
        <div class="flex flex-col gap-1">
          <span class="text-sm">{{ $t('pages.ai.eval.forkNodeOutputs') }}</span>
          <TextArea
            v-model:value="nodeOutputsText"
            :placeholder="$t('pages.ai.eval.forkNodeOutputsPlaceholder')"
            :rows="3"
          />
        </div>
      </div>
    </Modal>
  </div>
</template>
