<script setup lang="ts">
import { $t } from '@/locales';
import { buildUUID } from '@/utils';
import { Input, SpaceCompact } from 'antdv-next';

defineOptions({ name: 'SecretInput' });

withDefaults(defineProps<{ disabled?: boolean; placeholder?: string }>(), {
  disabled: false,
  placeholder: $t('pages.system.client.secretPlaceholder'),
});

const value = defineModel<string>('value', {
  required: false,
});

function refreshSecret() {
  value.value = buildUUID();
}

/**
 * 万一要在每次新增时打开弹窗刷新
 * 需要调用实例方法
 */
defineExpose({ refreshSecret });
</script>

<template>
  <SpaceCompact>
    <Input
      v-model:value="value"
      :disabled="disabled"
      :placeholder="placeholder"
    />
    <a-button v-if="!disabled" type="primary" @click="refreshSecret">
      <div class="flex items-center gap-[4px]">
        <span class="icon-[charm--refresh]"></span>
        <span>{{ $t('pages.system.client.randomGenerate') }}</span>
      </div>
    </a-button>
  </SpaceCompact>
</template>

<style lang="scss" scoped>
:deep(.ant-input-group-addon) {
  padding: 0;
  border: none;
}

:deep(.ant-btn-primary) {
  border-top-left-radius: 0;
  border-bottom-left-radius: 0;
}
</style>
