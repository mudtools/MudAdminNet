<script setup lang="ts">
import type {
  FieldReference,
  WorkflowFieldDescriptor,
} from '@mud/workflow/core';

import { computed, ref, watch } from 'vue';

import { Button, Drawer, Select } from 'antdv-next';

defineOptions({ name: 'StaleRefDrawer' });

const props = withDefaults(
  defineProps<{
    candidates?: readonly WorkflowFieldDescriptor[];
    describe?: (reference: FieldReference) => string;
    open?: boolean;
    refs?: readonly FieldReference[];
  }>(),
  {
    candidates: () => [],
    describe: (_reference: FieldReference) => _reference.stepId,
    open: false,
    refs: () => [],
  },
);

const emit = defineEmits<{
  close: [];
  locate: [reference: FieldReference];
  map: [reference: FieldReference, target: string];
  remove: [reference: FieldReference];
  removeAll: [];
}>();

const targets = ref<Record<string, string>>({});
watch(
  () => props.open,
  (open) => {
    if (open) targets.value = {};
  },
);

const total = computed(() => props.refs.length);

const kindLabels: Record<FieldReference['kind'], string> = {
  assignment: 'pages.workflow.mimic.staleRefs.kindAssignment',
  condition: 'pages.workflow.mimic.staleRefs.kindCondition',
  permission: 'pages.workflow.mimic.staleRefs.kindPermission',
};

function identity(reference: FieldReference): string {
  return [
    reference.stepId,
    reference.branchId ?? '',
    reference.kind,
    reference.field,
  ].join('/');
}

function labelOf(reference: FieldReference): string {
  return props.describe?.(reference) || reference.stepId;
}

function optionsOf(reference: FieldReference) {
  return (props.candidates ?? [])
    .filter((item) => item.path !== reference.field)
    .filter((item) =>
      reference.kind === 'condition' ? item.conditionable : item.permissionable,
    )
    .map((item) => ({
      label: `${item.title}（${item.path}）`,
      value: item.path,
    }));
}

function confirmMap(reference: FieldReference) {
  const target = targets.value[identity(reference)];
  if (!target) return;
  emit('map', reference, target);
}
</script>

<template>
  <Drawer
    :open="open"
    placement="right"
    :title="$t('pages.workflow.mimic.staleRefs.title')"
    :width="420"
    @close="emit('close')"
  >
    <div class="flex h-full flex-col gap-3">
      <div class="flex items-center justify-between gap-2">
        <span class="text-muted-foreground text-xs">
          {{ $t('pages.workflow.mimic.staleRefs.summary', { count: total }) }}
        </span>
        <Button
          size="small"
          danger
          ghost
          :disabled="total === 0"
          @click="emit('removeAll')"
        >
          {{ $t('pages.workflow.mimic.staleRefs.removeAll') }}
        </Button>
      </div>

      <div
        v-if="total === 0"
        class="text-muted-foreground py-8 text-center text-sm"
      >
        {{ $t('pages.workflow.mimic.staleRefs.empty') }}
      </div>

      <ul v-else class="flex min-h-0 flex-1 flex-col gap-2 overflow-y-auto">
        <li
          v-for="reference in refs"
          :key="identity(reference)"
          class="border-border flex flex-col gap-2 rounded border p-2"
        >
          <button
            type="button"
            class="flex items-start justify-between gap-2 text-left"
            @click="emit('locate', reference)"
          >
            <span class="min-w-0">
              <span class="block truncate text-xs">{{ reference.field }}</span>
              <span class="text-muted-foreground block text-[11px]">
                {{ labelOf(reference) }}
              </span>
            </span>
            <span class="shrink-0 rounded bg-red-50 px-1 text-[10px]">
              {{ $t(kindLabels[reference.kind]) }}
            </span>
          </button>
          <div class="flex items-center gap-1">
            <Select
              v-model:value="targets[identity(reference)]"
              class="min-w-0 flex-1"
              show-search
              size="small"
              :options="optionsOf(reference)"
              :placeholder="$t('pages.workflow.mimic.staleRefs.mapPlaceholder')"
            />
            <Button
              size="small"
              type="primary"
              :disabled="!targets[identity(reference)]"
              @click="confirmMap(reference)"
            >
              {{ $t('pages.workflow.mimic.staleRefs.map') }}
            </Button>
            <Button size="small" @click="emit('remove', reference)">
              {{ $t('pages.workflow.mimic.staleRefs.remove') }}
            </Button>
          </div>
        </li>
      </ul>
    </div>
  </Drawer>
</template>
