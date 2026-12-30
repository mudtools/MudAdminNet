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
import { useMudI18n } from '@mud/ui/locales';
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

const { t } = useMudI18n();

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
      <div class="text-muted-foreground flex items-center gap-2 text-xs">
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
        <span
          v-if="item.itemType === 'lockedSection'"
          class="text-muted-foreground/70"
        >
          {{
            t('pages.ai.knowledge.proofread.lockedKind', {
              kind: item.lockedKind ?? '',
            })
          }}
        </span>
      </div>

      <template v-if="item.itemType === 'lockedSection'">
        <div class="text-foreground text-sm">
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
      <p class="text-muted-foreground text-xs">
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
  background: var(--ant-color-bg-container);
  border-radius: 12px;
}

.proofread-list-header {
  position: sticky;
  top: 0;
  z-index: 4;
  padding: 9px 12px;
  background: var(--ant-color-fill-quaternary);
  border-bottom: 1px solid var(--ant-color-border);
  backdrop-filter: blur(8px);
}

.proofread-list-count {
  font-size: 12px;
  font-weight: 600;
  color: var(--ant-color-text-secondary);
}

.proofread-list-header :deep(.ant-btn-link) {
  height: 26px;
  padding: 0 8px;
  font-size: 12px;
  font-weight: 500;
  border-radius: 6px;
}

.proofread-list-header :deep(.ant-btn-link:hover) {
  background: var(--ant-color-primary-bg);
}

.proofread-list-empty {
  padding: 24px 12px;
  margin: 12px 10px;
  background: var(--ant-color-fill-quaternary);
  border: 1px dashed var(--ant-color-border);
  border-radius: 10px;
}

.proofread-line-card {
  padding: 10px 12px 8px;
  margin: 0 10px;
  background: var(--ant-color-bg-container);
  border: 1px solid var(--ant-color-border);
  border-left: 3px solid var(--ant-color-text-quaternary);
  border-radius: 10px;
  box-shadow: 0 1px 2px rgb(0 0 0 / 6%);
  transition: all 0.18s ease;
}

.proofread-line-card:hover {
  border-color: var(--ant-color-primary-border);
  box-shadow: 0 3px 10px rgb(0 0 0 / 10%);
}

.proofread-line-card.is-modified {
  border-left-color: var(--ant-color-success);
}

.proofread-line-card.is-selected {
  background: var(--ant-color-primary-bg);
  border-color: var(--ant-color-primary);
  box-shadow:
    0 0 0 2px var(--ant-color-primary-bg-hover),
    0 4px 12px rgb(0 0 0 / 12%);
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
  color: var(--ant-color-text-secondary);
  background: var(--ant-color-fill-tertiary);
  border-radius: 999px;
}

.proofread-line-card :deep(.ant-tag) {
  margin-inline-end: 0;
  border-radius: 999px;
}

.proofread-line-card :deep(textarea.ant-input) {
  padding: 8px 10px;
  margin-top: 8px;
  font-size: 13px;
  line-height: 1.6;
  color: var(--ant-color-text);
  background: var(--ant-color-fill-quaternary);
  border-color: var(--ant-color-border);
  border-radius: 8px;
  transition: all 0.16s ease;
}

.proofread-line-card :deep(textarea.ant-input:hover) {
  border-color: var(--ant-color-primary-border-hover);
}

.proofread-line-card :deep(textarea.ant-input:focus) {
  background: var(--ant-color-bg-container);
  border-color: var(--ant-color-primary);
  box-shadow: 0 0 0 2px var(--ant-color-primary-bg-hover);
}

.proofread-original {
  padding: 4px 8px;
  margin-top: 6px;
  font-size: 11px;
  line-height: 1.5;
  color: var(--ant-color-text-quaternary);
  background: var(--ant-color-fill-quaternary);
  border-left: 2px solid var(--ant-color-border);
  border-radius: 0 6px 6px 0;
}

.proofread-line-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 2px 4px;
  align-items: center;
  padding-top: 6px;
  margin-top: 6px;
  border-top: 1px dashed var(--ant-color-border);
}

.proofread-line-actions :deep(.ant-btn-link) {
  height: 24px;
  padding: 0 6px;
  font-size: 12px;
  border-radius: 6px;
}

.proofread-line-actions :deep(.ant-btn-link:hover:not(:disabled)) {
  background: var(--ant-color-primary-bg);
}

.proofread-line-actions :deep(.ant-btn-dangerous:not(:disabled):hover) {
  background: var(--ant-color-error-bg);
}

.proofread-list-footer {
  padding-top: 0;
  margin: 0 10px;
}

.proofread-append-btn.ant-btn {
  height: 34px;
  font-weight: 500;
  color: var(--ant-color-primary);
  background: var(--ant-color-primary-bg);
  border: 1px dashed var(--ant-color-primary-border);
  border-radius: 10px;
  transition: all 0.18s ease;
}

.proofread-append-btn.ant-btn:hover:not(:disabled) {
  color: var(--ant-color-primary-active);
  background: var(--ant-color-primary-bg-hover);
  border-color: var(--ant-color-primary-border-hover);
  box-shadow: 0 3px 10px rgb(0 0 0 / 12%);
}
</style>
