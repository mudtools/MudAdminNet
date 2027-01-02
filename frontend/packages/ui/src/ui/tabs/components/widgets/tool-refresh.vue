<script lang="ts" setup>
import { RotateCw } from '@mud/ui/icons';

const emit = defineEmits(['refresh']);

const handleRefresh = () => {
  emit('refresh');
};
</script>

<template>
  <div class="mud-tab-btn flex-center cursor-pointer" @click="handleRefresh">
    <RotateCw class="size-4" />
  </div>
</template>
