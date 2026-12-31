<script setup lang="ts">
import { VbenButton } from '@mud/ui/adapter';
import { Settings } from '@mud/ui/icons';
import { useI18n } from '@mud/ui/locales';
import { useVbenDrawer } from '@mud/ui/popup';

import PreferencesDrawer from './preferences-drawer.vue';

interface Props {
  /** 是否显示按钮 */
  showButton?: boolean;
}

const props = withDefaults(defineProps<Props>(), {
  showButton: true,
});
const emit = defineEmits<{ clearPreferencesAndLogout: [] }>();
const { t: $t } = useI18n();

const [Drawer, drawerApi] = useVbenDrawer({
  connectedComponent: PreferencesDrawer,
});

// 暴露打开抽屉的方法
defineExpose({
  open: () => drawerApi.open(),
});
</script>
<template>
  <div>
    <Drawer
      v-bind="$attrs"
      @clear-preferences-and-logout="emit('clearPreferencesAndLogout')"
    />

    <!-- 触发打开抽屉的按钮(可覆盖) -->
    <slot>
      <VbenButton
        v-if="props.showButton"
        :title="$t('preferences.title')"
        class="flex-col-center bg-primary size-10 cursor-pointer rounded-l-lg rounded-r-none border-none"
        @click="() => drawerApi.open()"
      >
        <Settings class="size-5" />
      </VbenButton>
    </slot>
  </div>
</template>
