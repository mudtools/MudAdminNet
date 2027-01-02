<script setup lang="ts">
import type { UiStyleType } from '@mud/core/preferences';

import { useI18n } from '@mud/ui/locales';

defineOptions({
  name: 'PreferenceUiStyle',
});

const { t: $t } = useI18n();

const uiStyle = defineModel<UiStyleType>('uiStyle', {
  default: 'chrome',
});

type StyleThumb = {
  descKey: string;
  enName: string;
  key: UiStyleType;
  nameKey: string;
};

const STYLES: StyleThumb[] = [
  { descKey: 'chromeDesc', enName: 'Chrome', key: 'chrome', nameKey: 'chrome' },
  { descKey: 'plainDesc', enName: 'Plain', key: 'plain', nameKey: 'plain' },
  { descKey: 'cardDesc', enName: 'Card', key: 'card', nameKey: 'card' },
  { descKey: 'briskDesc', enName: 'Brisk', key: 'brisk', nameKey: 'brisk' },
];

function isActive(key: UiStyleType): boolean {
  return uiStyle.value === key;
}
</script>

<template>
  <div class="grid grid-cols-2 gap-3">
    <button
      v-for="item in STYLES"
      :key="item.key"
      type="button"
      :aria-label="$t(`preferences.theme.uiStyle.${item.nameKey}`)"
      :aria-pressed="isActive(item.key)"
      class="focus-visible:outline-ring group cursor-pointer rounded-md border-0 bg-transparent p-0 text-left focus-visible:outline-2 focus-visible:outline-offset-2"
      @click="uiStyle = item.key"
    >
      <div
        :class="
          isActive(item.key)
            ? 'border-[var(--ui-brand)] bg-[color-mix(in_srgb,var(--ui-brand)_7%,transparent)]'
            : 'border-[var(--ui-line)] bg-[var(--ui-dlg-surf)]'
        "
        class="relative overflow-hidden rounded-lg border transition-colors"
      >
        <!-- 缩略图：侧栏 + 顶栏 + 筛选 + 表格条，形态与真实侧栏风格一致 -->
        <svg
          viewBox="0 0 200 118"
          class="block h-auto w-full"
          aria-hidden="true"
        >
          <!-- 画布 -->
          <rect width="200" height="118" fill="var(--ui-app-bg)" />
          <!-- 侧栏底 -->
          <rect
            x="0"
            y="0"
            width="46"
            height="118"
            :fill="
              item.key === 'brisk'
                ? 'var(--ui-app-bg)'
                : item.key === 'card'
                  ? 'var(--ui-surf-2)'
                  : 'var(--ui-surf)'
            "
          />
          <line
            v-if="item.key !== 'brisk'"
            x1="46"
            y1="0"
            x2="46"
            y2="118"
            stroke="var(--ui-line)"
            stroke-width="1"
          />
          <!-- 顶栏 -->
          <rect x="46" y="0" width="154" height="16" fill="var(--ui-surf)" />
          <line
            x1="46"
            y1="16"
            x2="200"
            y2="16"
            stroke="var(--ui-line)"
            stroke-width="1"
          />
          <rect
            x="176"
            y="5"
            width="20"
            height="6"
            rx="3"
            fill="var(--ui-surf-2)"
          />

          <!-- 侧栏菜单项 -->
          <template v-if="item.key === 'chrome'">
            <circle cx="12" cy="26" r="4" fill="var(--ui-brand)" opacity=".8" />
            <rect
              x="22"
              y="20"
              width="20"
              height="11"
              rx="5.5"
              fill="none"
              stroke="var(--ui-brand)"
              stroke-width="1"
              opacity=".5"
            />
            <rect
              x="6"
              y="40"
              width="34"
              height="14"
              rx="7"
              fill="var(--ui-tab-act-bg)"
              stroke="var(--ui-brand)"
              stroke-opacity=".22"
            />
            <circle cx="13" cy="47" r="4" fill="var(--ui-brand)" />
            <rect
              x="22"
              y="44"
              width="16"
              height="6"
              rx="2"
              fill="var(--ui-brand)"
              opacity=".7"
            />
            <circle cx="13" cy="66" r="4" fill="var(--ui-ink-3)" />
            <rect
              x="22"
              y="63"
              width="16"
              height="6"
              rx="2"
              fill="var(--ui-ink-3)"
              opacity=".5"
            />
            <circle cx="13" cy="82" r="4" fill="var(--ui-ink-3)" />
            <rect
              x="22"
              y="79"
              width="16"
              height="6"
              rx="2"
              fill="var(--ui-ink-3)"
              opacity=".5"
            />
          </template>
          <template v-else-if="item.key === 'plain'">
            <rect x="8" y="20" width="30" height="12" fill="none" />
            <rect x="9" y="24" width="6" height="6" fill="var(--ui-ink-3)" />
            <rect
              x="20"
              y="25"
              width="14"
              height="4"
              fill="var(--ui-ink-3)"
              opacity=".5"
            />
            <rect
              x="6"
              y="39"
              width="34"
              height="14"
              fill="var(--ui-tab-act-bg)"
            />
            <rect x="37" y="39" width="3" height="14" fill="var(--ui-brand)" />
            <rect x="9" y="43" width="6" height="6" fill="var(--ui-brand)" />
            <rect
              x="20"
              y="44"
              width="14"
              height="4"
              fill="var(--ui-brand)"
              opacity=".8"
            />
            <rect x="9" y="60" width="6" height="6" fill="var(--ui-ink-3)" />
            <rect
              x="20"
              y="61"
              width="14"
              height="4"
              fill="var(--ui-ink-3)"
              opacity=".5"
            />
            <rect x="9" y="76" width="6" height="6" fill="var(--ui-ink-3)" />
            <rect
              x="20"
              y="77"
              width="14"
              height="4"
              fill="var(--ui-ink-3)"
              opacity=".5"
            />
          </template>
          <template v-else-if="item.key === 'card'">
            <rect
              x="5"
              y="19"
              width="36"
              height="15"
              rx="4"
              fill="var(--ui-surf)"
              stroke="var(--ui-line)"
            />
            <rect
              x="10"
              y="23"
              width="6"
              height="6"
              rx="2"
              fill="var(--ui-ink-3)"
            />
            <rect
              x="20"
              y="24"
              width="14"
              height="4"
              fill="var(--ui-ink-3)"
              opacity=".5"
            />
            <rect
              x="5"
              y="38"
              width="36"
              height="15"
              rx="4"
              fill="var(--ui-tab-act-bg)"
              stroke="var(--ui-brand)"
            />
            <rect
              x="10"
              y="42"
              width="6"
              height="6"
              rx="2"
              fill="var(--ui-brand)"
            />
            <rect
              x="20"
              y="43"
              width="14"
              height="4"
              fill="var(--ui-brand)"
              opacity=".8"
            />
            <rect
              x="5"
              y="57"
              width="36"
              height="15"
              rx="4"
              fill="var(--ui-surf)"
              stroke="var(--ui-line)"
            />
            <rect
              x="10"
              y="61"
              width="6"
              height="6"
              rx="2"
              fill="var(--ui-ink-3)"
            />
            <rect
              x="20"
              y="62"
              width="14"
              height="4"
              fill="var(--ui-ink-3)"
              opacity=".5"
            />
          </template>
          <template v-else>
            <rect x="0" y="39" width="3" height="14" fill="var(--ui-brand)" />
            <rect
              x="3"
              y="39"
              width="43"
              height="14"
              fill="var(--ui-brand)"
              opacity=".12"
            />
            <rect x="10" y="43" width="5" height="5" fill="var(--ui-brand)" />
            <rect
              x="20"
              y="44"
              width="14"
              height="4"
              fill="var(--ui-brand)"
              opacity=".8"
            />
            <rect x="10" y="24" width="5" height="5" fill="var(--ui-ink-3)" />
            <rect
              x="20"
              y="25"
              width="14"
              height="4"
              fill="var(--ui-ink-3)"
              opacity=".5"
            />
            <rect x="10" y="60" width="5" height="5" fill="var(--ui-ink-3)" />
            <rect
              x="20"
              y="61"
              width="14"
              height="4"
              fill="var(--ui-ink-3)"
              opacity=".5"
            />
          </template>

          <!-- 内容区：筛选行 + 表格卡 -->
          <rect
            x="52"
            y="22"
            width="142"
            :height="item.key === 'brisk' ? 12 : 20"
            :rx="
              item.key === 'brisk'
                ? 0
                : item.key === 'chrome'
                  ? 10
                  : item.key === 'card'
                    ? 8
                    : 0
            "
            :fill="item.key === 'brisk' ? 'transparent' : 'var(--ui-surf)'"
            :stroke="
              item.key === 'plain' || item.key === 'card'
                ? 'var(--ui-line)'
                : 'none'
            "
          />
          <rect
            x="58"
            :y="item.key === 'brisk' ? 25 : 28"
            width="34"
            height="8"
            :rx="item.key === 'chrome' ? 4 : 0"
            fill="var(--ui-surf-2)"
          />
          <rect
            x="98"
            :y="item.key === 'brisk' ? 25 : 28"
            width="34"
            height="8"
            :rx="item.key === 'chrome' ? 4 : 0"
            fill="var(--ui-surf-2)"
          />
          <rect
            x="144"
            :y="item.key === 'brisk' ? 25 : 26"
            width="22"
            height="12"
            :rx="item.key === 'plain' || item.key === 'brisk' ? 0 : 6"
            fill="var(--ui-brand)"
          />

          <rect
            v-if="item.key !== 'brisk'"
            x="52"
            y="40"
            width="142"
            height="72"
            :rx="item.key === 'chrome' ? 10 : item.key === 'card' ? 8 : 0"
            fill="var(--ui-surf)"
            :stroke="item.key === 'plain' ? 'var(--ui-line)' : 'none'"
          />
          <line
            v-if="item.key === 'brisk'"
            x1="52"
            y1="40"
            x2="194"
            y2="40"
            stroke="var(--ui-line)"
            stroke-width="1"
          />
          <rect
            x="56"
            :y="item.key === 'brisk' ? 44 : 44"
            width="134"
            height="6"
            :fill="
              item.key === 'chrome' ? 'var(--ui-th-bg)' : 'var(--ui-surf-2)'
            "
            opacity=".9"
          />
          <line
            v-for="row in 4"
            :key="row"
            x1="56"
            :y1="56 + row * 12"
            x2="186"
            :y2="56 + row * 12"
            stroke="var(--ui-line-soft)"
            stroke-width="1"
          />
          <rect
            x="60"
            y="60"
            width="30"
            height="4"
            rx="1"
            fill="var(--ui-ink-3)"
            opacity=".6"
          />
          <rect
            x="60"
            y="72"
            width="24"
            height="4"
            rx="1"
            fill="var(--ui-ink-3)"
            opacity=".4"
          />
          <rect
            x="60"
            y="84"
            width="28"
            height="4"
            rx="1"
            fill="var(--ui-ink-3)"
            opacity=".4"
          />
        </svg>

        <span
          v-if="isActive(item.key)"
          class="absolute top-1.5 right-1.5 flex size-4 items-center justify-center rounded-full bg-[var(--ui-brand)] text-white"
        >
          <svg viewBox="0 0 12 12" class="size-3" aria-hidden="true">
            <path
              d="M2.5 6.5 5 9 9.5 3.5"
              fill="none"
              stroke="currentColor"
              stroke-linecap="round"
              stroke-linejoin="round"
              stroke-width="1.6"
            />
          </svg>
        </span>
      </div>
      <div class="mt-2 flex items-baseline gap-1.5 px-0.5">
        <span class="text-sm font-medium">{{
          $t(`preferences.theme.uiStyle.${item.nameKey}`)
        }}</span>
        <span
          v-if="$t(`preferences.theme.uiStyle.${item.nameKey}`) !== item.enName"
          class="text-muted-foreground text-xs"
          >{{ item.enName }}</span
        >
      </div>
      <div class="text-muted-foreground px-0.5 pt-0.5 text-xs">
        {{ $t(`preferences.theme.uiStyle.${item.descKey}`) }}
      </div>
    </button>
  </div>
</template>
