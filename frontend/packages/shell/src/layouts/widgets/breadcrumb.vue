<script lang="ts" setup>
import type { IBreadcrumb } from '@mud/ui/adapter';

import { computed } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { HomeOutlined } from '@antdv-next/icons';
import { VbenBreadcrumbView, VbenIconButton } from '@mud/ui/adapter';
import { useI18n } from '@mud/ui/locales';

const props = withDefaults(defineProps<Props>(), {
  showHome: false,
  showIcon: false,
});

const { t: $t } = useI18n();

interface Props {
  hideWhenOnlyOne?: boolean;
  showHome?: boolean;
  showIcon?: boolean;
}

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

    resultBreadcrumb.push({
      icon: icon as IBreadcrumb['icon'],
      path: path || route.path,
      title: title ? $t((title || name) as string) : '',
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
      <HomeOutlined class="size-4" />
    </VbenIconButton>
    <VbenBreadcrumbView
      v-if="breadcrumbs.length > 0"
      :breadcrumbs="breadcrumbs"
      :show-icon="showIcon"
      @select="handleSelect"
    />
  </div>
</template>
