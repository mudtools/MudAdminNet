<script lang="ts" setup>
import type { DropdownMenuProps } from '@mud/ui/adapter';

import { VbenDropdownMenu } from '@mud/ui/adapter';
import { LayoutGrid } from '@mud/ui/icons';

defineProps<DropdownMenuProps>();
</script>

<template>
  <VbenDropdownMenu :menus="menus" :modal="false">
    <div
      class="flex-center border-border text-muted-foreground hover:bg-muted hover:text-foreground h-full cursor-pointer border-l px-2 text-lg font-semibold"
    >
      <LayoutGrid class="size-4" />
    </div>
  </VbenDropdownMenu>
</template>
