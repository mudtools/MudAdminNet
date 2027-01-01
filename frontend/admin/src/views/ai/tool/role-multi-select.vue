<script setup lang="ts">
import type { AiToolRoleGrantItem } from '@/api/ai/tool/model';
import type { ID } from '@/api/common';

import { computed, h } from 'vue';

import { useI18n } from '@mud/ui/locales';
import { Select } from 'antdv-next';

import { mergeRoleSelectOptions, useRoleOptions } from './use-role-options';

defineOptions({ name: 'ToolRoleMultiSelect' });

const props = withDefaults(
  defineProps<{
    disabled?: boolean;
    modelValue: ID[];
    placeholder?: string;
  }>(),
  { disabled: false, placeholder: '' },
);

const emit = defineEmits<{
  'update:modelValue': [value: ID[]];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const {
  hasMore,
  known,
  loadMore,
  loading,
  nameOf,
  reload,
  rememberGrants,
  roles,
  search,
} = useRoleOptions(() => {
  window.message.error(t('pages.ai.tool.drawer.roleLoadFailed'));
});

const options = computed(() =>
  mergeRoleSelectOptions(roles.value, known.value, props.modelValue),
);

function renderOption(params: {
  info?: { index: number };
  option: { label?: unknown; value?: ID };
}) {
  const { option } = params;
  const role = known.value.get(String(option.value));
  return h('div', { class: 'flex items-center justify-between gap-3' }, [
    h(
      'span',
      { class: 'min-w-0 truncate' },
      role?.name ?? String(option.label ?? option.value ?? ''),
    ),
    role?.code
      ? h(
          'span',
          { class: 'text-muted-foreground shrink-0 font-mono text-xs' },
          role.code,
        )
      : null,
  ]);
}

function handleSearch(value: string) {
  search(value);
}

function handleChange(value: unknown) {
  emit('update:modelValue', Array.isArray(value) ? (value as ID[]) : []);
}

function handlePopupScroll(event: Event) {
  if (!hasMore.value) {
    return;
  }
  const target = event.target as HTMLElement | null;
  if (!target) {
    return;
  }
  if (target.scrollTop + target.clientHeight >= target.scrollHeight - 16) {
    void loadMore();
  }
}

function rememberGrantsAndReset(grants: AiToolRoleGrantItem[]) {
  rememberGrants(grants);
}

defineExpose({
  loadMore,
  nameOf,
  reload,
  rememberGrants: rememberGrantsAndReset,
});
</script>

<template>
  <Select
    :disabled="disabled"
    :filter-option="false"
    :loading="loading"
    mode="multiple"
    :not-found-content="$t('pages.ai.tool.drawer.roleNoMatch')"
    :option-render="renderOption"
    :options="options"
    :placeholder="
      placeholder || $t('pages.ai.tool.drawer.roleSelectPlaceholder')
    "
    show-search
    style="width: 100%"
    :value="modelValue"
    @popup-scroll="handlePopupScroll"
    @search="handleSearch"
    @update:value="handleChange"
  />
</template>
