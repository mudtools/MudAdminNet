<script setup lang="ts">
import type {
  StartFormNode,
  StartFormOption,
  StartFormOptionSource,
  StartFormOptionValue,
} from '@/services/start-form';
import type { SelectorItem } from '@mud/selectors';

import { computed, onMounted, ref, watch } from 'vue';

import { Button, Icon, Loading } from '@/adapters/mobile-ui';
import MudEmptyState from '@/components/MudEmptyState.vue';
import MudSheet from '@/components/MudSheet.vue';
import SelectorSheet from '@/components/SelectorSheet.vue';
import { $t as t } from '@/locales';
import { createAppHandlerSelectorSource } from '@/services/handler-select-source';
import {
  loadDictOptions,
  loadRemoteOptions,
} from '@/services/start-form-options';
import { errorMessage } from '@/utils/errors';
import { useMobileApi } from '@/utils/inject';
import { hydrateSelectorItems } from '@mud/selectors';

const props = defineProps<{
  disabled: boolean;
  modelValue: unknown;
  node: StartFormNode;
}>();

const emit = defineEmits<{ 'update:modelValue': [value: unknown] }>();

/** 选项少且无需检索时直接铺成按钮组，避免为两三个选项再弹一层抽屉。 */
const INLINE_OPTION_LIMIT = 6;

const api = useMobileApi();
const options = ref<StartFormOption[]>(props.node.options ?? []);
const loading = ref(false);
const loadError = ref('');
const sheetOpen = ref(false);
const handlerLabels = ref(new Map<string, string>());

const source = computed<StartFormOptionSource>(
  () => props.node.optionSource ?? { kind: 'static' },
);
const isHandler = computed(() => source.value.kind === 'handler');
const handlerType = computed(() =>
  source.value.kind === 'handler'
    ? source.value.handlerType
    : // i18n-ignore 后端办理人类型枚举值
      ('用户' as const),
);
/** 办理人走通用选择器，交互与缓存均在 Sheet/内核内完成。 */
const handlerSource = computed(() =>
  isHandler.value
    ? createAppHandlerSelectorSource(api, handlerType.value)
    : null,
);
const handlerInitialKeys = computed(() =>
  selectedValues.value.map((value) => String(value)),
);
const inline = computed(
  () =>
    !isHandler.value &&
    options.value.length > 0 &&
    options.value.length <= INLINE_OPTION_LIMIT,
);

function isOptionValue(value: unknown): value is StartFormOptionValue {
  return (
    typeof value === 'string' ||
    typeof value === 'number' ||
    typeof value === 'boolean'
  );
}

const selectedValues = computed<StartFormOptionValue[]>(() => {
  const value = props.modelValue;
  if (props.node.multiple) {
    return Array.isArray(value) ? value.filter(isOptionValue) : [];
  }
  return isOptionValue(value) ? [value] : [];
});

function isSelected(value: StartFormOptionValue) {
  return selectedValues.value.some((item) => String(item) === String(value));
}

function labelOf(value: StartFormOptionValue) {
  const hit = options.value.find(
    (option) => String(option.value) === String(value),
  );
  if (hit) return hit.label;
  return handlerLabels.value.get(String(value)) ?? String(value);
}

const summary = computed(() =>
  selectedValues.value
    .map((value) => labelOf(value))
    .join(t('pages.app.start.form.separator')),
);

function toggle(value: StartFormOptionValue) {
  if (props.disabled || props.node.disabled) return;
  if (!props.node.multiple) {
    emit('update:modelValue', value);
    sheetOpen.value = false;
    return;
  }
  const next = isSelected(value)
    ? selectedValues.value.filter((item) => String(item) !== String(value))
    : [...selectedValues.value, value];
  emit('update:modelValue', next);
}

async function loadOptions() {
  const current = source.value;
  if (current.kind === 'static') {
    options.value = props.node.options ?? [];
    return;
  }
  if (current.kind === 'handler') {
    options.value = [];
    return;
  }
  loading.value = true;
  loadError.value = '';
  try {
    options.value =
      current.kind === 'dict'
        ? await loadDictOptions(api, current.dictType)
        : await loadRemoteOptions(api, current.sourceKey);
  } catch (reason) {
    loadError.value = errorMessage(reason);
  } finally {
    loading.value = false;
  }
}

function openSheet() {
  sheetOpen.value = true;
}

/** 已选办理人不在当前结果页时补名称；失败只影响回显，不阻断填写与提交。 */
watch(
  selectedValues,
  async (values) => {
    if (!isHandler.value || values.length === 0) return;
    const missing = values
      .map((value) => String(value))
      .filter((id) => !handlerLabels.value.has(id));
    if (missing.length === 0 || !handlerSource.value) return;
    try {
      const result = await hydrateSelectorItems(handlerSource.value, missing);
      const next = new Map(handlerLabels.value);
      for (const item of result.items) next.set(item.key, item.label);
      handlerLabels.value = next;
    } catch {
      // 保持以标识兜底显示，用户仍可重新选择。
    }
  },
  { immediate: true },
);

function onHandlerFinish(items: SelectorItem[], keys: string[]) {
  const next = new Map(handlerLabels.value);
  for (const item of items) next.set(item.key, item.label);
  handlerLabels.value = next;
  emit(
    'update:modelValue',
    props.node.multiple ? keys : (keys[0] ?? undefined),
  );
}

