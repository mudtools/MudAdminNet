<script setup lang="ts">
import type { DocumentItem } from '@/api/document/model';

import type { Component } from 'vue';

import { computed, h, ref } from 'vue';

import { MoreOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Button, Dropdown, Modal, Popconfirm } from 'antdv-next';

import { createDocumentActions } from './document-list-model';
import { useToolbarOverflow } from './use-toolbar-overflow';

defineOptions({ name: 'DocumentCardActions' });

const props = defineProps<{
  canArchive: boolean;
  canDownload: boolean;
  canEdit: boolean;
  canPreview: boolean;
  canPublish: boolean;
  canRemove: boolean;
  canSetPermission: boolean;
  canShare: boolean;
  record: DocumentItem;
}>();

const emit = defineEmits<{
  download: [record: DocumentItem];
  edit: [record: DocumentItem];
  knowledge: [record: DocumentItem];
  permission: [record: DocumentItem];
  preview: [record: DocumentItem];
  remove: [record: DocumentItem];
  share: [record: DocumentItem];
  status: [record: DocumentItem];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

interface CardAction {
  danger?: boolean;
  icon: Component;
  key: string;
  label: string;
  run: () => void;
}

/**
 * 动作列表与表格共用 createDocumentActions（单一来源）；超出卡片宽度的操作
 * 由 useToolbarOverflow 收纳进「更多」下拉。
 */
const actions = computed<CardAction[]>(() => {
  const record = props.record;
  return createDocumentActions(
    record,
    {
      canArchive: props.canArchive,
      canDownload: props.canDownload,
      canEdit: props.canEdit,
      canPreview: props.canPreview,
      canPublish: props.canPublish,
      canRemove: props.canRemove,
      canSetPermission: props.canSetPermission,
      canShare: props.canShare,
    },
    t,
  ).map((item) => ({ ...item, run: () => runAction(item.key) }));
});

function runAction(key: string) {
  const record = props.record;
  switch (key) {
    case 'download': {
      emit('download', record);
      return;
    }
    case 'edit': {
      emit('edit', record);
      return;
    }
    case 'knowledge': {
      emit('knowledge', record);
      return;
    }
    case 'permission': {
      emit('permission', record);
      return;
    }
    case 'preview': {
      emit('preview', record);
      return;
    }
    case 'remove': {
      emit('remove', record);
      return;
    }
    case 'share': {
      emit('share', record);
      return;
    }
    case 'status': {
      emit('status', record);
      return;
    }
    default: {
      return;
    }
  }
}

const containerRef = ref<HTMLElement>();
const { hiddenKeys } = useToolbarOverflow(containerRef);

const visibleActions = computed(() =>
  actions.value.filter((action) => !hiddenKeys.value.includes(action.key)),
);
const overflowActions = computed(() =>
  actions.value.filter((action) => hiddenKeys.value.includes(action.key)),
);

const moreMenuItems = computed(() =>
  overflowActions.value.map((action) => ({
    danger: action.danger,
    icon: h(action.icon),
    key: action.key,
    label: action.label,
  })),
);

function handleMoreClick({ key }: { key: number | string }) {
  const action = actions.value.find((item) => item.key === key);
  if (!action) {
    return;
  }
  // 下拉菜单里没有 Popconfirm 承载，删除改用 Modal 二次确认。
  if (action.key === 'remove') {
    Modal.confirm({
      title: t('pages.document.list.confirmRemove'),
      okType: 'danger',
      onOk: () => action.run(),
    });
    return;
  }
  action.run();
}
</script>

<template>
  <div
    ref="containerRef"
    class="flex min-w-0 items-center gap-1 overflow-hidden"
  >
    <template v-for="action in visibleActions" :key="action.key">
      <Popconfirm
        v-if="action.key === 'remove'"
        :title="$t('pages.document.list.confirmRemove')"
        @confirm="action.run()"
      >
        <Button
          danger
          size="small"
          type="link"
          :data-toolbar-key="action.key"
          :icon="h(action.icon)"
        >
          {{ action.label }}
        </Button>
      </Popconfirm>
      <Button
        v-else
        size="small"
        type="link"
        :danger="action.danger"
        :icon="h(action.icon)"
        :data-toolbar-key="action.key"
        @click="action.run()"
      >
        {{ action.label }}
      </Button>
    </template>
    <span v-if="overflowActions.length" class="ml-auto shrink-0">
      <Dropdown
        :menu="{ items: moreMenuItems, onClick: handleMoreClick }"
        :trigger="['click']"
      >
        <Button size="small" type="link" :icon="h(MoreOutlined)">
          {{ $t('pages.common.more') }}
        </Button>
      </Dropdown>
    </span>
  </div>
</template>
