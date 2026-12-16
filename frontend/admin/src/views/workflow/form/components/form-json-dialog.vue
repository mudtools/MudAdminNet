<script setup lang="ts">
import { computed } from 'vue';

import { Modal } from 'antdv-next';
import JsonEditorVue from 'json-editor-vue';

const props = defineProps<{
  mode: any;
  open: boolean;
  text: string;
}>();

const emit = defineEmits<{
  apply: [];
  'update:open': [boolean];
  'update:text': [string];
}>();

const openModel = computed({
  get: () => props.open,
  set: (value: boolean) => emit('update:open', value),
});
</script>

<template>
  <Modal
    v-model:open="openModel"
    :title="$t('pages.workflow.form.json.modalTitle')"
    width="820px"
    :ok-text="$t('pages.workflow.form.json.apply')"
    @ok="emit('apply')"
  >
    <div class="h-[520px] w-full">
      <JsonEditorVue
        :model-value="text"
        class="h-full"
        :mode="mode"
        :main-menu-bar="false"
        :status-bar="false"
        @update:model-value="(value: string) => emit('update:text', value)"
      />
    </div>
  </Modal>
</template>
