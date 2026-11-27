<script setup lang="ts">
import type { AuthPageLayoutType } from '@mud/core/preferences';
import type { VbenDropdownMenuItem } from '@mud/ui/adapter';

import { computed } from 'vue';

import { usePreferences } from '@mud/core/preferences';
import { VbenDropdownRadioMenu, VbenIconButton } from '@mud/ui/adapter';
import { InspectionPanel, PanelLeft, PanelRight } from '@mud/ui/icons';
import { useI18n } from '@mud/ui/locales';

defineOptions({
  name: 'AuthenticationLayoutToggle',
});

const { t: $t } = useI18n();

const { preferences, updatePreferences } = usePreferences();

const menus = computed((): VbenDropdownMenuItem[] => [
  {
    icon: PanelLeft,
    label: $t('authentication.layout.alignLeft'),
    value: 'panel-left',
  },
  {
    icon: InspectionPanel,
    label: $t('authentication.layout.center'),
    value: 'panel-center',
  },
  {
    icon: PanelRight,
    label: $t('authentication.layout.alignRight'),
    value: 'panel-right',
  },
]);

const { authPanelCenter, authPanelLeft, authPanelRight } = usePreferences();

function handleUpdate(value: string | undefined) {
  if (!value) return;
  updatePreferences({
    app: {
      authPageLayout: value as AuthPageLayoutType,
    },
  });
}
</script>

<template>
  <VbenDropdownRadioMenu
    :menus="menus"
    :model-value="preferences.app.authPageLayout"
    @update:model-value="handleUpdate"
  >
    <VbenIconButton>
      <PanelRight v-if="authPanelRight" class="size-4" />
      <PanelLeft v-if="authPanelLeft" class="size-4" />
      <InspectionPanel v-if="authPanelCenter" class="size-4" />
    </VbenIconButton>
  </VbenDropdownRadioMenu>
</template>
