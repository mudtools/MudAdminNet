<script setup lang="ts">
import { computed } from 'vue';

import { Alert, Modal, Select, Switch, TextArea } from 'antdv-next';

const props = defineProps<{
  error: string;
  expr: string;
  open: boolean;
  options: { label: string; value: string }[];
  strict: boolean;
  target: string;
}>();

const emit = defineEmits<{
  apply: [];
  targetChange: [];
  'update:expr': [string];
  'update:open': [boolean];
  'update:strict': [boolean];
  'update:target': [string];
}>();

const openModel = computed({
  get: () => props.open,
  set: (value: boolean) => emit('update:open', value),
});
</script>

<template>
  <Modal
    v-model:open="openModel"
    :title="$t('pages.workflow.form.formula.tab')"
    width="620px"
    :ok-text="$t('pages.workflow.form.formula.apply')"
    @ok="emit('apply')"
  >
    <div class="flex flex-col gap-3">
      <div>
        <div class="text-muted-foreground mb-1 text-xs">
          {{ $t('pages.workflow.form.formula.target') }}
        </div>
        <Select
          :model-value="target"
          class="w-full"
          show-search
          option-filter-prop="label"
          :options="options"
          @update:model-value="(value: string) => emit('update:target', value)"
          @change="emit('targetChange')"
        />
      </div>
      <div>
        <div class="text-muted-foreground mb-1 text-xs">
          {{ $t('pages.workflow.form.formula.exprHint') }}
        </div>
        <TextArea
          :model-value="expr"
          :rows="4"
          :maxlength="512"
          :placeholder="$t('pages.workflow.form.formula.exprPlaceholder')"
          @update:model-value="(value: string) => emit('update:expr', value)"
        />
      </div>
      <div class="flex items-center gap-2">
        <Switch
          :model-value="strict"
          size="small"
          @update:model-value="(value: boolean) => emit('update:strict', value)"
        />
        <span>{{ $t('pages.workflow.form.formula.strict') }}</span>
      </div>
      <Alert v-if="error" type="error" show-icon :message="error" />
      <div class="text-muted-foreground text-xs">
        {{ $t('pages.workflow.form.formula.hint') }}
      </div>
    </div>
  </Modal>
</template>
