<!--
  业务表单发起抽屉：复用共享业务表单视图（如请假发起），与在线表单统一为右侧抽屉模式。
  - 仅承载已登记路由的业务表单；未登记由发起中心回退到路由跳转
-->
<script setup lang="ts">
import type { StartableDefinition } from '../../../core/index.js';

import { computed } from 'vue';

import { Alert, Drawer } from 'antdv-next';

import { resolveBusinessStartForm } from '../business-start-forms.js';

const props = defineProps<{
  definition?: null | StartableDefinition;
  open: boolean;
}>();

const emit = defineEmits<{ close: []; started: [] }>();

const businessComponent = computed(() =>
  props.definition
    ? resolveBusinessStartForm(props.definition.formPath)
    : undefined,
);
const definitionId = computed(() =>
  props.definition ? String(props.definition.definitionId) : undefined,
);
</script>

<template>
  <Drawer
    :open="open"
    :title="definition?.flowName || '发起流程'"
    :width="640"
    destroy-on-close
    placement="right"
    @close="emit('close')"
  >
    <component
      :is="businessComponent"
      v-if="businessComponent"
      :key="definitionId"
      :definition-id="definitionId"
      :show-heading="false"
      :title="definition?.flowName || undefined"
      @started="emit('started')"
    />
    <Alert
      v-else
      message="该业务表单暂不支持在发起中心内填写，请从业务页面发起。"
      show-icon
      type="info"
    />
  </Drawer>
</template>
