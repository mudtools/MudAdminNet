<script setup lang="ts">
import type { ProofreadDraftLine } from './proofread-editor-model';

import { computed, ref, watch } from 'vue';

import { useI18n } from '@mud/ui/locales';
import { Button, Empty, Input, Modal, Tag } from 'antdv-next';

const props = withDefaults(
  defineProps<{
    items: ProofreadDraftLine[];
    lowConfidenceThreshold?: number;
    originalTextOf?: (key: string) => string;
    saving?: boolean;
    selectedKey?: null | string;
  }>(),
  { lowConfidenceThreshold: 0.6, originalTextOf: undefined, saving: false },
);

const emit = defineEmits<{
  convertTable: [groupKey: string];
  insertBelow: [key: string];
  mergeNext: [key: string];
  move: [delta: -1 | 1, key: string];
  paste: [text: string];
  remove: [key: string];
  select: [key: string];
  updateText: [key: string, text: string];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const rootRef = ref<HTMLElement | null>(null);
const pasteOpen = ref(false);
const pasteText = ref('');
const editableKeys = computed(() =>
  props.items
    .filter((item) => item.itemType === 'line')
    .map((item) => item.clientKey),
);
const editableCount = computed(() => editableKeys.value.length);

/** 可编辑行序号（锁定块不参与「合并 / 上移 / 下移」） */
function editableIndexOf(key: string) {
  return editableKeys.value.indexOf(key);
}

watch(
  () => props.selectedKey,
  (key) => {
    if (!key) {
      return;
    }
    rootRef.value
      ?.querySelector(`[data-client-key="${CSS.escape(key)}"]`)
      ?.scrollIntoView({ block: 'nearest' });
  },
);

function isLow(item: ProofreadDraftLine) {
  return item.score != null && item.score < props.lowConfidenceThreshold;
}

function originalText(item: ProofreadDraftLine) {
  const original = props.originalTextOf?.(item.clientKey);
  return original && original !== item.text ? original : '';
}

function confirmPaste() {
  const text = pasteText.value.trim();
  if (!text) {
    return;
  }
  emit('paste', text);
  pasteText.value = '';
  pasteOpen.value = false;
}
</script>

<template>
  <div ref="rootRef" class="proofread-line-list">
    <div
      class="flex items-center justify-between gap-2 px-1 py-1 text-xs text-slate-500"
    >
      <span>
        {{
          t('pages.ai.knowledge.proofread.lineCount', { count: editableCount })
        }}
      </span>
      <div class="flex items-center gap-2">
        <slot name="headerActions" />
        <Button size="small" type="link" @click="pasteOpen = true">
          {{ t('pages.ai.knowledge.proofread.pastePage') }}
        </Button>
      </div>
    </div>

    <div v-if="items.length === 0" class="py-6">
      <Empty :description="t('pages.ai.knowledge.proofread.pageNoText')" />
    </div>

    <div
      v-for="item in items"
      :key="item.clientKey"
      :data-client-key="item.clientKey"
      class="proofread-line-card"
      :class="[
        item.clientKey === selectedKey ? 'is-selected' : '',
        item.modified ? 'is-modified' : '',
      ]"
      @click="emit('select', item.clientKey)"
    >
      <div class="flex items-center gap-2 text-xs text-slate-500">
        <span>#{{ editableIndexOf(item.clientKey) + 1 }}</span>
        <Tag v-if="isLow(item)" color="red">
          {{
            t('pages.ai.knowledge.proofread.lowConfidence', {
              score: item.score ?? '',
            })
          }}
        </Tag>
        <Tag v-else-if="item.score != null" color="blue">
          {{ item.score.toFixed(2) }}
        </Tag>
        <Tag v-if="item.origin === 'manual'" color="purple">
          {{ t('pages.ai.knowledge.proofread.manualLine') }}
        </Tag>
        <span v-if="item.itemType === 'lockedSection'" class="text-slate-400">
          {{
            t('pages.ai.knowledge.proofread.lockedKind', {
              kind: item.lockedKind ?? '',
            })
          }}
        </span>
      </div>

      <template v-if="item.itemType === 'lockedSection'">
        <div class="text-sm text-slate-600">
          {{
            t('pages.ai.knowledge.proofread.tableLocked', {
              count: item.tableLines?.length ?? 0,
            })
          }}
        </div>
        <Button
          v-if="item.convertibleTable"
          size="small"
          type="link"
          @click.stop="emit('convertTable', item.originGroupKey ?? '')"
        >
          {{ t('pages.ai.knowledge.proofread.convertTable') }}
        </Button>
      </template>

      <template v-else>
        <Input.TextArea
          :value="item.text"
          allow-clear
          auto-size
          :placeholder="t('pages.ai.knowledge.proofread.textPlaceholder')"
          @update:value="
            (value?: string | number) =>
              emit('updateText', item.clientKey, String(value ?? ''))
          "
        />
        <div v-if="originalText(item)" class="text-xs text-slate-400">
          {{ t('pages.ai.knowledge.proofread.originalPrefix')
          }}{{ originalText(item) }}
        </div>
        <div class="mt-1 flex flex-wrap gap-1">
          <Button
            size="small"
            type="link"
            :disabled="editableIndexOf(item.clientKey) + 1 >= editableCount"
            @click.stop="emit('mergeNext', item.clientKey)"
          >
            {{ t('pages.ai.knowledge.proofread.mergeNext') }}
          </Button>
          <Button
            size="small"
            type="link"
            :disabled="editableIndexOf(item.clientKey) <= 0"
            @click.stop="emit('move', -1, item.clientKey)"
          >
            {{ t('pages.ai.knowledge.proofread.moveUp') }}
          </Button>
          <Button
            size="small"
            type="link"
            :disabled="editableIndexOf(item.clientKey) + 1 >= editableCount"
            @click.stop="emit('move', 1, item.clientKey)"
          >
            {{ t('pages.ai.knowledge.proofread.moveDown') }}
          </Button>
          <Button
            size="small"
            type="link"
            @click.stop="emit('insertBelow', item.clientKey)"
          >
            {{ t('pages.ai.knowledge.proofread.insertBelow') }}
          </Button>
          <Button
            size="small"
            type="link"
            danger
            @click.stop="emit('remove', item.clientKey)"
          >
            {{ t('pages.common.delete') }}
          </Button>
        </div>
      </template>
    </div>

    <div class="px-1 pt-2">
      <Button
        block
        size="small"
        :disabled="saving"
        @click="emit('insertBelow', '')"
      >
        {{ t('pages.ai.knowledge.proofread.appendLine') }}
      </Button>
    </div>

    <Modal
      v-model:open="pasteOpen"
      :title="t('pages.ai.knowledge.proofread.pastePage')"
      @ok="confirmPaste"
    >
      <p class="text-xs text-slate-500">
        {{ t('pages.ai.knowledge.proofread.pasteHint') }}
      </p>
      <Input.TextArea
        v-model:value="pasteText"
        :placeholder="t('pages.ai.knowledge.proofread.pastePlaceholder')"
        :rows="8"
      />
    </Modal>
  </div>
</template>

<style scoped>
.proofread-line-list {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: 8px;
  min-height: 0;
  padding: 8px;
  overflow-y: auto;
}

.proofread-line-card {
  padding: 8px;
  border: 1px solid #e2e8f0;
  border-left-width: 3px;
  border-radius: 6px;
}

.proofread-line-card.is-selected {
  border-color: #2563eb;
}

.proofread-line-card.is-modified {
  border-left-color: #16a34a;
}
</style>
