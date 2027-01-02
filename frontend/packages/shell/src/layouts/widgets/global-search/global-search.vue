<script setup lang="ts">
import type { MenuRecordRaw } from '@mud/stores';

import { nextTick, onMounted, onUnmounted, ref, watch } from 'vue';

import { isWindowsOs } from '@mud/foundation';
import { ArrowDown, ArrowUp, CornerDownLeft, Search } from '@mud/ui/icons';
import { useI18n } from '@mud/ui/locales';
import { useVbenModal } from '@mud/ui/popup';
import { useMagicKeys, whenever } from '@vueuse/core';

import SearchPanel from './search-panel.vue';

defineOptions({
  name: 'GlobalSearch',
});

const props = withDefaults(
  defineProps<{ enableShortcutKey?: boolean; menus?: MenuRecordRaw[] }>(),
  {
    enableShortcutKey: true,
    menus: () => [],
  },
);

const { t: $t } = useI18n();

const keyword = ref('');
const searchInputRef = ref<HTMLInputElement>();

const [Modal, modalApi] = useVbenModal({
  onCancel() {
    modalApi.close();
  },
  onOpenChange(isOpen: boolean) {
    if (!isOpen) {
      keyword.value = '';
    }
  },
});
const open = modalApi.useStore((state) => state.isOpen);

function handleClose() {
  modalApi.close();
  keyword.value = '';
}

const keys = useMagicKeys();
const cmd = isWindowsOs() ? keys['ctrl+k'] : keys['cmd+k'];
if (cmd) {
  whenever(cmd, () => {
    if (props.enableShortcutKey) {
      modalApi.open();
    }
  });
}

whenever(open, () => {
  nextTick(() => {
    searchInputRef.value?.focus();
  });
});

const preventDefaultBrowserSearchHotKey = (event: KeyboardEvent) => {
  if (event.key?.toLowerCase() === 'k' && (event.metaKey || event.ctrlKey)) {
    event.preventDefault();
  }
};

const toggleKeydownListener = () => {
  if (props.enableShortcutKey) {
    window.addEventListener('keydown', preventDefaultBrowserSearchHotKey);
  } else {
    window.removeEventListener('keydown', preventDefaultBrowserSearchHotKey);
  }
};

const toggleOpen = () => {
  open.value ? modalApi.close() : modalApi.open();
};

watch(() => props.enableShortcutKey, toggleKeydownListener);

function removeKeydownListener() {
  window.removeEventListener('keydown', preventDefaultBrowserSearchHotKey);
}

onMounted(() => {
  toggleKeydownListener();
});

onUnmounted(removeKeydownListener);
</script>

<template>
  <div>
    <Modal
      :width="480"
      :style="{ top: '88px' }"
      :fullscreen-button="false"
      class="mud-cmd-modal"
    >
      <template #title>
        <div class="flex items-center">
          <Search class="text-muted-foreground mr-2 size-4" />
          <input
            ref="searchInputRef"
            v-model="keyword"
            :placeholder="$t('ui.widgets.search.searchNavigate')"
            :aria-label="$t('ui.widgets.search.titleAria')"
            type="search"
            class="ring-none placeholder:text-muted-foreground focus-visible:ring-ring/50 h-8 w-[80%] rounded-md border border-none bg-transparent p-0 text-sm font-normal ring-0 ring-offset-transparent focus-visible:ring-2 focus-visible:outline-none"
          />
        </div>
      </template>

      <SearchPanel :keyword="keyword" :menus="menus" @close="handleClose" />
      <template #footer>
        <div class="flex w-full justify-start text-xs">
          <div class="mr-2 flex items-center">
            <CornerDownLeft class="mr-1 size-3" />
            {{ $t('ui.widgets.search.select') }}
          </div>
          <div class="mr-2 flex items-center">
            <ArrowUp class="mr-1 size-3" />
            <ArrowDown class="mr-1 size-3" />
            {{ $t('ui.widgets.search.navigate') }}
          </div>
          <div class="flex items-center">
            <span class="icon-[mdi--keyboard-esc] mr-1 size-3"></span>
            {{ $t('ui.widgets.search.close') }}
          </div>
        </div>
      </template>
    </Modal>
    <button
      type="button"
      aria-haspopup="dialog"
      :aria-expanded="open"
      :aria-label="$t('ui.widgets.search.openAria')"
      class="hd-search group md:bg-accent focus-visible:ring-ring/50 flex h-8 min-w-8 cursor-pointer items-center gap-3 rounded-2xl border-none bg-none px-2 py-0.5 focus-visible:ring-2 focus-visible:outline-none"
      @click="toggleOpen()"
    >
      <Search
        class="text-muted-foreground group-hover:text-foreground size-4 group-hover:opacity-100"
      />
      <span
        class="text-muted-foreground group-hover:text-foreground hidden text-xs duration-300 md:block"
      >
        {{ $t('ui.widgets.search.title') }}
      </span>
      <span
        v-if="enableShortcutKey"
        class="border-foreground/60 bg-background text-muted-foreground group-hover:text-foreground relative hidden rounded-sm rounded-r-xl px-1.5 py-1 text-xs leading-none group-hover:opacity-100 md:block"
      >
        {{ isWindowsOs() ? 'Ctrl' : '⌘' }}
        <kbd>K</kbd>
      </span>
      <span v-else></span>
    </button>
  </div>
</template>
