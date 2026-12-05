<script setup lang="ts">
import { PullRefresh } from '@/adapters/mobile-ui';

withDefaults(defineProps<{ disabled?: boolean }>(), {
  disabled: false,
});

defineEmits<{ refresh: [] }>();

const loading = defineModel<boolean>('loading', { required: true });

</script>

<template>
  <PullRefresh
    v-model="loading"
    class="mud-pull-refresh"
    :disabled="disabled"
    @refresh="$emit('refresh')"
  >
    <slot />
  </PullRefresh>
</template>

<style scoped>
.mud-pull-refresh {
  min-height: 100%;
}
</style>
