<script setup lang="ts">
import type { SupportedLanguagesType } from '@mud/ui/locales';

import { usePreferences } from '@mud/core/preferences';
import { SUPPORT_LANGUAGES } from '@mud/foundation';
import { VbenDropdownRadioMenu, VbenIconButton } from '@mud/ui/adapter';
import { Languages } from '@mud/ui/icons';
import { useLocaleRuntime } from '@mud/ui/locales';

defineOptions({
  name: 'LanguageToggle',
});

const { loadLocaleMessages } = useLocaleRuntime();

const { preferences, updatePreferences } = usePreferences();

async function handleUpdate(value: string | undefined) {
  if (!value) return;
  const locale = value as SupportedLanguagesType;
  updatePreferences({
    app: {
      locale,
    },
  });
  try {
    await loadLocaleMessages(locale);
  } catch (error) {
    console.error('Failed to load locale messages', error);
  }
}
</script>

<template>
  <div>
    <VbenDropdownRadioMenu
      :menus="SUPPORT_LANGUAGES"
      :model-value="preferences.app.locale"
      @update:model-value="handleUpdate"
    >
      <VbenIconButton class="hover:animate-[shrink_0.3s_ease-in-out]">
        <Languages class="text-foreground size-4" />
      </VbenIconButton>
    </VbenDropdownRadioMenu>
  </div>
</template>
