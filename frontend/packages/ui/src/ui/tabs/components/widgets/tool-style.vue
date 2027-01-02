<script lang="ts" setup>
import type { UiStyleType } from '@mud/core/preferences';

import { computed, ref } from 'vue';

import { usePreferences } from '@mud/core/preferences';
import { ChevronDown, CircleCheckBig, LayoutGrid } from '@mud/ui/icons';
import { useMudI18n } from '@mud/ui/locales';
import { Dropdown } from 'antdv-next';

const { uiStyle, setUiStyle } = usePreferences();

let i18n: null | { t: (key: string) => string } = null;
try {
  const { t } = useMudI18n();
  i18n = { t };
} catch {
  i18n = null;
}
const t = (key: string) => (i18n ? i18n.t(key) : key);

const open = ref(false);

type StyleOption = {
  descKey: string;
  key: UiStyleType;
  labelKey: string;
};

const STYLE_OPTIONS: StyleOption[] = [
  {
    descKey: 'preferences.theme.uiStyle.chromeDesc',
    key: 'chrome',
    labelKey: 'preferences.theme.uiStyle.chrome',
  },
  {
    descKey: 'preferences.theme.uiStyle.plainDesc',
    key: 'plain',
    labelKey: 'preferences.theme.uiStyle.plain',
  },
  {
    descKey: 'preferences.theme.uiStyle.cardDesc',
    key: 'card',
    labelKey: 'preferences.theme.uiStyle.card',
  },
  {
    descKey: 'preferences.theme.uiStyle.briskDesc',
    key: 'brisk',
    labelKey: 'preferences.theme.uiStyle.brisk',
  },
];

const currentLabel = computed(() => {
  const current = STYLE_OPTIONS.find((item) => item.key === uiStyle.value);
  return current ? t(current.labelKey) : '';
});

function selectStyle(key: UiStyleType) {
  setUiStyle(key);
  open.value = false;
}
</script>

<template>
  <Dropdown v-model:open="open" :trigger="['click']" placement="bottomRight">
    <button
      type="button"
      :title="t('preferences.theme.uiStyle.title')"
      class="mud-tab-btn mud-tab-style-btn"
    >
      <LayoutGrid class="mud-tt-ic" />
      <span class="mud-tt-label">{{ currentLabel }}</span>
      <ChevronDown class="mud-tt-caret" />
    </button>
    <template #popupRender>
      <div class="mud-style-pop" role="menu">
        <div class="mud-style-pop-head">
          <span>{{ t('preferences.theme.uiStyle.title') }}</span>
        </div>
        <div class="mud-style-pop-body">
          <button
            v-for="option in STYLE_OPTIONS"
            :key="option.key"
            type="button"
            :aria-checked="uiStyle === option.key"
            :class="{ 'is-on': uiStyle === option.key }"
            class="mud-style-opt"
            role="menuitemradio"
            @click="selectStyle(option.key)"
          >
            <span
              :class="`is-${option.key}`"
              class="mud-style-thumb"
              aria-hidden="true"
            >
              <i class="mud-style-thumb-side"></i>
              <i class="mud-style-thumb-top"></i>
              <i class="mud-style-thumb-line"></i>
              <i class="mud-style-thumb-line is-short"></i>
            </span>
            <span class="mud-style-meta">
              <b>{{ t(option.labelKey) }}</b>
              <small>{{ t(option.descKey) }}</small>
            </span>
            <CircleCheckBig
              v-if="uiStyle === option.key"
              class="mud-style-ck"
            />
          </button>
        </div>
      </div>
    </template>
  </Dropdown>
</template>
