<script setup lang="ts">
import { ref } from 'vue';

import { Button, Modal, Tag } from 'antdv-next';

defineOptions({ name: 'DesignerCapabilityDialog' });

const open = ref(false);

/**
 * 能力边界清单。
 *
 * 文案与 `WorkflowMessages` / `FlowDefinitionRules` 的保存期拒绝文案一一对应，
 * 让用户在设计阶段就能预期"保存会报什么"，而不是设计时不拦、保存才报。
 */
const items = [
  {
    kind: 'unsupported',
    kindKey: 'pages.workflow.designer.capability.kind.unsupported',
    titleKey: 'pages.workflow.designer.capability.item.subProcess.title',
    descKey: 'pages.workflow.designer.capability.item.subProcess.desc',
  },
  {
    kind: 'supported',
    kindKey: 'pages.workflow.designer.capability.kind.supported',
    titleKey: 'pages.workflow.designer.capability.item.parallelGateway.title',
    descKey: 'pages.workflow.designer.capability.item.parallelGateway.desc',
  },
  {
    kind: 'supported',
    kindKey: 'pages.workflow.designer.capability.kind.supported',
    titleKey: 'pages.workflow.designer.capability.item.sequentialSign.title',
    descKey: 'pages.workflow.designer.capability.item.sequentialSign.desc',
  },
  {
    kind: 'readonly',
    kindKey: 'pages.workflow.designer.capability.kind.readonly',
    titleKey: 'pages.workflow.designer.capability.item.eventNode.title',
    descKey: 'pages.workflow.designer.capability.item.eventNode.desc',
  },
  {
    kind: 'supported',
    kindKey: 'pages.workflow.designer.capability.kind.supported',
    titleKey: 'pages.workflow.designer.capability.item.onlineForm.title',
    descKey: 'pages.workflow.designer.capability.item.onlineForm.desc',
  },
  {
    kind: 'supported',
    kindKey: 'pages.workflow.designer.capability.kind.supported',
    titleKey: 'pages.workflow.designer.capability.item.copyNode.title',
    descKey: 'pages.workflow.designer.capability.item.copyNode.desc',
  },
  {
    kind: 'supported',
    kindKey: 'pages.workflow.designer.capability.kind.supported',
    titleKey: 'pages.workflow.designer.capability.item.automationNode.title',
    descKey: 'pages.workflow.designer.capability.item.automationNode.desc',
  },
  {
    kind: 'supported',
    kindKey: 'pages.workflow.designer.capability.kind.supported',
    titleKey: 'pages.workflow.designer.capability.item.simulate.title',
    descKey: 'pages.workflow.designer.capability.item.simulate.desc',
  },
  {
    kind: 'supported',
    kindKey: 'pages.workflow.designer.capability.kind.supported',
    titleKey: 'pages.workflow.designer.capability.item.fieldPermission.title',
    descKey: 'pages.workflow.designer.capability.item.fieldPermission.desc',
  },
  {
    kind: 'supported',
    kindKey: 'pages.workflow.designer.capability.kind.supported',
    titleKey: 'pages.workflow.designer.capability.item.versionDiff.title',
    descKey: 'pages.workflow.designer.capability.item.versionDiff.desc',
  },
  {
    kind: 'limit',
    kindKey: 'pages.workflow.designer.capability.kind.limit',
    titleKey: 'pages.workflow.designer.capability.item.singleStartEnd.title',
    descKey: 'pages.workflow.designer.capability.item.singleStartEnd.desc',
  },
  {
    kind: 'limit',
    kindKey: 'pages.workflow.designer.capability.kind.limit',
    titleKey: 'pages.workflow.designer.capability.item.rejectPrev.title',
    descKey: 'pages.workflow.designer.capability.item.rejectPrev.desc',
  },
  {
    kind: 'note',
    kindKey: 'pages.workflow.designer.capability.kind.note',
    titleKey: 'pages.workflow.designer.capability.item.nodeCodeEvent.title',
    descKey: 'pages.workflow.designer.capability.item.nodeCodeEvent.desc',
  },
  {
    kind: 'note',
    kindKey: 'pages.workflow.designer.capability.kind.note',
    titleKey:
      'pages.workflow.designer.capability.item.publishedImmutable.title',
    descKey: 'pages.workflow.designer.capability.item.publishedImmutable.desc',
  },
  {
    kind: 'note',
    kindKey: 'pages.workflow.designer.capability.kind.note',
    titleKey: 'pages.workflow.designer.capability.item.nodeCodeUnique.title',
    descKey: 'pages.workflow.designer.capability.item.nodeCodeUnique.desc',
  },
];

const KIND_COLOR: Record<string, string> = {
  unsupported: 'error',
  rejected: 'warning',
  readonly: 'blue',
  supported: 'green',
  planned: 'default',
  limit: 'orange',
  note: 'default',
};
</script>

<template>
  <div class="inline-flex">
    <!-- 单根节点：views 下的模板由路由 <transition> 包裹，多根会触发 build/vite/plugins/check-transition 报错 -->
    <Button size="small" type="text" @click="open = true">
      {{ $t('pages.workflow.designer.capability.trigger') }}
    </Button>
    <Modal
      v-model:open="open"
      :footer="null"
      :title="$t('pages.workflow.designer.capability.title')"
      width="760px"
    >
      <div class="flex max-h-[60vh] flex-col gap-3 overflow-auto py-1">
        <div
          v-for="(item, index) in items"
          :key="item.titleKey"
          class="border-border rounded-md border border-solid px-3 py-2"
        >
          <div class="flex items-center gap-2">
            <span class="text-sm font-medium"
              >{{ index + 1 }}. {{ $t(item.titleKey) }}</span
            >
            <Tag :color="KIND_COLOR[item.kind] ?? 'default'">{{
              $t(item.kindKey)
            }}</Tag>
          </div>
          <div class="text-muted-foreground mt-1 text-xs leading-relaxed">
            {{ $t(item.descKey) }}
          </div>
        </div>
      </div>
    </Modal>
  </div>
</template>
