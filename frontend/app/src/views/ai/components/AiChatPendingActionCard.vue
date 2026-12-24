<script setup lang="ts">
import type { AiPendingAction } from '@mud/contracts/ai';
import type { AiPendingActionRow } from '@mud/core/ai';

import { computed, reactive } from 'vue';

import { $t as t } from '@/locales';

interface FormFieldSchema {
  type?: string;
  title?: string;
}

interface FormSchema {
  properties?: Record<string, FormFieldSchema>;
  required?: string[];
}

const props = defineProps<{
  action: AiPendingAction;
  busy: boolean;
  confirmLabel: string;
  rows: AiPendingActionRow[];
}>();

const emit = defineEmits<{
  cancel: [];
  confirm: [payload?: Record<string, unknown>];
}>();

/** 编排挂起（runId 非空）才展示表单/审批动作；config 链路保持既有确认卡片 */
const isOrchestration = computed(() => props.action.runId != null);

const isFillUp = computed(
  () =>
    isOrchestration.value && (props.action.actionKind ?? '') === 'user_fillup',
);

const isApproval = computed(
  () =>
    isOrchestration.value &&
    ((props.action.actionKind ?? '') === 'approval' ||
      (props.action.actionKind ?? '') === 'tool_approval'),
);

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
  const required = new Set(
    props.action.requiredFields ?? schema.value.required ?? [],
  );
  return Object.entries(properties).map(([name, definition]) => ({
    name,
    label: definition.title || name,
    type: definition.type ?? 'string',
    required: required.has(name),
  }));
});

const draft = reactive<Record<string, unknown>>({});

const canSubmit = computed(() =>
  fields.value.every((field) => {
    if (!field.required) {
      return true;
    }
    const value = draft[field.name];
    return !(value === undefined || value === null || value === '');
  }),
);

function submitFillUp() {
  if (!canSubmit.value) {
    return;
  }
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
  <div v-if="isFillUp" class="ai-pending">
    <p class="ai-pending__title">{{ action.title }}</p>
    <p class="ai-pending__summary">{{ action.summary }}</p>
    <div v-if="fields.length" class="ai-pending__rows ai-pending__form">
      <label
        v-for="field in fields"
        :key="field.name"
        class="ai-pending__form-row"
      >
        <span class="ai-pending__form-label">
          {{ field.label
          }}<span v-if="field.required" class="ai-pending__required">*</span>
        </span>
        <input
          v-if="field.type === 'boolean'"
          v-model="draft[field.name]"
          type="checkbox"
        />
        <input
          v-else-if="field.type === 'number'"
          v-model="draft[field.name]"
          type="number"
        />
        <input v-else v-model="draft[field.name]" type="text" />
      </label>
    </div>
    <p v-else class="ai-pending__hint">
      {{ t('pages.app.ai.pending.fillUpHint') }}
    </p>
    <div class="ai-pending__actions">
      <button
        class="ai-pending__btn is-primary"
        :disabled="busy || !canSubmit"
        type="button"
        @click="submitFillUp"
      >
        {{ confirmLabel }}
      </button>
    </div>
  </div>

  <div v-else-if="isApproval" class="ai-pending">
    <p class="ai-pending__title">{{ action.title }}</p>
    <p class="ai-pending__summary">{{ action.summary }}</p>
    <div class="ai-pending__actions">
      <button
        class="ai-pending__btn"
        :disabled="busy"
        type="button"
        @click="emit('cancel')"
      >
        {{ t('pages.app.ai.pending.reject') }}
      </button>
      <button
        class="ai-pending__btn is-primary"
        :disabled="busy"
        type="button"
        @click="emit('confirm', { approved: true })"
      >
        {{ confirmLabel }}
      </button>
    </div>
  </div>

  <div v-else class="ai-pending">
    <p class="ai-pending__title">{{ action.title }}</p>
    <p class="ai-pending__summary">{{ action.summary }}</p>
    <ul v-if="rows.length" class="ai-pending__rows">
      <li v-for="row in rows" :key="row.field">
        <span class="ai-pending__field">{{ row.field }}</span>
        <span class="ai-pending__value">
          <template v-if="row.quote">“{{ row.quote }}”→</template
          >{{ row.value }}
        </span>
      </li>
    </ul>
    <div class="ai-pending__actions">
      <button
        class="ai-pending__btn is-primary"
        :disabled="busy"
        type="button"
        @click="emit('confirm')"
      >
        {{ confirmLabel }}
      </button>
      <button
        class="ai-pending__btn"
        :disabled="busy"
        type="button"
        @click="emit('cancel')"
      >
        {{ t('pages.app.common.cancel') }}
      </button>
    </div>
  </div>
</template>
