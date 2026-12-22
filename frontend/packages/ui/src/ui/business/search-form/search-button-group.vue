<script setup lang="ts">
import { ChevronDown } from '@mud/ui/icons';
import { useI18n } from '@mud/ui/locales';

withDefaults(
  defineProps<{
    activeCount?: number;
    collapsible?: boolean;
    panelId?: string;
  }>(),
  {
    activeCount: 0,
    collapsible: false,
  },
);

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
      data-search-toggle
      type="link"
      @click="collapsed = !collapsed"
    >
      {{ collapsed ? $t('pages.common.expand') : $t('pages.common.collapse') }}
      <span
        v-if="collapsed && activeCount > 0"
        class="bg-primary text-primary-foreground ml-1 inline-flex h-4 min-w-4 items-center justify-center rounded-full px-1 text-[10px] leading-none"
      >
        {{ activeCount }}
      </span>
      <ChevronDown
        class="size-4 transition-transform"
        :class="{ 'rotate-180': !collapsed }"
      />
    </a-button>
  </div>
</template>
