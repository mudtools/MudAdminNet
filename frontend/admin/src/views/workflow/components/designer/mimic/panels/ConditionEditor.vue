<script setup lang="ts">
import type {
  ConditionAst,
  ConditionComparisonValue,
  WorkflowConditionOperator,
  WorkflowFieldDescriptor,
} from '@mud/workflow/core';

import type {
  ConditionRow,
  ConditionRowErrorCode,
} from './components/condition-row-utils';

import { computed, ref, watch } from 'vue';

import { useI18n } from '@mud/ui/locales';
import {
  CONDITION_AST_MAX_GROUP_CHILDREN,
  conditionSummary,
  decodeConditionAst,
  parseCondition,
  serializeConditionAst,
  validateConditionDsl,
} from '@mud/workflow/core';
import { Button, Select, TextArea } from 'antdv-next';

import {
  conditionCompareOf,
  conditionDescriptorOf,
  conditionFieldOptions,
  conditionOperatorOptions,
  conditionRowError,
  flattenConditionAst,
} from './components/condition-row-utils';
import ConditionValueInput from './components/condition-value-input.vue';

defineOptions({ name: 'ConditionEditor' });

const props = withDefaults(
  defineProps<{
    disabled?: boolean;
    fieldDescriptors?: readonly WorkflowFieldDescriptor[];
    modelValue?: string;
  }>(),
  { disabled: false, fieldDescriptors: () => [], modelValue: '' },
);

