<script lang="ts" setup>
import type { DropdownMenuProps } from '@mud/ui/adapter';

import { VbenDropdownMenu } from '@mud/ui/adapter';
import { More } from '@mud/ui/icons';

defineProps<DropdownMenuProps>();
</script>

<template>
  <VbenDropdownMenu :menus="menus" :modal="false">
    <div class="mud-tab-btn flex-center cursor-pointer">
      <More class="size-4" />
    </div>
  </VbenDropdownMenu>
</template>
