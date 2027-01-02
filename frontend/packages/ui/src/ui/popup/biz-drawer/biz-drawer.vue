<script setup lang="ts">
import type { UiStyleType } from '@mud/core/preferences';

import type { DrawerPlacement, DrawerProps } from '../drawer';

import { computed } from 'vue';

import { usePreferences } from '@mud/core/preferences';
import { useI18n } from '@mud/ui/locales';

import { VbenDrawer } from '../drawer';

defineOptions({ name: 'MudBizDrawer', inheritAttrs: false });

const props = withDefaults(
  defineProps<{
    placement?: DrawerPlacement;
    /** 是否展示底部风格预览条（由应用侧决定，共享包不读环境变量） */
    showStylePreview?: boolean;
    /** 语义化样式（宽度/高度尺寸档位由 size 控制，避免内联 max-width 卡死） */
    styles?: DrawerProps['styles'];
    /** 副标题 */
    subtitle?: string;
    /** 主标题 */
    title?: string;
    /** 宽度档位（左右方向，默认 520）；上下方向固定高 486、宽铺满 */
    width?: number;
  }>(),
  {
    placement: 'right',
    showStylePreview: false,
    styles: undefined,
    subtitle: '',
    title: '',
    width: 520,
  },
);

defineSlots<{
  default?: () => any;
  footer?: () => any;
  /** 标题右侧附加区（映射到 VbenDrawer 的 extra 插槽） */
  'header-extra'?: () => any;
}>();

const { t: $t } = useI18n();
const { uiStyle, setUiStyle } = usePreferences();

const isVertical = computed(
  () => props.placement === 'top' || props.placement === 'bottom',
);

const drawerSize = computed(() => (isVertical.value ? 486 : props.width));

const drawerStyles = computed<DrawerProps['styles']>(() => {
  const base =
    props.styles && typeof props.styles === 'object' ? props.styles : undefined;
  const baseWrapper = base?.wrapper ?? {};
  return {
    ...base,
    wrapper: isVertical.value
      ? {
          ...baseWrapper,
          width: '100%',
          maxWidth: '100vw',
          maxHeight: '88vh',
        }
      : { ...baseWrapper, maxWidth: '94vw' },
  };
});

const STYLE_ITEMS: Array<{ key: UiStyleType; labelKey: string }> = [
  { key: 'chrome', labelKey: 'preferences.theme.uiStyle.chrome' },
  { key: 'plain', labelKey: 'preferences.theme.uiStyle.plain' },
  { key: 'card', labelKey: 'preferences.theme.uiStyle.card' },
  { key: 'brisk', labelKey: 'preferences.theme.uiStyle.brisk' },
];
</script>

<template>
  <VbenDrawer
    v-bind="$attrs"
    :placement="placement"
    :size="drawerSize"
    :title="title"
    :description="subtitle"
    :styles="drawerStyles"
    :classes="{ section: 'mud-biz-drawer' }"
    class="mud-biz-drawer-root"
  >
    <template v-if="$slots['header-extra']" #extra>
      <slot name="header-extra"></slot>
    </template>

    <slot></slot>

    <template v-if="showStylePreview" #prepend-footer>
      <div class="mr-auto flex items-center gap-1.5">
        <span class="mr-0.5 text-xs text-[var(--ui-ink-3)]">
          {{ $t('preferences.theme.uiStyle.stylePreview') }}:
        </span>
        <button
          v-for="item in STYLE_ITEMS"
          :key="item.key"
          type="button"
          class="mud-style-preview-btn"
          :class="{ 'is-active': uiStyle === item.key }"
          :title="$t(item.labelKey)"
          :aria-label="$t(item.labelKey)"
          @click="setUiStyle(item.key)"
        >
          {{ $t(item.labelKey) }}
        </button>
      </div>
    </template>
    <template v-if="$slots.footer" #footer>
      <slot name="footer"></slot>
    </template>
  </VbenDrawer>
</template>
