<script setup lang="ts">
import { computed } from 'vue';

import { Modal, TextArea } from 'antdv-next';

const props = defineProps<{
  loading: boolean;
  open: boolean;
  prompt: string;
}>();

const emit = defineEmits<{
  generate: [];
  'update:open': [boolean];
  'update:prompt': [string];
}>();

const openModel = computed({
  get: () => props.open,
  set: (value: boolean) => emit('update:open', value),
});
</script>

<template>
  <Modal
    v-model:open="openModel"
    :title="$t('pages.workflow.form.ai.modalTitle')"
    width="640px"
    :ok-text="$t('pages.common.generate')"
    :confirm-loading="loading"
    @ok="emit('generate')"
  >
    <div class="text-muted-foreground mb-2 text-xs">
      {{ $t('pages.workflow.form.ai.hint') }}
    </div>
    <TextArea
      :model-value="prompt"
      :rows="8"
      :maxlength="2000"
      show-count
      :placeholder="$t('pages.workflow.form.ai.promptPlaceholder')"
      @update:model-value="(value: string) => emit('update:prompt', value)"
    />
  </Modal>
</template>
