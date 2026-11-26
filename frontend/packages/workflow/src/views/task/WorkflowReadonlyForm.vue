<script setup lang="ts">
import type { WorkflowReadonlyFormProjection } from '../../core/index.js';

import { Descriptions, DescriptionsItem, Empty, Tag } from 'antdv-next';

defineProps<{
  projection: WorkflowReadonlyFormProjection;
}>();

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
    <Descriptions v-else :column="1" size="small">
      <DescriptionsItem
        v-for="field in projection.fields"
        :key="field.key"
        :label="field.label"
      >
        <div class="flex items-start gap-2">
          <Tag v-if="field.mode === 'required'" color="warning">必填</Tag>
          <pre
            v-if="isStructured(field.value)"
            class="m-0 font-sans break-all whitespace-pre-wrap"
            >{{ formatValue(field.value) }}</pre>
          <span v-else class="break-all whitespace-pre-wrap">{{
            formatValue(field.value)
          }}</span>
        </div>
      </DescriptionsItem>
    </Descriptions>
  </div>
</template>
