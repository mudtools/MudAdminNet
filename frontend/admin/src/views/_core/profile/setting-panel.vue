<script setup lang="ts">
import { computed } from 'vue';

import { useI18n } from '@mud/ui/locales';
import { TabPane, Tabs } from 'antdv-next';

import AccountBind from './components/account-bind.vue';
import BaseSetting from './components/base-setting.vue';
import OnlineDevice from './components/online-device.vue';
import SecureSetting from './components/secure-setting.vue';

const { t } = useI18n() as unknown as {
  t: (key: string) => string;
};

const settingList = computed(() => [
  {
    component: BaseSetting,
    key: '1',
    name: t('pages.core.profile.tabs.basic'),
  },
  {
    component: SecureSetting,
    key: '2',
    name: t('pages.core.profile.tabs.secure'),
  },
  {
    component: AccountBind,
    key: '3',
    name: t('pages.core.profile.tabs.accountBind'),
  },
  {
    component: OnlineDevice,
    key: '4',
    name: t('pages.core.profile.tabs.onlineDevice'),
  },
]);
</script>

<template>
  <Tabs
    class="bg-card w-full rounded-[var(--ant-border-radius)] lg:h-full lg:flex-1"
    :classes="{ header: 'px-4' }"
  >
    <TabPane v-for="item in settingList" :key="item.key" :tab="item.name">
      <component :is="item.component" v-bind="$attrs" />
    </TabPane>
  </Tabs>
</template>

<style lang="scss" scoped>
:deep(.ant-tabs) {
  display: flex;
  flex-direction: column;
  height: 100%;
}

:deep(.ant-tabs-content-holder) {
  flex: 1;
  min-height: 0;
}

:deep(.ant-tabs-content),
:deep(.ant-tabs-tabpane) {
  height: 100%;
}

:deep(.ant-tabs-tabpane) {
  overflow-y: auto;
}
</style>
