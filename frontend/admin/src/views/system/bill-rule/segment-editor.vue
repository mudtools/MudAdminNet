<!--
  编号模板分段编辑器：按 kind 切换字段，上移/下移排序（不引拖拽依赖）。
  分段约束与后端 BillCodeTemplate 一致：日期格式/重置周期/字符集均为白名单。
-->
<script setup lang="ts">
import type { BillCodeSegment } from '@/api/system/bill-rule/model';

import { computed } from 'vue';

import { useI18n } from '@mud/ui/locales';
import { Button, Input, InputNumber, Select } from 'antdv-next';

import manifest from './bill-code-segments.json';

defineOptions({ name: 'BillRuleSegmentEditor' });

const props = withDefaults(
  defineProps<{
    disabled?: boolean;
    modelValue?: BillCodeSegment[];
  }>(),
  { disabled: false, modelValue: () => [] },
);

const emit = defineEmits<{
  'update:modelValue': [segments: BillCodeSegment[]];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

// 分段类型与取值白名单来自共享契约（docs/contracts/bill-code-segments.json），
// 与后端 BillCodeTemplate 由门禁单测锁定相等。
const { enums, kinds, limits } = manifest;

/** 仅 UI 文案；取值一律来自契约 enums */
const labelKeys: Record<string, string> = {
  none: 'pages.system.billRule.segment.resetNone',
  daily: 'pages.system.billRule.segment.resetDaily',
  monthly: 'pages.system.billRule.segment.resetMonthly',
  yearly: 'pages.system.billRule.segment.resetYearly',
  keep: 'pages.system.billRule.segment.caseKeep',
  upper: 'pages.system.billRule.segment.caseUpper',
  lower: 'pages.system.billRule.segment.caseLower',
  numeric: 'pages.system.billRule.segment.charsetNumeric',
  alnum: 'pages.system.billRule.segment.charsetAlnum',
};

const kindKeys: Record<string, string> = {
  literal: 'pages.system.billRule.segment.kindLiteral',
  date: 'pages.system.billRule.segment.kindDate',
  field: 'pages.system.billRule.segment.kindField',
  serial: 'pages.system.billRule.segment.kindSerial',
  random: 'pages.system.billRule.segment.kindRandom',
  uuid: 'pages.system.billRule.segment.kindUuid',
};

function optionsOf(values: string[]) {
  return values.map((value) => ({
    label: labelKeys[value] ? t(labelKeys[value]!) : value,
    value,
  }));
}

const kindOptions = computed(() =>
  kinds.map((kind) => ({
    label: kindKeys[kind.kind] ? t(kindKeys[kind.kind]!) : kind.label,
    value: kind.kind,
  })),
);

const dateFormatOptions = enums.dateFormats.map((value) => ({
  label: value,
  value,
}));

const resetOptions = computed(() => optionsOf(enums.resetPeriods));
const caseOptions = computed(() => optionsOf(enums.cases));
const charsetOptions = computed(() => optionsOf(enums.charsets));

/** 切换类型时给出该类型的合法默认值，其余字段丢弃（后端只认 kind 自身字段） */
function defaultsOf(kind: string): BillCodeSegment {
  switch (kind) {
    case 'date': {
      return { kind, format: enums.dateFormats[2] ?? 'yyyyMMdd' };
    }
    case 'field': {
      return {
        kind,
        variable: '',
        maxLength: limits.defaultFieldLength,
        case: 'keep',
      };
    }
    case 'random': {
      return {
        kind,
        length: 6,
        charset: enums.charsets[1] ?? 'alnum',
      };
    }
    case 'serial': {
      return {
        kind,
        width: 4,
        start: 1,
        step: 1,
        reset: enums.resetPeriods[0] ?? 'none',
      };
    }
    case 'uuid': {
      return { kind };
    }
    default: {
      return { kind: 'literal', value: '' };
    }
  }
}

function replaceAt(index: number, segment: BillCodeSegment) {
  emit(
    'update:modelValue',
    props.modelValue.map((item, i) => (i === index ? segment : item)),
  );
}

function patchAt(index: number, patch: Partial<BillCodeSegment>) {
  replaceAt(index, { ...props.modelValue[index]!, ...patch });
}

function changeKind(index: number, kind: string) {
  replaceAt(index, defaultsOf(kind));
}

function addSegment() {
  if (props.modelValue.length >= limits.maxSegments) {
    window.message.warning(
      t('pages.system.billRule.segment.maxSegments', {
        count: limits.maxSegments,
      }),
    );
    return;
  }
  emit('update:modelValue', [...props.modelValue, defaultsOf('literal')]);
}

function removeAt(index: number) {
  emit(
    'update:modelValue',
    props.modelValue.filter((_item, i) => i !== index),
  );
}

function move(index: number, delta: number) {
  const target = index + delta;
  if (target < 0 || target >= props.modelValue.length) {
    return;
  }
  const next = [...props.modelValue];
  [next[index], next[target]] = [next[target]!, next[index]!];
  emit('update:modelValue', next);
}
</script>

<template>
  <div class="flex flex-col gap-2">
    <div
      v-for="(segment, index) in modelValue"
      :key="index"
      class="border-border flex flex-col gap-2 rounded-md border p-2"
    >
      <div class="flex items-center gap-2">
        <span
          class="text-muted-foreground min-w-14 shrink-0 text-xs whitespace-nowrap"
        >
          {{ $t('pages.system.billRule.segment.index', { index: index + 1 }) }}
        </span>
        <Select
          :value="segment.kind"
          :disabled="disabled"
          :options="kindOptions"
          class="min-w-0 flex-1"
          @update:value="(value: any) => changeKind(index, value)"
        />
        <Button
          class="shrink-0"
          size="small"
          type="text"
          :disabled="disabled || index === 0"
          @click="move(index, -1)"
        >
          {{ $t('pages.system.billRule.segment.moveUp') }}
        </Button>
        <Button
          class="shrink-0"
          size="small"
          type="text"
          :disabled="disabled || index === modelValue.length - 1"
          @click="move(index, 1)"
        >
          {{ $t('pages.system.billRule.segment.moveDown') }}
        </Button>
        <Button
          class="shrink-0"
          size="small"
          type="text"
          danger
          :disabled="disabled"
          @click="removeAt(index)"
        >
          {{ $t('pages.common.delete') }}
        </Button>
      </div>

      <div v-if="segment.kind === 'literal'" class="flex items-center gap-2">
        <span class="text-muted-foreground w-20 text-xs">
          {{ $t('pages.system.billRule.segment.literalValue') }}
        </span>
        <Input
          :value="segment.value"
          :disabled="disabled"
          :placeholder="$t('pages.system.billRule.segment.literalPlaceholder')"
          @update:value="(value: string) => patchAt(index, { value })"
        />
      </div>

      <div v-else-if="segment.kind === 'date'" class="flex items-center gap-2">
        <span class="text-muted-foreground w-20 text-xs">
          {{ $t('pages.system.billRule.segment.dateFormat') }}
        </span>
        <Select
          :value="segment.format"
          :disabled="disabled"
          :options="dateFormatOptions"
          class="w-48"
          @update:value="(value: any) => patchAt(index, { format: value })"
        />
      </div>

      <div
        v-else-if="segment.kind === 'field'"
        class="flex flex-wrap items-center gap-2"
      >
        <span class="text-muted-foreground w-20 text-xs">
          {{ $t('pages.system.billRule.segment.fieldVariable') }}
        </span>
        <Input
          :value="segment.variable"
          :disabled="disabled"
          class="w-48"
          :placeholder="
            $t('pages.system.billRule.segment.fieldVariablePlaceholder')
          "
          @update:value="(value: string) => patchAt(index, { variable: value })"
        />
        <span class="text-muted-foreground text-xs">
          {{ $t('pages.system.billRule.segment.maxLength') }}
        </span>
        <InputNumber
          :value="segment.maxLength"
          :disabled="disabled"
          :min="1"
          :max="limits.maxFieldLength"
          :precision="0"
          class="w-24"
          @update:value="(value: any) => patchAt(index, { maxLength: value })"
        />
        <Select
          :value="segment.case"
          :disabled="disabled"
          :options="caseOptions"
          class="w-28"
          @update:value="(value: any) => patchAt(index, { case: value })"
        />
      </div>

      <div
        v-else-if="segment.kind === 'serial'"
        class="flex flex-wrap items-center gap-2"
      >
        <span class="text-muted-foreground w-20 text-xs">
          {{ $t('pages.system.billRule.segment.serialWidth') }}
        </span>
        <InputNumber
          :value="segment.width"
          :disabled="disabled"
          :min="1"
          :max="limits.maxSerialWidth"
          :precision="0"
          class="w-24"
          @update:value="(value: any) => patchAt(index, { width: value })"
        />
        <span class="text-muted-foreground text-xs">
          {{ $t('pages.system.billRule.segment.serialStart') }}
        </span>
        <InputNumber
          :value="segment.start"
          :disabled="disabled"
          :min="1"
          :precision="0"
          class="w-24"
          @update:value="(value: any) => patchAt(index, { start: value })"
        />
        <span class="text-muted-foreground text-xs">
          {{ $t('pages.system.billRule.segment.serialStep') }}
        </span>
        <InputNumber
          :value="segment.step"
          :disabled="disabled"
          :min="1"
          :precision="0"
          class="w-20"
          @update:value="(value: any) => patchAt(index, { step: value })"
        />
        <Select
          :value="segment.reset"
          :disabled="disabled"
          :options="resetOptions"
          class="w-28"
          @update:value="(value: any) => patchAt(index, { reset: value })"
        />
      </div>

      <div
        v-else-if="segment.kind === 'random'"
        class="flex flex-wrap items-center gap-2"
      >
        <span class="text-muted-foreground w-20 text-xs">
          {{ $t('pages.system.billRule.segment.randomLength') }}
        </span>
        <InputNumber
          :value="segment.length"
          :disabled="disabled"
          :min="limits.minRandomLength"
          :max="limits.maxRandomLength"
          :precision="0"
          class="w-24"
          @update:value="(value: any) => patchAt(index, { length: value })"
        />
        <Select
          :value="segment.charset"
          :disabled="disabled"
          :options="charsetOptions"
          class="w-32"
          @update:value="(value: any) => patchAt(index, { charset: value })"
        />
      </div>

      <div v-else class="text-muted-foreground text-xs">
        {{ $t('pages.system.billRule.segment.uuidHint') }}
      </div>
    </div>

    <Button size="small" type="dashed" :disabled="disabled" @click="addSegment">
      {{ $t('pages.system.billRule.segment.add') }}
    </Button>
  </div>
</template>
