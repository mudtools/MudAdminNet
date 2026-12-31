<script setup lang="ts">
import type { AiPendingAction } from '@mud/contracts/ai';

import { computed, reactive, watch } from 'vue';

import { Button, Tag } from 'antdv-next';

/**
 * 编排挂起待办卡片：graph 运行在 UserFillUp / Approval / 工具审批节点挂起时，
 * 由 SSE `phase=waiting_user` 帧或断线重连快照渲染。确认/驳回统一走
 * `POST ai/orchestration/runs/{runId}/resume`，绝不调用 config 链路的工具确认端点。
 */

interface FormFieldSchema {
  type?: string;
  title?: string;
  description?: string;
  enum?: string[];
  default?: unknown;
}

interface FormSchema {
  type?: string;
  properties?: Record<string, FormFieldSchema>;
  required?: string[];
}

const props = defineProps<{
  action: AiPendingAction;
  loading?: boolean;
}>();

const emit = defineEmits<{
  confirm: [payload: Record<string, unknown>];
  reject: [];
}>();

const kind = computed(() => props.action.actionKind ?? 'approval');

const schema = computed<FormSchema>(() => {
  if (!props.action.formSchemaJson) {
    return {};
  }
  try {
    return JSON.parse(props.action.formSchemaJson) as FormSchema;
  } catch {
    return {};
  }
});

const fields = computed(() => {
  const properties = schema.value.properties ?? {};
  return Object.entries(properties).map(([name, definition]) => ({
    name,
    definition,
    label: definition.title || name,
    required: (schema.value.required ?? []).includes(name),
  }));
});

const requiredFields = computed(
  () => new Set(props.action.requiredFields ?? schema.value.required ?? []),
);

const draft = reactive<Record<string, unknown>>({});

/** 切换待办或 schema 变化时重置草稿，回填 schema 显式声明的默认值 */
function resetDraft() {
  for (const key of Object.keys(draft)) {
    delete draft[key];
  }
  for (const [name, definition] of Object.entries(
    schema.value.properties ?? {},
  )) {
    if (definition.default !== undefined) {
      draft[name] = definition.default;
    }
  }
}

watch(
  () => [
    props.action.id,
    props.action.runId,
    props.action.nodeId,
    props.action.actionKind,
    props.action.formSchemaJson,
  ],
  resetDraft,
  { immediate: true },
);

/** 必填未填满时禁用提交；服务端仍是唯一权威，前端只做即时回显 */
const canSubmit = computed(() =>
  fields.value.every((field) => {
    if (!requiredFields.value.has(field.name)) {
      return true;
    }
    const value = draft[field.name];
    return !(value === undefined || value === null || value === '');
  }),
);

const isApproval = computed(
  () => kind.value === 'approval' || kind.value === 'tool_approval',
);

function submit() {
  if (!canSubmit.value) {
    return;
  }
  // 只提交用户可见字段：未渲染的 schema 属性按缺省处理，避免脏值进入画布变量
  const payload: Record<string, unknown> = {};
  for (const field of fields.value) {
    if (draft[field.name] !== undefined) {
      payload[field.name] = draft[field.name];
    }
  }
  emit('confirm', payload);
}
</script>

<template>
  <div
    v-if="isApproval"
    class="bg-card flex flex-col gap-2 rounded-lg border border-dashed px-3 py-2"
  >
    <div class="flex items-center gap-2 text-sm font-medium">
      <span class="truncate">{{ action.title }}</span>
      <Tag class="ml-auto" color="warning">待审批</Tag>
    </div>
    <div class="text-muted-foreground text-xs leading-5">
      {{ action.summary }}
    </div>
    <div class="flex items-center justify-end gap-2">
      <Button :disabled="loading" size="small" @click="emit('reject')">
        驳回
      </Button>
      <Button
        :loading="loading"
        size="small"
        type="primary"
        @click="emit('confirm', { approved: true })"
      >
        批准
      </Button>
    </div>
  </div>

  <div
    v-else
    class="bg-card flex flex-col gap-2 rounded-lg border border-dashed px-3 py-2"
  >
    <div class="flex items-center gap-2 text-sm font-medium">
      <span class="truncate">{{ action.title }}</span>
      <Tag class="ml-auto">待填表</Tag>
    </div>
    <div class="text-muted-foreground text-xs leading-5">
      {{ action.summary }}
    </div>
    <div
      v-if="fields.length"
      class="bg-muted/40 flex flex-col gap-2 rounded-md px-2 py-1.5"
    >
      <label
        v-for="field in fields"
        :key="field.name"
        class="grid grid-cols-[minmax(0,7rem)_1fr] items-center gap-2 text-xs"
      >
        <span class="truncate opacity-80" :title="field.name">
          {{ field.label
          }}<span v-if="field.required" class="ml-0.5 text-red-500">*</span>
        </span>
        <input
          v-if="field.definition.type === 'boolean'"
          v-model="draft[field.name]"
          type="checkbox"
        />
        <input
          v-else-if="field.definition.type === 'number'"
          v-model="draft[field.name]"
          type="number"
        />
        <input v-else v-model="draft[field.name]" type="text" />
      </label>
    </div>
    <p v-else class="text-muted-foreground text-xs">
      该表单未声明字段，可直接提交由后续节点继续处理。
    </p>
    <div class="flex items-center justify-end gap-2">
      <Button
        :disabled="loading || !canSubmit"
        :loading="loading"
        size="small"
        type="primary"
        @click="submit"
      >
        提交
      </Button>
    </div>
  </div>
</template>
