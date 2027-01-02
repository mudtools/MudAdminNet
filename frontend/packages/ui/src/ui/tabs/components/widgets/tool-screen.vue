<script lang="ts" setup>
import { Fullscreen, Minimize2 } from '@mud/ui/icons';

const screen = defineModel<boolean>('screen');

function toggleScreen() {
  screen.value = !screen.value;
}
</script>

<template>
  <div class="mud-tab-btn flex-center cursor-pointer" @click="toggleScreen">
    <Minimize2 v-if="screen" class="size-4" />
    <Fullscreen v-else class="size-4" />
  </div>
</template>
