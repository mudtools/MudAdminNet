<script setup lang="ts">
import type { DefJson } from '@/api/workflow/designer/model';

import { nextTick, onMounted, onUnmounted, ref, watch } from 'vue';

import { usePreferences } from '@/core/preferences';

import { setCanvasDark } from './core/canvas-theme';
import { json2LogicFlowJson } from './core/tool';
import { useLogicFlowCanvas } from './core/use-logic-flow-canvas';

defineOptions({ name: 'DefinitionPreview' });

const props = defineProps<{ def: DefJson }>();

const { isDark } = usePreferences();
watch(isDark, (value) => setCanvasDark(value), { immediate: true });

const containerRef = ref<HTMLElement>();
const disabled = ref(true);
const logicJson = ref<Record<string, any>>(
  json2LogicFlowJson(props.def) as Record<string, any>,
);

const { lf, initLogicFlow } = useLogicFlowCanvas({
  props: { showGrid: false },
  containerRef,
  logicJson,
  disabled,
  getBaseInfo: () => {},
  bindEvents: () => {},
  onReady: () => {},
});

onMounted(() => {
  nextTick(() => initLogicFlow());
});

onUnmounted(() => {
  lf.value?.destroy?.();
});
</script>

<template>
  <div ref="containerRef" class="h-full min-h-[480px] w-full"></div>
</template>
