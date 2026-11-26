<script setup lang="ts">
import { computed } from 'vue';
import { Descriptions, Empty, Tag } from 'antdv-next';
import type { DescriptionsProps } from 'antdv-next';

import type {
  WorkflowReadonlyField,
  WorkflowReadonlyFormProjection,
} from '../../core/index.js';

const props = defineProps<{
  projection: WorkflowReadonlyFormProjection;
}>();

const items = computed<DescriptionsProps['items']>(() =>
  props.projection.fields.map((field) => ({
    key: field.key,
    label: field.label,
    children: (
      <div class="flex items-start gap-2">
        {field.mode === 'required' ? <Tag color="warning">必填</Tag> : null}
        <FieldValue :field="field" />
      </div>
    ),
  })),
);

function FieldValue({ field }: { field: WorkflowReadonlyField }) {
  const structured = isStructured(field.value);
  if (structured) {
    return <pre class="m-0 whitespace-pre-wrap break-all font-sans">{formatValue(field.value)}</pre>;
  }
  return <span class="whitespace-pre-wrap break-all">{formatValue(field.value)}</span>;
}

function isStructured(value: unknown): boolean {
  return Boolean(value && typeof value === 'object');
}

function formatValue(value: unknown): string {
  if (value === null || value === undefined || value === '') return '—';
  if (typeof value === 'boolean') return value ? '是' : '否';
  if (Array.isArray(value)) return value.map(formatValue).join('、');
  if (typeof value === 'object') return JSON.stringify(value, null, 2);
  return String(value);
}
</script>

<template>
  <div>
    <Empty
      v-if="projection.fields.length === 0"
      :description="projection.invalidReason || '暂无可展示的表单数据'"
      :image="Empty.PRESENTED_IMAGE_SIMPLE"
    />
    <Descriptions v-else :column="1" :items="items" size="small" />
  </div>
</template>
