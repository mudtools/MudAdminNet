<script setup lang="ts">
import { computed } from 'vue';

import {
  Alert,
  Button,
  Input,
  Modal,
  Select,
  Space,
  TextArea,
} from 'antdv-next';

type ValueType = 'boolean' | 'json' | 'number' | 'string';

const props = defineProps<{
  condition: string;
  conditionOptions: { label: string; value: string }[];
  entries: any[];
  entriesText: (entry: any) => string;
  error: string;
  method: string;
  methodOptions: { label: string; value: string }[];
  needsValue: boolean;
  open: boolean;
  sourceKey: string;
  sourceOptions: { label: string; value: string }[];
  target: string;
  targetOptions: { label: string; value: string }[];
  value: string;
  valueType: ValueType;
  valueTypeOptions: { label: string; value: ValueType }[];
}>();

const emit = defineEmits<{
  apply: [];
  conditionChange: [];
  edit: [index: number];
  remove: [index: number];
  reset: [];
  'update:condition': [string];
  'update:method': [string];
  'update:open': [boolean];
  'update:sourceKey': [string];
  'update:target': [string];
  'update:value': [string];
  'update:valueType': [ValueType];
}>();

const openModel = computed({
  get: () => props.open,
  set: (value: boolean) => emit('update:open', value),
});
</script>

<template>
  <Modal
    v-model:open="openModel"
    :title="$t('pages.workflow.form.control.tab')"
    width="760px"
    :ok-text="$t('pages.workflow.form.control.apply')"
    @ok="emit('apply')"
  >
    <div class="flex flex-col gap-3">
      <div class="text-muted-foreground text-xs">
        {{ $t('pages.workflow.form.control.hint') }}
      </div>
      <div>
        <div class="mb-1 text-sm font-medium">
          {{ $t('pages.workflow.form.control.sourceField') }}
        </div>
        <Select
          :model-value="sourceKey"
          class="w-full"
          show-search
          option-filter-prop="label"
          :options="sourceOptions"
          @update:model-value="
            (value: string) => emit('update:sourceKey', value)
          "
          @change="emit('reset')"
        />
      </div>
      <div>
        <div class="mb-1 flex items-center justify-between">
          <span class="text-sm font-medium">
            {{ $t('pages.workflow.form.control.existing') }}
          </span>
          <Button size="small" @click="emit('reset')">
            {{ $t('pages.workflow.form.control.add') }}
          </Button>
        </div>
        <div
          v-if="entries.length === 0"
          class="text-muted-foreground rounded border border-dashed p-3 text-sm"
        >
          {{ $t('pages.workflow.form.control.empty') }}
        </div>
        <div
          v-for="(entry, index) in entries"
          :key="index"
          class="flex items-center justify-between gap-2 rounded border p-2"
        >
          <span class="min-w-0 flex-1 truncate text-sm">
            {{ entriesText(entry) }}
          </span>
          <Space>
            <Button size="small" @click="emit('edit', index)">
              {{ $t('pages.common.edit') }}
            </Button>
            <Button size="small" danger @click="emit('remove', index)">
              {{ $t('pages.common.delete') }}
            </Button>
          </Space>
        </div>
      </div>
      <div class="grid grid-cols-2 gap-3">
        <div>
          <div class="mb-1 text-sm font-medium">
            {{ $t('pages.workflow.form.control.targetField') }}
          </div>
          <Select
            :model-value="target"
            class="w-full"
            show-search
            option-filter-prop="label"
            :options="targetOptions"
            :placeholder="$t('pages.workflow.form.control.targetPlaceholder')"
            @update:model-value="
              (value: string) => emit('update:target', value)
            "
          />
        </div>
        <div>
          <div class="mb-1 text-sm font-medium">
            {{ $t('pages.workflow.form.control.method') }}
          </div>
          <Select
            :model-value="method"
            class="w-full"
            :options="methodOptions"
            @update:model-value="
              (value: string) => emit('update:method', value)
            "
          />
        </div>
        <div>
          <div class="mb-1 text-sm font-medium">
            {{ $t('pages.workflow.form.control.condition') }}
          </div>
          <Select
            :model-value="condition"
            class="w-full"
            :options="conditionOptions"
            @update:model-value="
              (value: string) => emit('update:condition', value)
            "
            @change="emit('conditionChange')"
          />
        </div>
        <div v-if="needsValue">
          <div class="mb-1 text-sm font-medium">
            {{ $t('pages.workflow.form.control.valueType') }}
          </div>
          <Select
            :model-value="valueType"
            class="w-full"
            :disabled="['in', 'notIn'].includes(condition)"
            :options="valueTypeOptions"
            @update:model-value="
              (value: ValueType) => emit('update:valueType', value)
            "
          />
        </div>
      </div>
      <div v-if="needsValue">
        <div class="mb-1 text-sm font-medium">
          {{ $t('pages.workflow.form.control.value') }}
        </div>
        <Input
          v-if="valueType !== 'json'"
          :model-value="value"
          :placeholder="
            valueType === 'boolean'
              ? $t('pages.workflow.form.control.booleanPlaceholder')
              : $t('pages.workflow.form.control.valuePlaceholder')
          "
          @update:model-value="(input: string) => emit('update:value', input)"
        />
        <TextArea
          v-else
          :model-value="value"
          :rows="3"
          :placeholder="$t('pages.workflow.form.control.jsonPlaceholder')"
          @update:model-value="(input: string) => emit('update:value', input)"
        />
      </div>
      <Alert v-if="error" type="error" show-icon :message="error" />
    </div>
  </Modal>
</template>
