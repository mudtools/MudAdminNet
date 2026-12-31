<script setup lang="ts">
import type { AiAutoTaskRecipientOption } from '@mud/contracts/ai';

import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue';

import { aiAutoTaskRecipients } from '@/api/ai/auto-task';
import { useI18n } from '@mud/ui/locales';
import { message, Select } from 'antdv-next';

import { AUTO_TASK_MESSAGE_NS as NS } from './auto-task';
import { autoTaskErrorMessage } from './auto-task-errors';

const props = withDefaults(
  defineProps<{
    currentUser?: null | { id: string; name: string };
    disabled?: boolean;
    modelValue: string[];
  }>(),
  { currentUser: null, disabled: false },
);

const emit = defineEmits<{
  labelsChange: [labels: Record<string, string>];
  'update:modelValue': [value: string[]];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const results = ref<AiAutoTaskRecipientOption[]>([]);
const labelMap = ref<Record<string, string>>({});
const loading = ref(false);
const searchKeyword = ref('');
let searchTimer: ReturnType<typeof setTimeout> | undefined;
let requestSeq = 0;

const selected = computed<string[]>({
  get: () => props.modelValue,
  set: (value) => emit('update:modelValue', value ?? []),
});

const selectOptions = computed(() => {
  const seen = new Set<string>();
  const options: { label: string; value: string }[] = [];
  for (const item of results.value) {
    if (seen.has(item.userId)) {
      continue;
    }
    seen.add(item.userId);
    options.push({
      label: labelMap.value[item.userId] ?? item.nickName ?? item.userName,
      value: item.userId,
    });
  }
  for (const id of props.modelValue) {
    if (seen.has(id)) {
      continue;
    }
    seen.add(id);
    options.push({ label: labelMap.value[id] ?? id, value: id });
  }
  return options;
});

function mergeLabels(next: Record<string, string>) {
  labelMap.value = { ...labelMap.value, ...next };
  emit('labelsChange', { ...labelMap.value });
}

function optionLabelOf(item: AiAutoTaskRecipientOption) {
  return t(`${NS}.recipient.optionLabel`, {
    name: item.nickName || item.userName,
    userName: item.userName,
  });
}

async function loadRecipients(keyword: string) {
  const current = ++requestSeq;
  loading.value = true;
  try {
    const list = await aiAutoTaskRecipients(keyword.trim() || undefined);
    if (current !== requestSeq) {
      return;
    }
    results.value = list ?? [];
    const labels: Record<string, string> = {};
    for (const item of results.value) {
      labels[item.userId] = optionLabelOf(item);
    }
    mergeLabels(labels);
  } catch (caught) {
    if (current !== requestSeq) {
      return;
    }
    results.value = [];
    message.error(
      autoTaskErrorMessage(caught, t(`${NS}.recipient.loadFailed`)),
    );
  } finally {
    if (current === requestSeq) {
      loading.value = false;
    }
  }
}

function handleSearch(value: string) {
  searchKeyword.value = value;
  if (searchTimer) {
    clearTimeout(searchTimer);
  }
  searchTimer = setTimeout(() => {
    searchTimer = undefined;
    void loadRecipients(searchKeyword.value);
  }, 250);
}

watch(
  () => props.currentUser,
  (user) => {
    if (user?.id) {
      mergeLabels({ [user.id]: user.name });
    }
  },
  { immediate: true },
);

watch(
  () => props.modelValue,
  (ids) => {
    const labels: Record<string, string> = {};
    for (const item of results.value) {
      if (ids.includes(item.userId)) {
        labels[item.userId] = optionLabelOf(item);
      }
    }
    if (Object.keys(labels).length > 0) {
      mergeLabels(labels);
    }
  },
);

onMounted(() => {
  void loadRecipients('');
});

onBeforeUnmount(() => {
  if (searchTimer) {
    clearTimeout(searchTimer);
  }
});
</script>

<template>
  <Select
    v-model:value="selected"
    allow-clear
    class="w-full"
    :disabled="disabled"
    :filter-option="false"
    :loading="loading"
    mode="multiple"
    :not-found-content="$t('pages.ai.agentRun.autoTask.recipient.empty')"
    :options="selectOptions"
    :placeholder="$t('pages.ai.agentRun.autoTask.recipient.searchPlaceholder')"
    show-search
    @search="handleSearch"
  />
</template>
