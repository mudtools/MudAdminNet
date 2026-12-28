<script setup lang="ts">
import type { ID } from '@/api/common';

import type { ManualBoundaryInput } from '../utils/pipeline-utils';

import { computed, h, ref, watch } from 'vue';

import { aiKnowledgeReplaceManualBoundaries } from '@/api/ai/knowledge';
import { PlusOutlined, DeleteOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  InputNumber,
  message,
  Modal,
  Tooltip,
} from 'antdv-next';

import {
  findManualBoundaryIssue,
  MANUAL_BOUNDARIES_MAX_COUNT,
  parseManualBoundariesJson,
  toManualBoundariesJson,
} from '../utils/pipeline-utils';

const props = defineProps<{
  documentId: ID;
  fileName: string;
  /** 已保存的人工边界 JSON；空串表示未提交 */
  initialBoundariesJson?: null | string;
  knowledgeId: string;
  open: boolean;
}>();

const emit = defineEmits<{
  changed: [];
  'update:open': [value: boolean];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

interface BoundaryRow extends ManualBoundaryInput {
  key: string;
}

let seedCounter = 0;
function nextKey() {
  seedCounter += 1;
  return `boundary-${seedCounter}`;
}

function toRows(items: readonly ManualBoundaryInput[]): BoundaryRow[] {
  return items.map((item) => ({ ...item, key: nextKey() }));
}

const rows = ref<BoundaryRow[]>([]);
const submitting = ref(false);

const issueKey = computed(() => {
  const issue = findManualBoundaryIssue(rows.value);
  switch (issue) {
    case 'invalidNumber':
      return 'pages.ai.knowledge.manualBoundaryInvalidNumber';
    case 'negativeStart':
      return 'pages.ai.knowledge.manualBoundaryNegativeStart';
    case 'endNotGreater':
      return 'pages.ai.knowledge.manualBoundaryEndNotGreater';
    case 'overlap':
      return 'pages.ai.knowledge.manualBoundaryOverlap';
    case 'tooMany':
      return 'pages.ai.knowledge.manualBoundaryTooMany';
    default:
      return '';
  }
});

const canSubmit = computed(
  () =>
    !submitting.value &&
    rows.value.length <= MANUAL_BOUNDARIES_MAX_COUNT &&
    !issueKey.value,
);

function reset() {
  const parsed = parseManualBoundariesJson(props.initialBoundariesJson ?? '');
  rows.value = parsed ? toRows(parsed) : [];
}

watch(
  () => props.open,
  (open) => {
    if (!open) {
      return;
    }
    reset();
  },
);

function addRow() {
  const last = rows.value.at(-1);
  const start = last?.end ?? 0;
  rows.value = [
    ...rows.value,
    { end: start + 100, key: nextKey(), start },
  ];
}

function removeRow(key: string) {
  rows.value = rows.value.filter((row) => row.key !== key);
}

async function submit(clear: boolean) {
  if (clear) {
    submitting.value = true;
    try {
      await aiKnowledgeReplaceManualBoundaries(
        props.knowledgeId,
        props.documentId,
        { boundariesJson: '' },
      );
      message.success(t('pages.ai.knowledge.manualBoundaryCleared'));
      emit('changed');
      emit('update:open', false);
    } catch (caught) {
      message.error(
        caught instanceof Error
          ? caught.message
          : t('pages.ai.knowledge.manualBoundarySaveFailed'),
      );
    } finally {
      submitting.value = false;
    }
    return;
  }

  const json = toManualBoundariesJson(rows.value);
  if (!json) {
    return;
  }
  submitting.value = true;
  try {
    await aiKnowledgeReplaceManualBoundaries(props.knowledgeId, props.documentId, {
      boundariesJson: json,
    });
    message.success(t('pages.ai.knowledge.manualBoundarySaved'));
    emit('changed');
    emit('update:open', false);
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.manualBoundarySaveFailed'),
    );
  } finally {
    submitting.value = false;
  }
}
</script>

<template>
  <Modal
    :open="open"
    :title="$t('pages.ai.knowledge.manualBoundaryTitle', { name: fileName })"
    :width="720"
    @update:open="emit('update:open', $event)"
  >
    <div class="flex flex-col gap-3 pt-2">
      <Alert
        :message="$t('pages.ai.knowledge.manualBoundaryHint')"
        show-icon
        type="info"
      />
      <Alert
        v-if="issueKey"
        :message="$t(issueKey, { max: MANUAL_BOUNDARIES_MAX_COUNT })"
        show-icon
        type="error"
      />

      <div class="flex flex-col gap-2">
        <div
          v-for="row in rows"
          :key="row.key"
          class="flex items-center gap-2"
        >
          <span class="text-muted-foreground w-20 text-xs">
            {{ $t('pages.ai.knowledge.manualBoundaryStart') }}
          </span>
          <InputNumber
            v-model:value="row.start"
            class="w-32"
            :min="0"
          />
          <span class="text-muted-foreground w-20 text-xs">
            {{ $t('pages.ai.knowledge.manualBoundaryEnd') }}
          </span>
          <InputNumber
            v-model:value="row.end"
            class="w-32"
            :min="0"
          />
          <Tooltip :title="$t('pages.common.delete')">
            <Button
              :icon="h(DeleteOutlined)"
              danger
              size="small"
              type="text"
              @click="removeRow(row.key)"
            />
          </Tooltip>
        </div>
        <div>
          <Button
            :disabled="rows.length >= MANUAL_BOUNDARIES_MAX_COUNT"
            :icon="h(PlusOutlined)"
            size="small"
            type="dashed"
            @click="addRow"
          >
            {{ $t('pages.ai.knowledge.manualBoundaryAdd') }}
          </Button>
        </div>
      </div>

      <div class="text-muted-foreground text-xs">
        {{
          $t('pages.ai.knowledge.manualBoundaryCount', {
            count: rows.length,
            max: MANUAL_BOUNDARIES_MAX_COUNT,
          })
        }}
      </div>
    </div>

    <template #footer>
      <Button
        :disabled="submitting || rows.length === 0"
        @click="() => void submit(true)"
      >
        {{ $t('pages.ai.knowledge.manualBoundaryClear') }}
      </Button>
      <Button @click="emit('update:open', false)">
        {{ $t('pages.common.cancel') }}
      </Button>
      <Button
        :disabled="!canSubmit"
        :loading="submitting"
        type="primary"
        @click="() => void submit(false)"
      >
        {{ $t('pages.ai.knowledge.manualBoundarySave') }}
      </Button>
    </template>
  </Modal>
</template>
