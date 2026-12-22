<script setup lang="ts">
import { ChevronDown } from '@mud/ui/icons';
import { useI18n } from '@mud/ui/locales';

withDefaults(defineProps<{ collapsible?: boolean; panelId?: string }>(), {
  collapsible: false,
});

const emit = defineEmits<{
  reset: [];
  submit: [];
}>();

const { t: $t } = useI18n();
const collapsed = defineModel<boolean>('collapsed', { default: false });
</script>

<template>
  <div class="flex flex-wrap items-center justify-end gap-3">
    <a-button type="primary" @click="emit('submit')">
      {{ $t('common.query') }}
    </a-button>

    <a-button @click="emit('reset')">
      {{ $t('common.reset') }}
    </a-button>

    <a-button
      v-if="collapsible"
      :aria-controls="panelId"
      :aria-expanded="!collapsed"
      type="link"
      @click="collapsed = !collapsed"
    >
      {{ collapsed ? $t('pages.common.expand') : $t('pages.common.collapse') }}
      <ChevronDown
        class="size-4 transition-transform"
        :class="{ 'rotate-180': !collapsed }"
      />
    </a-button>
  </div>
</template>
