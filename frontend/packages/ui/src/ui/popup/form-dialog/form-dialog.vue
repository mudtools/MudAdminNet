<script setup lang="ts">
import type { UiStyleType } from '@mud/core/preferences';

import type { StyleValue } from 'vue';

import { computed } from 'vue';

import { usePreferences } from '@mud/core/preferences';
import { useI18n } from '@mud/ui/locales';

import { VbenModal } from '../modal';

defineOptions({ name: 'MudFormDialog', inheritAttrs: false });

const props = withDefaults(
  defineProps<{
    /** 是否展示底部风格预览条（由应用侧决定，共享包不读环境变量） */
    showStylePreview?: boolean;
    /** 弹窗根样式（默认顶部留白 72px） */
    style?: StyleValue;
    /** 副标题（12px 灰字，显示于主标题下方） */
    subtitle?: string;
    /** 主标题 */
    title?: string;
    /** 宽度，默认 600 */
    width?: number;
  }>(),
  {
    showStylePreview: false,
    style: undefined,
    subtitle: '',
    title: '',
    width: 600,
  },
);

defineSlots<{
  /** 表单内容：建议使用两列栅格容器 */
  default?: () => any;
  /** 底部操作区（取消 / 确定），不传则使用 VbenModal 默认 footer */
  footer?: () => any;
  /** 标题右侧附加区（透传到 VbenModal 标题栏） */
  'header-extra'?: () => any;
}>();

const { t: $t } = useI18n();
const { uiStyle, setUiStyle } = usePreferences();

const dialogStyle = computed<StyleValue>(() => [{ top: '72px' }, props.style]);

const STYLE_ITEMS: Array<{ key: UiStyleType; labelKey: string }> = [
  { key: 'chrome', labelKey: 'preferences.theme.uiStyle.chrome' },
  { key: 'plain', labelKey: 'preferences.theme.uiStyle.plain' },
  { key: 'card', labelKey: 'preferences.theme.uiStyle.card' },
  { key: 'brisk', labelKey: 'preferences.theme.uiStyle.brisk' },
];
</script>

<template>
  <VbenModal
    v-bind="$attrs"
    :title="title"
    :width="width"
    :style="dialogStyle"
    class="mud-form-dialog"
  >
    <template #title>
      <div class="min-w-0">
        <div class="text-[15px] leading-6 font-semibold">{{ title }}</div>
        <div
          v-if="subtitle"
          class="mt-0.5 text-xs font-normal text-[var(--ui-ink-3)]"
        >
          {{ subtitle }}
        </div>
      </div>
    </template>
    <template v-if="$slots['header-extra']" #header-extra>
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
  </VbenModal>
</template>
