<script setup lang="ts">
import type { TabDefinition } from '@mud/stores';

import type { TabConfig, TabsProps } from '../../types';

import { computed, ref } from 'vue';

import { VbenContextMenu, VbenIcon } from '@mud/ui/adapter';
import { Pin, X } from '@mud/ui/icons';

interface Props extends TabsProps {}

defineOptions({
  name: 'VbenTabsChrome',
  inheritAttrs: false,
});

const props = withDefaults(defineProps<Props>(), {
  contentClass: 'vben-tabs-content',
  contextMenus: () => [],
  gap: 7,
  tabs: () => [],
});

const emit = defineEmits<{
  close: [string];
  unpin: [TabDefinition];
}>();
const active = defineModel<string>('active');

// @ts-expect-error - unused
const contentRef = ref();
// @ts-expect-error - unused
const tabRef = ref();

const style = computed(() => {
  const { gap } = props;
  return {
    '--gap': `${gap}px`,
  };
});

const tabsView = computed(() => {
  return props.tabs.map((tab) => {
    const { fullPath, meta, name, path, key } = tab || {};
    const { affixTab, icon, newTabTitle, tabClosable, title } = meta || {};
    return {
      affixTab: !!affixTab,
      closable: Reflect.has(meta, 'tabClosable') ? !!tabClosable : true,
      fullPath,
      icon: icon as string,
      key,
      meta,
      name,
      path,
      title: (newTabTitle || title || name) as string,
    } as TabConfig;
  });
});

function onMouseDown(e: MouseEvent, tab: TabConfig) {
  if (
    e.button === 1 &&
    tab.closable &&
    !tab.affixTab &&
    tabsView.value.length > 1 &&
    props.middleClickToClose
  ) {
    e.preventDefault();
    e.stopPropagation();
    emit('close', tab.key);
  }
}
</script>

<template>
  <div
    ref="contentRef"
    :class="contentClass"
    :style="style"
    class="tabs-chrome flex! h-full w-max pr-6"
  >
    <TransitionGroup name="slide-left">
      <div
        v-for="(tab, i) in tabsView"
        :key="tab.key"
        ref="tabRef"
        :class="[
          {
            'is-active': tab.key === active,
            draggable: !tab.affixTab,
            'affix-tab': tab.affixTab,
          },
        ]"
        :data-active-tab="active"
        :data-index="i"
        class="draggable group tabs-chrome__item translate-all relative isolate -mr-[7px] flex h-full items-center select-none"
        data-tab-item="true"
        @click="active = tab.key"
        @mousedown="onMouseDown($event, tab)"
      >
        <VbenContextMenu
          :handler-data="tab"
          :menus="contextMenus"
          :modal="false"
          item-class="pr-6"
        >
          <div class="relative size-full">
            <!-- divider -->
            <div
              v-if="i !== 0 && tab.key !== active"
              class="tabs-chrome__divider bg-border absolute top-1/2 left-(--gap) z-0 h-[15px] w-px translate-y-[-50%] transition-all"
            ></div>
            <!-- background：与原型 .chr-bg/.chr-foot 同构，foot 贴标签左右边缘、主体内缩 --gap -->
            <div
              class="tabs-chrome__background absolute inset-0 z-[-1] transition-opacity duration-150"
            >
              <div
                class="tabs-chrome__background-content absolute inset-y-0 right-(--gap) left-(--gap) rounded-tl-[9px] rounded-tr-[9px] duration-150"
              ></div>
              <svg
                class="tabs-chrome__background-before absolute bottom-0 left-0 fill-transparent transition-all duration-150"
                height="7"
                width="7"
              >
                <path d="M 0 7 A 7 7 0 0 0 7 0 L 7 7 Z" />
              </svg>
              <svg
                class="tabs-chrome__background-after absolute right-0 bottom-0 fill-transparent transition-all duration-150"
                height="7"
                width="7"
              >
                <path d="M 0 0 A 7 7 0 0 0 7 7 L 0 7 Z" />
              </svg>
            </div>

            <!-- extra：颜色挂在外层，anticon 的 color:inherit 才能生效 -->
            <div
              class="tabs-chrome__extra text-muted-foreground group-[.is-active]:text-primary hover:text-foreground group-[.is-active]:dark:text-muted-foreground absolute top-1/2 right-[15px] z-3 flex size-4 translate-y-[-50%] items-center justify-center"
            >
              <span
                v-show="!tab.affixTab && tabsView.length > 1 && tab.closable"
                class="tab-close-action flex size-3.5 cursor-pointer items-center justify-center"
                @click.stop="() => emit('close', tab.key)"
              >
                <X class="size-[11px]" />
              </span>
              <span
                v-show="tab.affixTab"
                class="tab-pin-action flex size-3.5 cursor-pointer items-center justify-center"
                @click.stop="() => emit('unpin', tab)"
              >
                <Pin class="size-[11px]" />
              </span>
            </div>

            <!-- tab-item-main -->
            <div
              class="tabs-chrome__item-main text-accent-foreground group-[.is-active]:text-primary group-[.is-active]:dark:text-accent-foreground z-2 mx-(--gap) my-0 flex h-full items-center overflow-hidden rounded-tl-[5px] rounded-tr-[5px] pr-[30px] pl-[9px] duration-150"
            >
              <VbenIcon
                v-if="showIcon"
                :icon="tab.icon"
                class="tab-item-icon mr-[6px] flex size-[13px] shrink-0 items-center overflow-hidden"
                fallback
              />

              <span
                class="flex-1 overflow-hidden text-[12.5px] whitespace-nowrap"
              >
                {{ tab.title }}
              </span>
            </div>
          </div>
        </VbenContextMenu>
      </div>
    </TransitionGroup>
  </div>
</template>

<style scoped>
@reference "@mud/styles/design/theme.css";

.tabs-chrome__item:not(.dragging) {
  @apply cursor-pointer;
}

.tabs-chrome__item:not(.dragging):hover:not(.is-active)
  + .tabs-chrome__item
  .tabs-chrome__divider {
  @apply opacity-0;
}

.tabs-chrome__item:not(.dragging):hover:not(.is-active) .tabs-chrome__divider {
  @apply opacity-0;
}

.tabs-chrome__item:not(.dragging):hover:not(.is-active) {
  @apply z-[1];
}

.tabs-chrome__item:not(.dragging):hover:not(.is-active)
  .tabs-chrome__background {
  @apply pb-0.5;
}

.tabs-chrome__item:not(.dragging):hover:not(.is-active)
  .tabs-chrome__background-content {
  @apply bg-accent mx-0.5 rounded-md;
}

.tabs-chrome__item:not(.dragging).is-active {
  @apply z-[2];
}

/* 激活底使用不透明实色，保证 SVG 外扩曲线与标签主体无接缝；
 * SVG 根元素只设 fill，禁止设 background-color（会填满 7×7 盒成为矩形方块） */
.tabs-chrome__item.is-active .tabs-chrome__background-content {
  background-color: var(--ui-tab-act-bg);
}

.tabs-chrome__item.is-active .tabs-chrome__background-before,
.tabs-chrome__item.is-active .tabs-chrome__background-after {
  background-color: transparent;
  fill: var(--ui-tab-act-bg);
}

.tabs-chrome__item:not(.dragging).is-active
  + .tabs-chrome__item
  .tabs-chrome__divider {
  @apply opacity-0!;
}
</style>