onMounted(() => void loadOptions());
</script>

<template>
  <div class="start-form-options">
    <div
      v-if="inline"
      class="start-form-options__chips"
      :aria-label="node.title"
      :role="node.multiple ? 'group' : 'radiogroup'"
    >
      <button
        v-for="option in options"
        :key="String(option.value)"
        :aria-pressed="isSelected(option.value)"
        class="start-form-options__chip"
        :class="{ 'is-selected': isSelected(option.value) }"
        :disabled="disabled || node.disabled || option.disabled"
        type="button"
        @click="toggle(option.value)"
      >
        {{ option.label }}
      </button>
    </div>

    <template v-else>
      <button
        class="start-form-options__trigger"
        :disabled="disabled || node.disabled"
        type="button"
        @click="openSheet"
      >
        <span
          class="start-form-options__summary"
          :class="{ 'is-placeholder': !summary }"
        >
          {{ summary || node.placeholder }}
        </span>
        <Icon name="arrow-down" size="16" />
      </button>

      <SelectorSheet
        v-if="isHandler && handlerSource"
        v-model="sheetOpen"
        :initial-keys="handlerInitialKeys"
        :mode="node.multiple ? 'multiple' : 'single'"
        :source="handlerSource"
        :title="t('pages.app.start.form.chooseTitle', { title: node.title })"
        @finish="onHandlerFinish"
      />

      <MudSheet
        v-else
        v-model="sheetOpen"
        :title="t('pages.app.start.form.chooseTitle', { title: node.title })"
      >
        <p v-if="loadError" class="start-form-options__error" role="alert">
          {{ loadError }}
          <button
            class="start-form-options__retry"
            type="button"
            @click="loadOptions()"
          >
            {{ t('pages.app.common.retry') }}
          </button>
        </p>
        <div v-else-if="loading" class="start-form-options__loading">
          <Loading size="24px" />
        </div>
        <div
          v-else-if="options.length"
          class="start-form-options__list"
          :aria-label="node.title"
          :role="node.multiple ? 'group' : 'radiogroup'"
        >
          <button
            v-for="option in options"
            :key="String(option.value)"
            :aria-pressed="isSelected(option.value)"
            class="start-form-options__item"
            :class="{ 'is-selected': isSelected(option.value) }"
            :disabled="disabled || node.disabled || option.disabled"
            type="button"
            @click="toggle(option.value)"
          >
            <span>{{ option.label }}</span>
            <Icon v-if="isSelected(option.value)" name="success" size="16" />
          </button>
        </div>
        <MudEmptyState
          v-else
          :description="t('pages.app.start.form.noOptionsDescription')"
          icon="search"
          :title="t('pages.app.start.form.noOptionsTitle')"
        />
        <Button
          v-if="node.multiple"
          block
          class="start-form-options__done"
          type="primary"
          @click="sheetOpen = false"
        >
          {{ t('pages.app.common.done') }}
        </Button>
      </MudSheet>
    </template>
  </div>
</template>

<style scoped>
.start-form-options__chips {
  display: flex;
  flex-wrap: wrap;
  gap: var(--mud-space-2);
}

.start-form-options__chip {
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-3);
  font-size: var(--mud-font-size-medium);
  color: var(--mud-color-text-secondary);
  background: var(--mud-color-surface-sunken);
  border: 1px solid transparent;
  border-radius: var(--mud-radius-full);
  transition:
    background-color var(--mud-duration-fast) var(--mud-ease-standard),
    border-color var(--mud-duration-fast) var(--mud-ease-standard);
}

.start-form-options__chip.is-selected {
  font-weight: var(--mud-font-weight-medium);
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
  border-color: var(--mud-color-primary);
}

.start-form-options__trigger {
  display: flex;
  gap: var(--mud-space-2);
  align-items: center;
  justify-content: space-between;
  width: 100%;
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-3);
  font-size: var(--mud-font-size-medium);
  color: var(--mud-color-text);
  text-align: left;
  background: var(--mud-color-surface-sunken);
  border: 1px solid transparent;
  border-radius: var(--mud-radius-md);
}

.start-form-options__summary {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.start-form-options__summary.is-placeholder {
  color: var(--mud-color-text-tertiary);
}

.start-form-options__list {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-2);
  margin-top: var(--mud-space-3);
}

.start-form-options__item {
  display: flex;
  gap: var(--mud-space-2);
  align-items: center;
  justify-content: space-between;
  width: 100%;
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-3);
  font-size: var(--mud-font-size-medium);
  color: var(--mud-color-text);
  text-align: left;
  background: var(--mud-color-surface-sunken);
  border: 1px solid transparent;
  border-radius: var(--mud-radius-md);
}

.start-form-options__item.is-selected {
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
  border-color: var(--mud-color-primary);
}

.start-form-options__loading {
  display: flex;
  justify-content: center;
  padding: var(--mud-space-6) 0;
}

.start-form-options__error {
  margin: var(--mud-space-3) 0 0;
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-danger);
}

.start-form-options__retry {
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-2);
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-primary);
  background: none;
  border: 0;
}

.start-form-options__done {
  margin-top: var(--mud-space-4);
}
</style>
