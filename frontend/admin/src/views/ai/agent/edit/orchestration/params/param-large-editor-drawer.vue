<script lang="ts" setup>
import { computed, nextTick, ref, watch } from 'vue';
import { useI18n } from 'vue-i18n';

import { Drawer, Select } from 'antdv-next';

import { insertAtCursor } from './param-variable-options';

defineOptions({ name: 'ParamLargeEditorDrawer' });

const props = withDefaults(
  defineProps<{
    /** 等宽字体 + Tab 缩进（脚本场景） */
    code?: boolean;
    /** 校验并只回传合法 JSON（json-text 场景） */
    json?: boolean;
    open: boolean;
    rows?: number;
    title: string;
    value?: string;
    /** 插入变量分组选项（模板场景）；为空时不显示插入工具条 */
    variableOptions?: Array<{
      label: string;
      options: Array<{ label: string; value: string }>;
    }>;
  }>(),
  {
    value: '',
    code: false,
    json: false,
    rows: 18,
    variableOptions: () => [],
  },
);

const emit = defineEmits<{
  'update:open': [value: boolean];
  'update:value': [value: string];
}>();

const { t } = useI18n();

const textareaRef = ref<HTMLTextAreaElement>();
const picked = ref<null | string>(null);
const draft = ref('');
const jsonError = ref(false);

watch(
  () => props.open,
  (next) => {
    if (next) {
      draft.value = props.value;
      jsonError.value = false;
      picked.value = null;
    }
  },
  { immediate: true },
);

const hasError = computed(() => props.json && jsonError.value);

function tryEmitJson(text: string) {
  try {
    JSON.parse(text);
    jsonError.value = false;
    emit('update:value', text);
  } catch {
    jsonError.value = true;
  }
}

function onInput(event: Event) {
  const next = (event.target as HTMLTextAreaElement).value;
  draft.value = next;
  if (props.json) {
    tryEmitJson(next);
  } else {
    emit('update:value', next);
  }
}

function formatDraft() {
  try {
    const parsed: unknown = JSON.parse(draft.value);
    draft.value = JSON.stringify(parsed, null, 2);
    jsonError.value = false;
    emit('update:value', draft.value);
  } catch {
    jsonError.value = true;
  }
}

function onCodeTab(event: KeyboardEvent) {
  const target = event.target as HTMLTextAreaElement;
  const start = target.selectionStart;
  const end = target.selectionEnd;
  draft.value = `${draft.value.slice(0, start)}\t${draft.value.slice(end)}`;
  emit('update:value', draft.value);
  void nextTick(() => {
    target.setSelectionRange(start + 1, start + 1);
  });
}

function onPick(value: unknown) {
  if (typeof value !== 'string' || !value) {
    return;
  }
  const el = textareaRef.value;
  const result = insertAtCursor(
    draft.value,
    value,
    el?.selectionStart,
    el?.selectionEnd,
  );
  draft.value = result.value;
  picked.value = null;
  if (props.json) {
    tryEmitJson(result.value);
  } else {
    emit('update:value', result.value);
  }
  void nextTick(() => {
    if (el) {
      el.focus();
      el.setSelectionRange(result.cursor, result.cursor);
    }
  });
}
</script>

<template>
  <Drawer
    :open="open"
    :title="title"
    placement="right"
    :width="720"
    destroy-on-close
    @close="emit('update:open', false)"
  >
    <div class="flex h-full flex-col gap-2">
      <div v-if="variableOptions.length > 0" class="flex items-center gap-2">
        <span class="text-muted-foreground text-xs">
          {{ t('pages.ai.agent.paramInsertVariable') }}
        </span>
        <Select
          v-model:value="picked"
          size="small"
          style="width: 220px"
          show-search
          option-filter-prop="label"
          :options="variableOptions"
          :placeholder="t('pages.ai.agent.paramInsertVariable')"
          @update:value="onPick"
        />
      </div>
      <textarea
        ref="textareaRef"
        v-model="draft"
        class="border-border bg-background min-h-0 w-full flex-1 rounded-md border px-3 py-2 text-xs leading-5"
        :class="[
          code || json ? 'font-mono' : '',
          hasError ? 'border-red-500' : '',
        ]"
        :rows="rows"
        spellcheck="false"
        @keydown.tab.prevent="code ? onCodeTab($event) : undefined"
        @input="onInput"
      />
      <div
        v-if="json"
        class="flex items-center justify-between text-xs text-red-500"
      >
        <span v-if="hasError">
          {{ t('pages.ai.agent.paramJsonInvalid') }}
        </span>
        <span v-else></span>
        <a-button size="small" @click="formatDraft">
          {{ t('pages.ai.agent.paramFormatJson') }}
        </a-button>
      </div>
    </div>
  </Drawer>
</template>