const emit = defineEmits<{ 'update:modelValue': [string] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

type EditorMode = 'advanced' | 'condition-v1';

const MODE_OPTIONS: { labelKey: string; value: EditorMode }[] = [
  {
    labelKey: 'pages.workflow.mimic.conditionEditor.modeNormal',
    value: 'condition-v1',
  },
  {
    labelKey: 'pages.workflow.mimic.conditionEditor.modeExpression',
    value: 'advanced',
  },
];
const JOIN_OPTIONS = [
  { labelKey: 'pages.workflow.mimic.conditionEditor.joinAll', value: 'all' },
  { labelKey: 'pages.workflow.mimic.conditionEditor.joinAny', value: 'any' },
];
const ERROR_KEYS: Record<ConditionRowErrorCode, string> = {
  'dict-missing': 'pages.workflow.mimic.conditionEditor.errorDictMissing',
  'field-missing': 'pages.workflow.mimic.conditionEditor.errorFieldMissing',
  'membership-empty':
    'pages.workflow.mimic.conditionEditor.errorSelectAtLeastOne',
  'not-in-options': 'pages.workflow.mimic.conditionEditor.errorNotInOptions',
  'operator-unsupported':
    'pages.workflow.mimic.conditionEditor.errorOperatorUnsupported',
  'range-incomplete':
    'pages.workflow.mimic.conditionEditor.errorRangeIncomplete',
  'remote-missing': 'pages.workflow.mimic.conditionEditor.errorRemoteMissing',
  'type-mismatch': 'pages.workflow.mimic.conditionEditor.errorTypeMismatch',
  unsupported: 'pages.workflow.mimic.conditionEditor.errorFieldUnsupported',
  'value-empty': 'pages.workflow.mimic.conditionEditor.errorSelectCompare',
};

const modeOptions = computed(() =>
  MODE_OPTIONS.map((option) => ({
    label: t(option.labelKey),
    value: option.value,
  })),
);
const joinOptions = JOIN_OPTIONS.map((option) => ({
  label: t(option.labelKey),
  value: option.value,
}));
// 与 core 的条件组容量门禁保持一致，避免添加后无法序列化。
const maxConditions = CONDITION_AST_MAX_GROUP_CHILDREN;

const serialized = ref(props.modelValue ?? '');
const editorMode = ref<EditorMode>('condition-v1');
const advancedText = ref('');
const runtimeError = ref('');
const joinOp = ref<'all' | 'any'>('all');
let rowSeq = 0;

function createRow(): ConditionRow {
  rowSeq += 1;
  return { key: `row-${rowSeq}`, field: '', operator: 'eq', value: null };
}

const rows = ref<ConditionRow[]>([createRow()]);

function descriptorOf(field: string): undefined | WorkflowFieldDescriptor {
  return conditionDescriptorOf(field, props.fieldDescriptors);
}

function fieldOptions(field: string) {
  return conditionFieldOptions(field, props.fieldDescriptors, (value) =>
    t('pages.workflow.mimic.conditionEditor.currentField', { value }),
  );
}

function errorText(code: ConditionRowErrorCode, reason?: string): string {
  if (code === 'unsupported' && reason) return reason;
  return t(ERROR_KEYS[code]);
}

function firstRowError(): string {
  for (const row of rows.value) {
    const error = conditionRowError(row, descriptorOf(row.field));
    if (error) return errorText(error.code, error.reason);
  }
  return runtimeError.value;
}

const error = computed(() =>
  editorMode.value === 'condition-v1'
    ? firstRowError() || undefined
    : (validateConditionDsl(serialized.value) ?? undefined),
);
const summary = computed(() => conditionSummary(serialized.value));

function commitRaw(raw: string) {
  serialized.value = raw;
  if (raw !== (props.modelValue ?? '')) emit('update:modelValue', raw);
}

function buildAst(): ConditionAst | null {
  const compares = rows.value
    .map((row) => conditionCompareOf(row))
    .filter((item): item is NonNullable<typeof item> => item !== null);
  if (compares.length === 0) return null;
  if (compares.length === 1) return compares[0] ?? null;
  return {
    children: compares,
    op: joinOp.value,
  } as ConditionAst;
}

function commitVisual() {
  runtimeError.value = '';
  const ast = buildAst();
  if (!ast) {
    commitRaw('');
    return;
  }
  try {
    commitRaw(serializeConditionAst(ast));
  } catch (cause) {
    // 序列化也会执行体积与结构门禁；错误由下方预览区统一展示。
    runtimeError.value =
      cause instanceof Error
        ? cause.message
        : t('pages.workflow.mimic.conditionEditor.errorSerialize');
  }
}

function applyAst(ast: ConditionAst) {
  const flattened = flattenConditionAst(ast);
  if (!flattened) return false;
  joinOp.value = flattened.join;
  rows.value = flattened.compares.map((compare) => ({
    key: `row-${(rowSeq += 1)}`,
    field: compare.field,
    operator: compare.operator,
    value: compare.value,
  }));
  return true;
}

function loadValue(raw: string) {
  serialized.value = raw;
  runtimeError.value = '';
  const parsed = parseCondition(raw);
  if (!parsed.type) {
    editorMode.value = 'condition-v1';
    rows.value = [createRow()];
    joinOp.value = 'all';
    return;
  }
  const decoded = decodeConditionAst(raw);
  if (decoded.ast && applyAst(decoded.ast)) {
    editorMode.value = 'condition-v1';
    return;
  }
  editorMode.value = 'advanced';
  advancedText.value = raw;
}

function changeField(row: ConditionRow, value: unknown) {
  const next = value === null || value === undefined ? '' : String(value);
  row.field = next;
  const descriptor = descriptorOf(next);
  row.operator = descriptor?.allowedOperators.includes(row.operator)
    ? row.operator
    : (descriptor?.allowedOperators[0] ?? 'eq');
  resetRowValue(row);
  commitVisual();
}

function changeOperator(row: ConditionRow, value: WorkflowConditionOperator) {
  row.operator = value;
  resetRowValue(row);
  commitVisual();
}

function changeValue(
  row: ConditionRow,
  value: ConditionComparisonValue | null,
) {
  row.value = value;
  commitVisual();
}

function resetRowValue(row: ConditionRow) {
  const descriptor = descriptorOf(row.field);
  if (descriptor?.valueShape === 'multiSelect') {
    row.value = [];
    return;
  }
  if (descriptor?.valueShape === 'range') {
    row.value = ['', ''];
    return;
  }
  row.value = null;
}

function addRow() {
  if (rows.value.length >= CONDITION_AST_MAX_GROUP_CHILDREN) return;
  rows.value = [...rows.value, createRow()];
}

function removeRow(key: string) {
  rows.value = rows.value.filter((row) => row.key !== key);
  commitVisual();
}

function changeMode(mode: EditorMode) {
  editorMode.value = mode;
  if (mode === 'advanced') {
    advancedText.value = serialized.value;
    return;
  }
  const decoded = decodeConditionAst(serialized.value);
  if (decoded.ast?.op === 'compare') {
    rows.value = [
      {
        key: `row-${(rowSeq += 1)}`,
        field: decoded.ast.field,
        operator: decoded.ast.operator,
        value: decoded.ast.value,
      },
    ];
  } else if (decoded.ast?.op === 'all' || decoded.ast?.op === 'any') {
    applyAst(decoded.ast);
  } else {
    rows.value = [createRow()];
  }
}

function updateAdvanced(value?: number | string) {
  advancedText.value = String(value ?? '');
  commitRaw(advancedText.value);
}

watch(
  () => props.modelValue,
  (value) => {
    const raw = value ?? '';
    if (raw === serialized.value) return;
    loadValue(raw);
  },
);

loadValue(props.modelValue ?? '');
</script>

<template>
  <div class="flex flex-col gap-3">
    <div class="flex items-center gap-2">
      <span class="text-muted-foreground w-16 shrink-0 text-xs">{{
        $t('pages.workflow.mimic.conditionEditor.conditionType')
      }}</span>
      <Select
        :value="editorMode"
        :options="modeOptions"
        class="flex-1"
        :disabled="disabled"
        :status="error ? 'error' : undefined"
        @change="changeMode"
      />
    </div>

    <template v-if="editorMode === 'condition-v1'">
      <span
        v-if="!rows.some((row) => row.field)"
        class="text-muted-foreground text-xs"
      >
        {{ $t('pages.workflow.mimic.conditionEditor.emptyConditionHint') }}
      </span>
      <div v-if="rows.length > 1" class="flex items-center gap-2">
        <span class="text-muted-foreground w-16 shrink-0 text-xs">{{
          $t('pages.workflow.mimic.conditionEditor.joinLabel')
        }}</span>
        <Select
          v-model:value="joinOp"
          :options="joinOptions"
          class="flex-1"
          :disabled="disabled"
          @change="commitVisual"
        />
      </div>
      <div
        v-for="row in rows"
        :key="row.key"
        class="border-border flex flex-col gap-2 rounded-md border p-2"
      >
        <div class="flex items-center gap-2">
          <span class="text-muted-foreground w-16 shrink-0 text-xs">{{
            $t('pages.workflow.mimic.conditionEditor.field')
          }}</span>
          <Select
            :value="row.field || undefined"
            :options="fieldOptions(row.field)"
            class="min-w-0 flex-1"
            :disabled="disabled"
            :status="error ? 'error' : undefined"
            option-filter-prop="label"
            :placeholder="
              $t('pages.workflow.mimic.conditionEditor.selectField')
            "
            :aria-label="$t('pages.workflow.mimic.conditionEditor.selectField')"
            show-search
            allow-clear
            @change="changeField(row, $event)"
          />
        </div>
        <div class="flex items-center gap-2">
          <span class="text-muted-foreground w-16 shrink-0 text-xs">{{
            $t('pages.workflow.mimic.conditionEditor.operator')
          }}</span>
          <Select
            :value="row.operator"
            :options="conditionOperatorOptions(descriptorOf(row.field))"
            class="min-w-0 flex-1"
            :disabled="disabled || !descriptorOf(row.field)"
            :status="error ? 'error' : undefined"
            :placeholder="
              $t('pages.workflow.mimic.conditionEditor.selectOperator')
            "
            @change="(value: unknown) => changeOperator(row, value as never)"
          />
        </div>
        <div class="flex items-center gap-2">
          <span class="text-muted-foreground w-16 shrink-0 text-xs">{{
            $t('pages.workflow.mimic.conditionEditor.compareValue')
          }}</span>
          <ConditionValueInput
            :descriptor="descriptorOf(row.field)"
            :invalid="Boolean(conditionRowError(row, descriptorOf(row.field)))"
            :model-value="row.value"
            :operator="row.operator"
            :disabled="disabled"
            @update:model-value="(value) => changeValue(row, value)"
          />
        </div>
        <Button
          v-if="!disabled"
          size="small"
          danger
          class="self-start"
          @click="removeRow(row.key)"
        >
          {{ $t('pages.workflow.mimic.conditionEditor.removeCondition') }}
        </Button>
      </div>
      <Button
        v-if="!disabled"
        dashed
        block
        :disabled="rows.length >= maxConditions"
        @click="addRow"
      >
        {{ $t('pages.workflow.mimic.conditionEditor.addCondition') }}
      </Button>
      <span
        v-if="rows.length >= maxConditions"
        class="text-muted-foreground text-xs"
      >
        {{ $t('pages.workflow.mimic.conditionEditor.maxConditionsHint') }}
      </span>
      <div class="text-muted-foreground text-xs">
        {{ $t('pages.workflow.mimic.conditionEditor.formFieldHint') }}
      </div>
    </template>

    <div v-else class="flex flex-col gap-1">
      <div class="flex items-center justify-between gap-2">
        <span class="text-muted-foreground text-xs">{{
          $t('pages.workflow.mimic.conditionEditor.advancedLabel')
        }}</span>
        <Button
          size="small"
          :disabled="disabled"
          @click="changeMode('condition-v1')"
        >
          {{ $t('pages.workflow.mimic.conditionEditor.switchVisual') }}
        </Button>
      </div>
      <TextArea
        :value="advancedText"
        :rows="3"
        :placeholder="
          $t('pages.workflow.mimic.conditionEditor.advancedPlaceholder')
        "
        :disabled="disabled"
        :status="error ? 'error' : undefined"
        @update:value="updateAdvanced"
      />
    </div>

    <div class="text-muted-foreground text-xs">
      {{
        $t('pages.workflow.mimic.conditionEditor.preview', { value: summary })
      }}
    </div>
    <div v-if="error" class="text-xs text-red-500">{{ error }}</div>
  </div>
</template>
