<script setup lang="ts">
import type { CardActionItem } from './card-action-types';

import { computed, h } from 'vue';

import { MoreOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Button, Dropdown, Modal } from 'antdv-next';

import { ActionButton } from '../action-button';

defineOptions({ name: 'CardActions' });

const props = withDefaults(
  defineProps<{
    items: CardActionItem[];
    maxInline?: number;
    moreText?: string;
  }>(),
  {
    maxInline: 3,
    moreText: '',
  },
);

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const visibleItems = computed(() => props.items.filter((item) => !item.hidden));
const inlineLimit = computed(() => Math.max(0, props.maxInline - 1));
const inlineItems = computed(() =>
  visibleItems.value.length <= inlineLimit.value
    ? visibleItems.value
    : visibleItems.value.slice(0, inlineLimit.value),
);
const overflowItems = computed(() =>
  visibleItems.value.slice(inlineItems.value.length),
);
const resolvedMoreText = computed(
  () => props.moreText || t('pages.common.more'),
);

const moreMenuItems = computed(() =>
  overflowItems.value.map((item) => ({
    danger: item.danger,
    disabled: item.disabled || item.loading,
    icon: item.icon ? h(item.icon) : undefined,
    key: item.key,
    label: item.label,
  })),
);

async function triggerAction(item: CardActionItem) {
  if (item.disabled || item.loading) {
    return;
  }
  if (item.confirmTitle) {
    Modal.confirm({
      cancelText: t('pages.common.cancel'),
      content: item.confirmContent ?? item.confirmTitle,
      okText: t('pages.common.confirm'),
      okType: item.danger ? 'danger' : 'default',
      onOk: async () => {
        await item.onClick();
      },
      title: item.confirmTitle,
    });
    return;
  }
  await item.onClick();
}

function handleMoreClick({ key }: { key: number | string }) {
  const item = overflowItems.value.find((entry) => entry.key === key);
  if (item) {
    void triggerAction(item);
  }
}
</script>

<template>
  <div
    v-if="visibleItems.length > 0"
    class="flex min-w-0 items-center justify-end gap-0.5 overflow-hidden"
  >
    <ActionButton
      v-for="item in inlineItems"
      :key="item.key"
      :danger="item.danger"
      :disabled="item.disabled"
      :icon="item.icon ? h(item.icon) : undefined"
      :loading="item.loading"
      :title="item.label"
      @click="triggerAction(item)"
    >
      <span class="inline-block max-w-24 truncate align-middle">
        {{ item.label }}
      </span>
    </ActionButton>
    <Dropdown
      v-if="overflowItems.length > 0"
      :menu="{ items: moreMenuItems, onClick: handleMoreClick }"
      :trigger="['click']"
    >
      <Button :icon="h(MoreOutlined)" class="shrink-0" size="small" type="link">
        <span class="inline-block max-w-20 truncate align-middle">
          {{ resolvedMoreText }}
        </span>
      </Button>
    </Dropdown>
  </div>
</template>
