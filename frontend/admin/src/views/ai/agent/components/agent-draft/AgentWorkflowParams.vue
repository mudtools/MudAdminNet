<script lang="ts" setup>
import type { WorkflowParamMeta } from '../../composables/workflow-param-schema';

import { computed, ref, watch } from 'vue';

import {
  FormInput,
  FormInputNumber,
  FormSelect,
  FormTextArea,
} from '@/components/global/form';
import { FormItem, Switch } from 'antdv-next';

import { useAgentDraftContext } from '../../composables/agent-draft-context';
import {
  fromWorkflowArrayValue,
  readWorkflowParamMetas,
  toWorkflowArrayValue,
} from '../../composables/workflow-param-schema';

defineOptions({ name: 'AgentWorkflowParams' });

const props = defineProps<{
  modelValue?: null | Record<string, unknown>;
  /** 节点描述符下发的 paramSchema；面板只读该结构，不在前端复刻校验规则 */
  schema?: null | Record<string, unknown>;
}>();

const emit = defineEmits<{
  'update:modelValue': [value: Record<string, unknown>];
}>();

const { t } = useAgentDraftContext();

const metas = computed(() => readWorkflowParamMetas(props.schema));

// 面板内部保留一份可变对象：每次变更整体回抛，避免与父级节点对象双写
const current = ref<Record<string, unknown>>({
  ...(props.modelValue ?? {}),
});

const jsonDrafts = ref<Record<string, string>>({});
const jsonErrors = ref<Record<string, boolean>>({});

watch(
  () => props.modelValue,
  (value) => {
    current.value = { ...(value ?? {}) };
    jsonDrafts.value = {};
    jsonErrors.value = {};
  },
  { deep: true },
);

function setParam(key: string, value: unknown) {
  current.value = { ...current.value, [key]: value };
  emit('update:modelValue', current.value);
}

function removeParam(key: string) {
  const next = { ...current.value };
  delete next[key];
  current.value = next;
  emit('update:modelValue', current.value);
}

/** 数值参数统一在脚本内收窄类型，模板只负责绑定 */
function numericValue(meta: WorkflowParamMeta) {
  return current.value[meta.key] as null | number | undefined;
}

function labelOf(meta: WorkflowParamMeta) {
  return `${meta.key}${meta.required ? ' *' : ''}`;
}

function hintOf(meta: WorkflowParamMeta) {
  const parts: string[] = [];
  if (typeof meta.description === 'string' && meta.description) {
    parts.push(meta.description);
  }
  if (meta.enumOptions.length > 0) {
    parts.push(
      t('pages.ai.agent.paramEnum', {
        values: meta.enumOptions.map((item) => item.label).join(' / '),
      }),
    );
  }
  if (meta.minimum !== undefined || meta.maximum !== undefined) {
    parts.push(
      t('pages.ai.agent.paramRange', {
        max: meta.maximum ?? '-',
        min: meta.minimum ?? '-',
      }),
    );
  }
  if (meta.maxLength !== undefined) {
    parts.push(t('pages.ai.agent.paramMaxLength', { count: meta.maxLength }));
  }
  if (meta.maxItems !== undefined) {
    parts.push(t('pages.ai.agent.paramMaxItems', { count: meta.maxItems }));
  }
  return parts.length > 0 ? parts.join('；') : undefined;
}

function jsonModelOf(key: string) {
  return computed({
    get: () =>
      jsonDrafts.value[key] ??
      JSON.stringify(current.value[key] ?? null, null, 2),
    set: (text: string) => {
      jsonDrafts.value[key] = text;
    },
  });
}

function commitJson(key: string) {
  const text = jsonDrafts.value[key];
  if (text === undefined) {
    return;
  }
  try {
    const parsed: unknown = JSON.parse(text);
    if (
      typeof parsed !== 'object' ||
      parsed === null ||
      Array.isArray(parsed)
    ) {
      throw new Error('params must be a JSON object');
    }
    jsonErrors.value[key] = false;
    delete jsonDrafts.value[key];
    setParam(key, parsed as Record<string, unknown>);
  } catch {
    // 非法 JSON 只标记不写入：避免半成品配置被保存进草稿
    jsonErrors.value[key] = true;
  }
}
</script>

<template>
  <div>
    <div
      v-if="metas.length === 0"
      class="bg-muted/40 text-muted-foreground rounded-md px-3 py-2 text-xs"
    >
      {{ t('pages.ai.agent.nodeParamsEmpty') }}
    </div>
    <template v-else>
      <div v-for="meta in metas" :key="meta.key" class="mb-3">
        <FormItem
          layout="vertical"
          :label="labelOf(meta)"
          :tooltip="hintOf(meta)"
        >
          <FormSelect
            v-if="meta.kind === 'string' && meta.enumOptions.length > 0"
            :value="current[meta.key]"
            allow-clear
            :options="meta.enumOptions"
            @update:value="setParam(meta.key, $event)"
          />
          <FormTextArea
            v-else-if="meta.kind === 'string' && meta.multiline"
            :value="current[meta.key]"
            :rows="3"
            @update:value="setParam(meta.key, $event)"
          />
          <FormInput
            v-else-if="meta.kind === 'string'"
            :value="current[meta.key]"
            allow-clear
            @update:value="setParam(meta.key, $event)"
          />
          <FormInputNumber
            v-else-if="meta.kind === 'integer' || meta.kind === 'number'"
            style="width: 100%"
            :max="meta.maximum"
            :min="meta.minimum"
            :step="meta.kind === 'integer' ? 1 : 0.1"
            :value="numericValue(meta)"
            @update:value="setParam(meta.key, $event)"
          />
          <Switch
            v-else-if="meta.kind === 'boolean'"
            :checked="Boolean(current[meta.key])"
            @update:checked="setParam(meta.key, $event)"
          />
          <template v-else-if="meta.kind === 'array'">
            <FormSelect
              style="width: 100%"
              mode="tags"
              :max-count="meta.maxItems ?? undefined"
              :value="fromWorkflowArrayValue(current[meta.key])"
              :token-separators="[',']"
              @update:value="
                setParam(
                  meta.key,
                  toWorkflowArrayValue($event as string[], meta.itemType),
                )
              "
            />
            <div class="text-muted-foreground mt-1 text-xs">
              {{ t('pages.ai.agent.paramTagsHint') }}
            </div>
          </template>
          <template v-else-if="meta.kind === 'object'">
            <textarea
              class="hover:border-primary focus:border-primary w-full rounded-md border border-gray-300 px-3 py-2 font-mono text-xs focus:outline-none"
              :class="{ 'border-red-500': jsonErrors[meta.key] }"
              rows="4"
              :value="jsonModelOf(meta.key).value"
              @input="
                jsonModelOf(meta.key).value = (
                  $event.target as HTMLTextAreaElement
                ).value
              "
              @blur="commitJson(meta.key)"
            />
            <div v-if="jsonErrors[meta.key]" class="mt-1 text-xs text-red-500">
              {{ t('pages.ai.agent.paramJsonInvalid') }}
            </div>
          </template>
        </FormItem>
        <a-button
          v-if="!meta.required && current[meta.key] !== undefined"
          size="small"
          type="link"
          @click="removeParam(meta.key)"
        >
          {{ t('pages.ai.agent.paramClear') }}
        </a-button>
      </div>
    </template>
  </div>
</template>
