<script setup lang="ts">
import type { DescriptionsCardProps } from './types';

import { useMudI18n } from '@mud/ui/locales';
import { Alert, Descriptions, Empty, Spin } from 'antdv-next';

import { Page } from '../page';

defineOptions({ name: 'DescriptionsCard' });

withDefaults(defineProps<DescriptionsCardProps>(), {
  bordered: false,
  emptyText: '',
  error: '',
  items: () => [],
  loading: false,
});

const { t } = useMudI18n();

</script>

<template>
  <Page :description="description" :title="title">
    <Spin :spinning="loading">
      <Alert v-if="error" :message="error" show-icon type="error" />
      <Descriptions
        v-else-if="items.length > 0"
        :bordered="bordered"
        :column="column"
        :items="items"
        :size="size"
      />
      <Empty
        v-else-if="!loading"
        :description="emptyText || t('common.noData')"
        :image="Empty.PRESENTED_IMAGE_SIMPLE"
      />
    </Spin>
  </Page>
</template>
