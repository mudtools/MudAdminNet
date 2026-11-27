<script lang="ts" setup>
import { usePreferences } from '@mud/core/preferences';

import ThemeButton from './theme-button.vue';

defineOptions({
  name: 'ThemeToggle',
});

withDefaults(defineProps<{ shouldOnHover?: boolean }>(), {
  shouldOnHover: false,
});

const { isDark, updatePreferences } = usePreferences();

function handleChange(isDark: boolean | undefined) {
  updatePreferences({
    theme: { mode: isDark ? 'dark' : 'light' },
  });
}
</script>

<template>
  <div>
    <ThemeButton
      :model-value="isDark"
      type="icon"
      @update:model-value="handleChange"
    />
  </div>
</template>
