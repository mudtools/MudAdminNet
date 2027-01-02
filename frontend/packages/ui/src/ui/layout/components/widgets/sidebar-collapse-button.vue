<script setup lang="ts">
import { ChevronsLeft, ChevronsRight } from '@mud/ui/icons';

const collapsed = defineModel<boolean>('collapsed');

function handleCollapsed() {
  collapsed.value = !collapsed.value;
}
</script>

<template>
  <div
    class="sidebar-collapse-button flex-center text-foreground/60 absolute bottom-2 left-3 z-10 h-8 w-8 cursor-pointer rounded-lg p-0 transition-colors"
    @click.stop="handleCollapsed"
  >
    <ChevronsRight v-if="collapsed" class="size-4" />
    <ChevronsLeft v-else class="size-4" />
  </div>
</template>
