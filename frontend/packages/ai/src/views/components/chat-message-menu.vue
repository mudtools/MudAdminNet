<script setup lang="ts">
import type { ChatMenuEntry } from './chat-message-menu';

import {
  CopyOutlined,
  InfoCircleOutlined,
  ReloadOutlined,
  SaveOutlined,
} from '@antdv-next/icons';

import { CHAT_MENU_LABELS } from './chat-message-menu';

/** 更多菜单（FR-4）：只渲染条目，选择后交给父级执行动作并关闭面板 */
defineProps<{ entries: ChatMenuEntry[] }>();

const emit = defineEmits<{ select: [entry: ChatMenuEntry] }>();
</script>

<template>
  <div
    class="ant bg-card text-card-foreground border-border fixed top-0 left-0 w-44 overflow-hidden rounded-lg border py-1 shadow-md"
    role="menu"
    aria-label="更多操作"
  >
    <template v-for="entry of entries" :key="entry">
      <div v-if="entry === 'detail'" class="border-border my-1 border-t"></div>
      <button
        class="text-foreground hover:bg-accent flex w-full items-center gap-2 px-3 py-1.5 text-left text-xs"
        type="button"
        role="menuitem"
        @click="emit('select', entry)"
      >
        <CopyOutlined v-if="entry === 'copy-citation'" />
        <SaveOutlined v-else-if="entry === 'save-document'" />
        <ReloadOutlined v-else-if="entry === 'regenerate'" />
        <InfoCircleOutlined v-else />
        {{ CHAT_MENU_LABELS[entry] }}
      </button>
    </template>
  </div>
</template>
