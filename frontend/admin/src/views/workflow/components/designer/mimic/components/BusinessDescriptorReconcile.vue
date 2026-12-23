<script setup lang="ts">
import type { FlowDocument } from '@mud/workflow/core';

import { computed } from 'vue';

import { diffBusinessDescriptor } from '@mud/workflow/core';
import { Tag } from 'antdv-next';

import { businessFormDescriptor } from '../composables/use-flow-persistence';

defineOptions({ name: 'BusinessDescriptorReconcile' });

const props = defineProps<{
  document?: FlowDocument | null;
}>();

/** 清单未登记或无字段声明时不产出结论，避免把「不对账」误报成漂移。 */
const diff = computed(() => {
  const binding = props.document?.formBinding;
  return diffBusinessDescriptor(
    binding?.kind === 'BUSINESS' ? binding.route.trim() : undefined,
    props.document ? businessFormDescriptor(props.document) : undefined,
  );
});

const kindLabels: Record<string, string> = {
  'descriptor-only': 'pages.workflow.mimic.flowProperties.reconcileKindAdded',
  'page-only': 'pages.workflow.mimic.flowProperties.reconcileKindMissing',
  'type-mismatch':
    'pages.workflow.mimic.flowProperties.reconcileKindTypeMismatch',
};
</script>

<template>
  <div v-if="diff.comparable" class="flex flex-col gap-1">
    <Tag v-if="diff.drifts.length === 0" color="green">
      {{ $t('pages.workflow.mimic.flowProperties.reconcileOk') }}
    </Tag>
    <template v-else>
      <span class="text-xs text-red-500">
        {{
          $t('pages.workflow.mimic.flowProperties.reconcileDriftTitle', {
            count: diff.drifts.length,
          })
        }}
      </span>
      <ul class="flex flex-col gap-0.5">
        <li
          v-for="item in diff.drifts"
          :key="`${item.kind}-${item.field}`"
          class="text-muted-foreground text-[11px]"
        >
          {{ item.field }} ·
          {{
            $t(
              kindLabels[item.kind] ??
                'pages.workflow.mimic.flowProperties.reconcileKindTypeMismatch',
            )
          }}
        </li>
      </ul>
      <span class="text-muted-foreground text-[11px]">
        {{ $t('pages.workflow.mimic.flowProperties.reconcileHint') }}
      </span>
    </template>
  </div>
</template>
