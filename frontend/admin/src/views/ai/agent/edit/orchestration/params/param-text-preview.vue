<script lang="ts" setup>
import { computed } from 'vue';
import { useI18n } from 'vue-i18n';

import { EditOutlined } from '@antdv-next/icons';

defineOptions({ name: 'ParamTextPreview' });

const props = withDefaults(
  defineProps<{
    monospace?: boolean;
    value?: string;
  }>(),
  { value: '', monospace: false },
);

const emit = defineEmits<{ expand: [] }>();

const { t } = useI18n();

const display = computed(() => props.value.trim());
</script>

<template>
  <div class="border-border rounded-md border">
    <div
      class="text-muted-foreground overflow-hidden px-2.5 py-2 text-[11px] leading-4"
      :class="[
        monospace ? 'font-mono' : '',
        display ? 'whitespace-pre-wrap break-all line-clamp-3' : '',
      ]"
    >
      {{ display || t('pages.ai.agent.paramEditorEmptyPreview') }}
    </div>
    <div
      class="border-border flex items-center justify-end border-t px-1.5 py-1"
    >
      <a-button size="small" type="link" @click="emit('expand')">
        <template #icon>
          <EditOutlined class="text-[10px]" />
        </template>
        {{ t('pages.ai.agent.paramExpandEditor') }}
      </a-button>
    </div>
  </div>
</template>
