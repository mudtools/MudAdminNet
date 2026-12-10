<script setup lang="ts">
import type {
  AiAgentModelParameters,
  AiSamplingOverride,
} from '@mud/contracts/ai';

import { computed, reactive, ref } from 'vue';

import { ExperimentOutlined } from '@antdv-next/icons';
import { Button, Input, InputNumber, Popover } from 'antdv-next';

/**
 * 本轮采样参数调试入口（PRD-23 G3）：
 * 仅管理端注入（platform.debugSampling），只影响下一轮、不落库；
 * 面板同时回显服务端下发的本轮生效参数，便于核对覆盖是否被采纳。
 */
const props = withDefaults(
  defineProps<{
    disabled?: boolean;
    /** 服务端回显的本轮生效参数（覆盖后终值） */
    effectiveParameters?: AiAgentModelParameters | null;
  }>(),
  { effectiveParameters: null, disabled: false },
);

const emit = defineEmits<{
  /** 应用覆盖（空表单表示清除） */
  apply: [value: AiSamplingOverride | null];
}>();

type Draft = {
  maxOutputTokens: '' | number;
  reasoningEffort: string;
  temperature: '' | number;
  topP: '' | number;
};

const draft = reactive<Draft>(emptyDraft());
const open = ref(false);

function emptyDraft(): Draft {
  return {
    temperature: '',
    topP: '',
    maxOutputTokens: '',
    reasoningEffort: '',
  };
}

const effectiveText = computed(() => {
  const value = props.effectiveParameters;
  if (!value) {
    return '';
  }
  const parts = [
    value.temperature !== null && value.temperature !== undefined
      ? `temperature=${value.temperature}`
      : '',
    value.topP !== null && value.topP !== undefined ? `topP=${value.topP}` : '',
    value.maxOutputTokens !== null && value.maxOutputTokens !== undefined
      ? `maxOutputTokens=${value.maxOutputTokens}`
      : '',
    value.reasoningEffort ? `reasoningEffort=${value.reasoningEffort}` : '',
  ].filter(Boolean);
  return parts.length > 0 ? `本轮生效：${parts.join(' · ')}` : '';
});

function toNumber(value: '' | number): null | number {
  return typeof value === 'number' && Number.isFinite(value) ? value : null;
}

function submit() {
  const override: AiSamplingOverride = {
    temperature: toNumber(draft.temperature),
    topP: toNumber(draft.topP),
    maxOutputTokens: toNumber(draft.maxOutputTokens),
    reasoningEffort: draft.reasoningEffort.trim() || null,
  };
  const empty =
    override.temperature === null &&
    override.topP === null &&
    override.maxOutputTokens === null &&
    override.reasoningEffort === null;
  emit('apply', empty ? null : override);
  open.value = false;
}

function clear() {
  Object.assign(draft, emptyDraft());
  emit('apply', null);
  open.value = false;
}
</script>

<template>
  <Popover placement="bottomRight" trigger="click" v-model:open="open">
    <Button
      size="small"
      type="text"
      aria-label="本轮参数调试"
      :disabled="disabled"
    >
      <template #icon><ExperimentOutlined /></template>
      参数调试
    </Button>
    <template #content>
      <div class="flex w-64 flex-col gap-2 text-xs">
        <p class="text-muted-foreground m-0">
          仅对下一轮生效，不落库；留空表示沿用智能体快照值。
        </p>
        <label class="flex items-center justify-between gap-2">
          <span class="text-muted-foreground shrink-0">temperature</span>
          <InputNumber
            v-model="draft.temperature"
            class="w-32"
            :min="0"
            :max="2"
            :step="0.1"
            placeholder="快照值"
            size="small"
          />
        </label>
        <label class="flex items-center justify-between gap-2">
          <span class="text-muted-foreground shrink-0">topP</span>
          <InputNumber
            v-model="draft.topP"
            class="w-32"
            :min="0"
            :max="1"
            :step="0.05"
            placeholder="快照值"
            size="small"
          />
        </label>
        <label class="flex items-center justify-between gap-2">
          <span class="text-muted-foreground shrink-0">maxOutputTokens</span>
          <InputNumber
            v-model="draft.maxOutputTokens"
            class="w-32"
            :min="1"
            :step="100"
            placeholder="快照值"
            size="small"
          />
        </label>
        <label class="flex items-center justify-between gap-2">
          <span class="text-muted-foreground shrink-0">reasoningEffort</span>
          <Input
            v-model="draft.reasoningEffort"
            class="w-32"
            placeholder="如 medium"
            size="small"
            allow-clear
          />
        </label>
        <div class="flex items-center justify-between gap-2">
          <span class="text-muted-foreground truncate">{{
            effectiveText || '尚无生效参数回显'
          }}</span>
        </div>
        <div class="flex justify-end gap-1">
          <Button size="small" type="text" @click="clear">清除</Button>
          <Button size="small" type="primary" @click="submit">应用</Button>
        </div>
      </div>
    </template>
  </Popover>
</template>
