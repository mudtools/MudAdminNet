<script setup lang="ts">
import { Pin, PinOff } from '@mud/ui/icons';

const expandOnHover = defineModel<boolean>('expandOnHover');

function toggleFixed() {
  expandOnHover.value = !expandOnHover.value;
}
</script>

<template>
  <div
    class="sidebar-fixed-button flex-center text-foreground/60 absolute right-3 bottom-2 z-10 h-8 w-8 cursor-pointer rounded-lg p-0 transition-colors"
    @click="toggleFixed"
  >
    <PinOff v-if="!expandOnHover" class="size-3.5" />
    <Pin v-else class="size-3.5" />
  </div>
</template>
