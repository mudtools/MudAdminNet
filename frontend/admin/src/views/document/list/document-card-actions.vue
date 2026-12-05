<script setup lang="ts">
import type { DocumentItem } from '@/api/document/model';

import type { Component } from 'vue';

import { computed, h, ref } from 'vue';

import {
  DeleteOutlined,
  DownloadOutlined,
  EditOutlined,
  EyeOutlined,
  ImportOutlined,
  InboxOutlined,
  MoreOutlined,
  SafetyCertificateOutlined,
  SendOutlined,
  ShareAltOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Button, Dropdown, Modal, Popconfirm } from 'antdv-next';

import { useToolbarOverflow } from './use-toolbar-overflow';

defineOptions({ name: 'DocumentCardActions' });

const props = defineProps<{
  allowedActions?: string[];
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
 * 卡片操作按用户优先级排序：查看类主操作在前，管理类次操作居中，删除最后。
 * 超出卡片宽度的操作由 useToolbarOverflow 收纳进「更多」下拉。
 */
const actions = computed<CardAction[]>(() => {
  const record = props.record;
  const allowed = (action: string) =>
    props.allowedActions?.includes(action) ?? true;
  const items: CardAction[] = [];
  if (props.canPreview && allowed('view')) {
    items.push({
      icon: EyeOutlined,
      key: 'preview',
      label: t('pages.common.preview'),
      run: () => emit('preview', record),
    });
  }
  if (props.canDownload && allowed('download')) {
    items.push({
      icon: DownloadOutlined,
      key: 'download',
      label: t('pages.common.download'),
      run: () => emit('download', record),
    });
  }
  if (props.canEdit && allowed('edit')) {
    items.push({
      icon: EditOutlined,
      key: 'edit',
      label: t('pages.common.edit'),
      run: () => emit('edit', record),
    });
  }
  const canChangeStatus =
    record.status === 'Published'
      ? props.canArchive && allowed('archive')
      : props.canPublish && allowed('publish');
  if (canChangeStatus) {
    items.push({
      icon: record.status === 'Published' ? InboxOutlined : SendOutlined,
      key: 'status',
      label:
        record.status === 'Draft'
          ? t('pages.document.list.publish')
          : record.status === 'Archived'
            ? t('pages.document.list.republish')
            : t('pages.document.list.archive'),
      run: () => emit('status', record),
    });
  }
  if (props.canShare && allowed('share')) {
    items.push({
      icon: ShareAltOutlined,
      key: 'share',
      label: t('pages.document.list.share'),
      run: () => emit('share', record),
    });
  }
  if (props.canSetPermission && allowed('grant')) {
    items.push({
      icon: SafetyCertificateOutlined,
      key: 'permission',
      label: t('pages.document.list.permission'),
      run: () => emit('permission', record),
    });
  }
  if (props.canEdit && allowed('edit')) {
    items.push({
      icon: ImportOutlined,
      key: 'knowledge',
      label: t('pages.document.list.knowledgeImport'),
      run: () => emit('knowledge', record),
    });
  }
  if (props.canRemove && allowed('delete')) {
    items.push({
      danger: true,
      icon: DeleteOutlined,
      key: 'remove',
      label: t('pages.common.delete'),
      run: () => emit('remove', record),
    });
  }
  return items;
});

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
