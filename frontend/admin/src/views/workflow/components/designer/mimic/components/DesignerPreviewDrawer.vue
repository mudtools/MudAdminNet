<script setup lang="ts">
import type { ApprovalStep, FlowDocument } from '@mud/workflow/core';

import { FlowPreviewList, PreviewDetail } from '@mud/workflow/views';
import { Drawer } from 'antdv-next';

defineOptions({ name: 'DesignerPreviewDrawer' });

withDefaults(
  defineProps<{
    detailStep?: ApprovalStep | null;
    document?: FlowDocument | null;
    nameMap?: Record<string, string>;
    open?: boolean;
    selectedId?: null | string;
    statusText?: string;
  }>(),
  {
    detailStep: null,
    document: null,
    nameMap: () => ({}),
    open: false,
    selectedId: null,
    statusText: '',
  },
);

const emit = defineEmits<{
  select: [step: ApprovalStep];
  'update:open': [value: boolean];
}>();
</script>

<template>
  <Drawer
    :open="open"
    placement="right"
    width="100%"
    :title="$t('pages.workflow.mimic.designer.flowPreview')"
    @close="emit('update:open', false)"
  >
    <div class="flex h-full min-h-0 flex-col">
      <div class="flex min-h-0 flex-1 gap-3">
        <div class="min-w-0 flex-1 overflow-y-auto">
          <FlowPreviewList
            v-if="document"
            fill
            selectable
            :document="document"
            :selected-id="selectedId"
            :status-text="statusText"
            @select="emit('select', $event)"
          />
        </div>
        <PreviewDetail
          v-if="document"
          class="border-border w-[320px] shrink-0 rounded-md border"
          :document="document"
          :name-map="nameMap"
          :step="detailStep"
        />
      </div>
    </div>
  </Drawer>
</template>
