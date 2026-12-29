<script lang="ts" setup>
import type { WorkflowParamMeta } from '../../../composables/workflow-param-schema';

import { computed, ref } from 'vue';

import ParamLargeEditorDrawer from './param-large-editor-drawer.vue';
import ParamTextPreview from './param-text-preview.vue';

defineOptions({ name: 'ParamJsonText' });

const props = defineProps<{
  meta: WorkflowParamMeta;
  params: Record<string, unknown>;
}>();

const emit = defineEmits<{
  'update:modelValue': [value: unknown];
}>();

const drawerOpen = ref(false);

const current = computed(() => {
  const raw = props.params[props.meta.key];
  return typeof raw === 'string' ? raw : '';
});

const label = computed(() => props.meta.title || props.meta.key);
</script>

<template>
  <div>
    <ParamTextPreview
      monospace
      :value="current"
      @expand="drawerOpen = true"
    />
    <ParamLargeEditorDrawer
      v-model:open="drawerOpen"
      :title="label"
      json
      :value="current"
      @update:value="emit('update:modelValue', $event)"
    />
  </div>
</template>
