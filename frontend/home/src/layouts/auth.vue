<script lang="ts" setup>
import { computed } from 'vue';

import { preferences } from '@/core/preferences';
import { $t } from '@/locales';
import { AuthPageLayout, PeacockDisplay } from '@mud/shell';

const appName = computed(() => preferences.app.name);
const logo = computed(() => preferences.logo.source);
const logoDark = computed(() => preferences.logo.sourceDark);
</script>

<template>
  <AuthPageLayout
    :app-name="appName"
    :logo="logo"
    :logo-dark="logoDark"
    :page-description="$t('pages.home.misc.authDescription')"
    :page-title="$t('pages.home.misc.authTitle')"
  >
    <template #illustration>
      <PeacockDisplay :alt="$t('pages.home.misc.peacockAlt')" />
    </template>
  </AuthPageLayout>
</template>
