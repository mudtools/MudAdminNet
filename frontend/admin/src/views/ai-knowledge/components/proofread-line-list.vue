<script setup lang="ts">
import type { ProofreadDraftLine } from './proofread-editor-model';

import { computed, ref, watch } from 'vue';

import {
  ArrowDownOutlined,
  ArrowUpOutlined,
  CopyOutlined,
  DeleteOutlined,
  MergeCellsOutlined,
  PlusOutlined,
  TableOutlined,
} from '@antdv-next/icons';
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
    <div class="proofread-list-header flex items-center justify-between gap-2">
      <span class="proofread-list-count">
        {{
          t('pages.ai.knowledge.proofread.lineCount', { count: editableCount })
        }}
      </span>
      <div class="flex items-center gap-2">
        <slot name="headerActions" />
        <Button size="small" type="link" @click="pasteOpen = true">
          <template #icon><CopyOutlined /></template>
          {{ t('pages.ai.knowledge.proofread.pastePage') }}
        </Button>
      </div>
    </div>

    <div v-if="items.length === 0" class="proofread-list-empty">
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
        <span class="proofread-line-no">
          #{{ editableIndexOf(item.clientKey) + 1 }}
        </span>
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
          <template #icon><TableOutlined /></template>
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
        <div v-if="originalText(item)" class="proofread-original">
          {{ t('pages.ai.knowledge.proofread.originalPrefix')
          }}{{ originalText(item) }}
        </div>
        <div class="proofread-line-actions">
          <Button
            size="small"
            type="link"
            :disabled="editableIndexOf(item.clientKey) + 1 >= editableCount"
            @click.stop="emit('mergeNext', item.clientKey)"
          >
            <template #icon><MergeCellsOutlined /></template>
            {{ t('pages.ai.knowledge.proofread.mergeNext') }}
          </Button>
          <Button
            size="small"
            type="link"
            :disabled="editableIndexOf(item.clientKey) <= 0"
            @click.stop="emit('move', -1, item.clientKey)"
          >
            <template #icon><ArrowUpOutlined /></template>
            {{ t('pages.ai.knowledge.proofread.moveUp') }}
          </Button>
          <Button
            size="small"
            type="link"
            :disabled="editableIndexOf(item.clientKey) + 1 >= editableCount"
            @click.stop="emit('move', 1, item.clientKey)"
          >
            <template #icon><ArrowDownOutlined /></template>
            {{ t('pages.ai.knowledge.proofread.moveDown') }}
          </Button>
          <Button
            size="small"
            type="link"
            @click.stop="emit('insertBelow', item.clientKey)"
          >
            <template #icon><PlusOutlined /></template>
            {{ t('pages.ai.knowledge.proofread.insertBelow') }}
          </Button>
          <Button
            size="small"
            type="link"
            danger
            @click.stop="emit('remove', item.clientKey)"
          >
            <template #icon><DeleteOutlined /></template>
            {{ t('pages.common.delete') }}
          </Button>
        </div>
      </template>
    </div>

    <div class="proofread-list-footer">
      <Button
        block
        size="small"
        class="proofread-append-btn"
        :disabled="saving"
        @click="emit('insertBelow', '')"
      >
        <template #icon><PlusOutlined /></template>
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
  gap: 10px;
  min-height: 0;
  padding: 0 0 10px;
  overflow-y: auto;
  background: #fff;
  border-radius: 12px;
}

.proofread-list-header {
  position: sticky;
  top: 0;
  z-index: 4;
  padding: 9px 12px;
  background: rgb(248 250 252 / 95%);
  border-bottom: 1px solid #e2e8f0;
  backdrop-filter: blur(8px);
}

.proofread-list-count {
  font-size: 12px;
  font-weight: 600;
  color: #475569;
}

.proofread-list-header :deep(.ant-btn-link) {
  height: 26px;
  padding: 0 8px;
  font-size: 12px;
  font-weight: 500;
  border-radius: 6px;
}

.proofread-list-header :deep(.ant-btn-link:hover) {
  background: #eff6ff;
}

.proofread-list-empty {
  padding: 24px 12px;
  margin: 12px 10px;
  background: #f8fafc;
  border: 1px dashed #e2e8f0;
  border-radius: 10px;
}

.proofread-line-card {
  padding: 10px 12px 8px;
  margin: 0 10px;
  background: #fff;
  border: 1px solid #e2e8f0;
  border-left: 3px solid #cbd5e1;
  border-radius: 10px;
  box-shadow: 0 1px 2px rgb(15 23 42 / 4%);
  transition: all 0.18s ease;
}

.proofread-line-card:hover {
  border-color: #bfdbfe;
  box-shadow: 0 3px 10px rgb(15 23 42 / 7%);
}

.proofread-line-card.is-modified {
  border-left-color: #22c55e;
}

.proofread-line-card.is-selected {
  background: linear-gradient(180deg, #f8fbff 0%, #fff 100%);
  border-color: #3b82f6;
  box-shadow:
    0 0 0 2px rgb(59 130 246 / 15%),
    0 4px 12px rgb(37 99 235 / 12%);
}

.proofread-line-no {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: 26px;
  height: 20px;
  padding: 0 6px;
  font-size: 11px;
  font-weight: 600;
  color: #475569;
  background: #f1f5f9;
  border-radius: 999px;
}

.proofread-line-card :deep(.ant-tag) {
  margin-inline-end: 0;
  border-radius: 999px;
}

.proofread-line-card :deep(textarea) {
  padding: 8px 10px;
  margin-top: 8px;
  font-size: 13px;
  line-height: 1.6;
  color: #1e293b;
  background: #f8fafc;
  border-color: #e2e8f0;
  border-radius: 8px;
  transition: all 0.16s ease;
}

.proofread-line-card :deep(textarea:hover) {
  border-color: #93c5fd;
}

.proofread-line-card :deep(textarea:focus) {
  background: #fff;
  border-color: #3b82f6;
  box-shadow: 0 0 0 2px rgb(59 130 246 / 15%);
}

.proofread-original {
  padding: 4px 8px;
  margin-top: 6px;
  font-size: 11px;
  line-height: 1.5;
  color: #94a3b8;
  background: #f8fafc;
  border-left: 2px solid #e2e8f0;
  border-radius: 0 6px 6px 0;
}

.proofread-line-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 2px 4px;
  align-items: center;
  padding-top: 6px;
  margin-top: 6px;
  border-top: 1px dashed #eef2f7;
}

.proofread-line-actions :deep(.ant-btn-link) {
  height: 24px;
  padding: 0 6px;
  font-size: 12px;
  border-radius: 6px;
}

.proofread-line-actions :deep(.ant-btn-link:hover:not(:disabled)) {
  background: #eff6ff;
}

.proofread-line-actions :deep(.ant-btn-dangerous:not(:disabled):hover) {
  background: #fef2f2;
}

.proofread-list-footer {
  padding-top: 0;
  margin: 0 10px;
}

.proofread-append-btn.ant-btn {
  height: 34px;
  font-weight: 500;
  color: #4f46e5;
  background: linear-gradient(135deg, #f5f7ff 0%, #faf5ff 100%);
  border: 1px dashed #c7d2fe;
  border-radius: 10px;
  transition: all 0.18s ease;
}

.proofread-append-btn.ant-btn:hover:not(:disabled) {
  color: #4338ca;
  background: linear-gradient(135deg, #e0e7ff 0%, #ede9fe 100%);
  border-color: #818cf8;
  box-shadow: 0 3px 10px rgb(99 102 241 / 18%);
}
</style>
