<script setup lang="ts">
import type { MobileTaskAction } from '@/types/mobile';

import { nextTick, ref, watch } from 'vue';

import { Button } from '@/adapters/mobile-ui';
import MudEmptyState from '@/components/MudEmptyState.vue';
import MudSheet from '@/components/MudSheet.vue';
import { $t as t } from '@/locales';

const props = defineProps<{
  error: string;
  modelValue: boolean;
  pending: MobileTaskAction | null;
  processing: boolean;
  selectedTargets: string[];
  titleId: string;
}>();

const emit = defineEmits<{
  confirm: [];
  toggle: [userId: string];
  'update:modelValue': [open: boolean];
}>();

const panelRef = ref<HTMLElement>();
let sheetReturnFocus: HTMLElement | null = null;

watch(
  () => props.modelValue,
  async (isOpen) => {
    if (isOpen) {
      const activeElement = document.activeElement;
      sheetReturnFocus =
        activeElement instanceof HTMLElement && activeElement !== document.body
          ? activeElement
          : (document.querySelector<HTMLElement>(
              `.${props.pending?.type}-trigger`,
            ) ?? null);
      await nextTick();
      const panel = panelRef.value;
      const firstTarget = panel?.querySelector<HTMLButtonElement>('.target');
      const confirm =
        panel?.querySelector<HTMLButtonElement>('.target-confirm');
      (firstTarget ?? confirm ?? panel)?.focus();
      return;
    }
    await nextTick();
    sheetReturnFocus?.focus();
    sheetReturnFocus = null;
  },
);

function handleKeydown(event: KeyboardEvent) {
  if (event.key === 'Escape') {
    event.preventDefault();
    event.stopPropagation();
    emit('update:modelValue', false);
    return;
  }
  if (event.key !== 'Tab') return;

  const panel = panelRef.value;
  if (!panel) return;
  const focusable = [
    ...panel.querySelectorAll<HTMLElement>(
      'button:not([disabled]), a[href], input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])',
    ),
  ].filter((element) => !element.hidden);
  if (!focusable.length) {
    event.preventDefault();
    panel.focus();
    return;
  }

  const first = focusable[0];
  const last = focusable.at(-1);
  const active = document.activeElement;
  if (event.shiftKey && (active === first || !panel.contains(active))) {
    event.preventDefault();
    last?.focus();
  } else if (!event.shiftKey && (active === last || !panel.contains(active))) {
    event.preventDefault();
    first?.focus();
  }
}
</script>

<template>
  <MudSheet
    :model-value="modelValue"
    :aria-labelledby="titleId"
    aria-modal="true"
    :tabindex="-1"
    @update:model-value="$emit('update:modelValue', $event)"
  >
    <template #header>
      <h3 v-if="pending" :id="titleId" class="target-title">
        {{
          t('pages.app.tasks.actionPanel.chooseTarget', {
            label: pending.label,
          })
        }}
      </h3>
    </template>
    <div
      v-if="pending"
      ref="panelRef"
      class="target-panel"
      tabindex="-1"
      @keydown="handleKeydown"
    >
      <p class="hint">{{ t('pages.app.tasks.actionPanel.targetHint') }}</p>
      <button
        v-for="target in pending.targets"
        :key="target.userId"
        class="target"
        :aria-pressed="selectedTargets.includes(target.userId)"
        :class="{ selected: selectedTargets.includes(target.userId) }"
        type="button"
        @click="$emit('toggle', target.userId)"
      >
        {{ target.userName }}
        <span>
          {{
            selectedTargets.includes(target.userId)
              ? t('pages.app.tasks.actionPanel.selected')
              : t('pages.app.tasks.actionPanel.select')
          }}
        </span>
      </button>
      <MudEmptyState
        v-if="!(pending.targets ?? []).length"
        :description="t('pages.app.tasks.actionPanel.noTargetDesc')"
        icon="friends-o"
        :title="t('pages.app.tasks.actionPanel.noTargetTitle')"
      />
      <p v-if="error" class="target-error" role="alert">{{ error }}</p>
      <Button
        block
        class="target-confirm"
        :disabled="!selectedTargets.length"
        :loading="processing"
        type="primary"
        @click="$emit('confirm')"
      >
        {{
          t('pages.app.tasks.actionPanel.confirmTarget', {
            label: pending.label,
          })
        }}
      </Button>
    </div>
  </MudSheet>
</template>

<style scoped>
.target-panel {
  padding-bottom: var(--mud-space-2);
}

.target-title {
  margin: 0;
  font-size: var(--mud-font-size-lg);
  font-weight: var(--mud-font-weight-semibold);
  color: var(--mud-color-text);
}

.hint {
  margin: 0 0 var(--mud-space-3);
  font-size: var(--mud-font-size-xs);
  line-height: var(--mud-line-height-relaxed);
  color: var(--mud-color-text-tertiary);
}

.target {
  display: flex;
  align-items: center;
  justify-content: space-between;
  width: 100%;
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-3);
  margin-top: var(--mud-space-2);
  font-size: var(--mud-font-size-medium);
  color: var(--mud-color-text);
  background: var(--mud-color-surface-sunken);
  border: 1px solid transparent;
  border-radius: var(--mud-radius-md);
}

.target span {
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.target.selected {
  background: var(--mud-color-primary-soft);
  border-color: var(--mud-color-primary);
}

.target.selected span {
  color: var(--mud-color-primary);
}

.target-error {
  margin: var(--mud-space-3) 0 0;
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-danger);
}

.target-confirm {
  margin-top: var(--mud-space-4);
}
</style>
