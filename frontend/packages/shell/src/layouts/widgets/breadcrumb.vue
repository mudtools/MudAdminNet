<script lang="ts" setup>
import type { IBreadcrumb } from '@mud/ui/adapter';

import { computed } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { VbenBreadcrumbView, VbenIconButton } from '@mud/ui/adapter';
import { Home } from '@mud/ui/icons';
import { useI18n } from '@mud/ui/locales';

const props = withDefaults(defineProps<Props>(), {
  showHome: false,
  showIcon: false,
});

interface Props {
  hideWhenOnlyOne?: boolean;
  showHome?: boolean;
  showIcon?: boolean;
}

const { t: $t } = useI18n();

const route = useRoute();
const router = useRouter();

const breadcrumbs = computed((): IBreadcrumb[] => {
  const matched = route.matched;

  const resultBreadcrumb: IBreadcrumb[] = [];

  for (const match of matched) {
    const { meta, path } = match;
    const { hideChildrenInMenu, hideInBreadcrumb, icon, name, title } =
      meta || {};
    if (hideInBreadcrumb || hideChildrenInMenu || !path) {
      continue;
    }

    const rawTitle = title ?? name;
    resultBreadcrumb.push({
      icon: icon as IBreadcrumb['icon'],
      path: path || route.path,
      title: rawTitle ? $t(String(rawTitle)) : '',
    });
  }
  if (props.hideWhenOnlyOne && resultBreadcrumb.length === 1) {
    return [];
  }

  return resultBreadcrumb;
});

function handleSelect(path: string) {
  router.push(path);
}
</script>
<template>
  <div class="flex items-center gap-2" :class="{ 'ml-2': !showHome }">
    <VbenIconButton
      v-if="showHome"
      class="my-0 rounded-md"
      :tooltip="$t('common.backToHome')"
      @click="handleSelect('/')"
    >
      <Home class="size-4" />
    </VbenIconButton>
    <VbenBreadcrumbView
      v-if="breadcrumbs.length > 0"
      :breadcrumbs="breadcrumbs"
      :show-icon="showIcon"
      @select="handleSelect"
    />
  </div>
</template>
