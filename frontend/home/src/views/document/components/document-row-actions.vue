<script setup lang="ts">
import type { DocumentItem } from '@mud/contracts/document';

import {
  DeleteOutlined,
  DownloadOutlined,
  EditOutlined,
  EyeOutlined,
  ShareAltOutlined,
  StarFilled,
  StarOutlined,
} from '@antdv-next/icons';
import { Button, Space, Tooltip } from 'antdv-next';

const props = defineProps<{
  record: DocumentItem;
}>();

const emit = defineEmits<{
  delete: [];
  download: [];
  edit: [];
  favorite: [];
  preview: [];
  share: [];
}>();

/**
 * 行级动作集合由后端按当前用户功能码逐行求值（契约 DocumentVo.allowedActions），
 * 前端不再叠加本地权限码；字段缺失时按不可操作处理。
 */
function can(action: NonNullable<DocumentItem['allowedActions']>[number]) {
  return props.record.allowedActions?.includes(action) ?? false;
}
</script>

<template>
  <Space :size="0" wrap>
    <Tooltip v-if="can('view')" :title="$t('pages.common.preview')">
      <Button type="link" @click="emit('preview')">
        <template #icon><EyeOutlined /></template>
      </Button>
    </Tooltip>
    <Tooltip v-if="can('download')" :title="$t('pages.common.download')">
      <Button type="link" @click="emit('download')">
        <template #icon><DownloadOutlined /></template>
      </Button>
    </Tooltip>
    <Tooltip
      v-if="can('share')"
      :title="$t('pages.home.document.browser.share')"
    >
      <Button type="link" @click="emit('share')">
        <template #icon><ShareAltOutlined /></template>
      </Button>
    </Tooltip>
    <Tooltip
      v-if="can('edit')"
      :title="$t('pages.home.document.browser.editName')"
    >
      <Button type="link" @click="emit('edit')">
        <template #icon><EditOutlined /></template>
      </Button>
    </Tooltip>
    <Tooltip
      :title="
        props.record.favorite
          ? $t('pages.home.document.browser.favoriteRemove')
          : $t('pages.home.document.browser.favoriteAdd')
      "
    >
      <Button
        data-testid="favorite-toggle"
        type="link"
        @click="emit('favorite')"
      >
        <template #icon>
          <StarFilled v-if="props.record.favorite" class="text-amber-500" />
          <StarOutlined v-else />
        </template>
      </Button>
    </Tooltip>
    <Tooltip v-if="can('delete')" :title="$t('pages.common.delete')">
      <Button danger type="link" @click="emit('delete')">
        <template #icon><DeleteOutlined /></template>
      </Button>
    </Tooltip>
  </Space>
</template>
