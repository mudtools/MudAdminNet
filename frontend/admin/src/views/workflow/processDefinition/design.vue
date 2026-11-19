<script setup lang="ts">
import { useRoute, useRouter } from 'vue-router';

import { useTabs } from '@/hooks';

import FlowDesigner from '../components/designer/flow-designer.vue';

defineOptions({ name: 'WorkflowProcessDefinitionDesign' });

const route = useRoute();
const router = useRouter();
const { closeCurrentTab } = useTabs();

const definitionId = (route.query.definitionId as string) || null;

/** 保存成功/关闭：关当前页签并回流程定义列表（替代原 iframe 的关闭回传消息） */
function handleClose() {
  closeCurrentTab();
  router.push('/workflow/processDefinition');
}
</script>

<template>
  <div class="h-full">
    <FlowDesigner :definition-id="definitionId" @close="handleClose" />
  </div>
</template>
