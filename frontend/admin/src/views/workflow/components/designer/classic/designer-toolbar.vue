<script setup lang="ts">
import {
  DeleteOutlined,
  DownloadOutlined,
  ExpandOutlined,
  PictureOutlined,
  RedoOutlined,
  SaveOutlined,
  UndoOutlined,
  ZoomInOutlined,
  ZoomOutOutlined,
} from '@antdv-next/icons';
import { Button, Tooltip } from 'antdv-next';

defineOptions({ name: 'DesignerToolbar' });

withDefaults(
  defineProps<{
    /** 当前步骤索引（仅 1=流程设计 时显示工具栏） */
    activeStep: number;
    disabled?: boolean;
    /** 底层 LogicFlow 实例（仅用于透出给 toolbar-extra 插槽） */
    lf?: any;
    /** 仅画布模式（无基础信息页时，工具栏内提供保存按钮） */
    onlyDesignShow?: boolean;
  }>(),
  { disabled: false, lf: null, onlyDesignShow: false },
);

const emit = defineEmits<{
  (e: 'clear'): void;
  (e: 'downloadImage'): void;
  (e: 'downloadJson'): void;
  (e: 'fitView'): void;
  (e: 'redo'): void;
  (e: 'save'): void;
  (e: 'undo'): void;
  (e: 'zoomIn'): void;
  (e: 'zoomOut'): void;
}>();

const groups = [
  [
    { tip: '缩小', icon: ZoomOutOutlined, action: () => emit('zoomOut') },
    { tip: '自适应', icon: ExpandOutlined, action: () => emit('fitView') },
    { tip: '放大', icon: ZoomInOutlined, action: () => emit('zoomIn') },
  ],
  [
    { tip: '撤销', icon: UndoOutlined, action: () => emit('undo') },
    { tip: '重做', icon: RedoOutlined, action: () => emit('redo') },
    { tip: '清空', icon: DeleteOutlined, action: () => emit('clear') },
  ],
  [
    {
      tip: '下载图片',
      icon: PictureOutlined,
      action: () => emit('downloadImage'),
    },
    {
      tip: '下载JSON',
      icon: DownloadOutlined,
      action: () => emit('downloadJson'),
    },
  ],
];
</script>

<template>
  <div
    v-if="activeStep === 1"
    class="flex shrink-0 items-center justify-end gap-3 px-2 py-1"
  >
    <span
      v-for="(group, gi) in groups"
      :key="gi"
      class="flex items-center gap-1"
    >
      <Tooltip v-for="(item, ii) in group" :key="ii" :title="item.tip">
        <Button size="small" :disabled="disabled" @click="item.action()">
          <template #icon><component :is="item.icon" /></template>
        </Button>
      </Tooltip>
    </span>
    <Tooltip v-if="onlyDesignShow && !disabled" title="保存">
      <Button size="small" type="primary" @click="emit('save')">
        <template #icon><SaveOutlined /></template>
      </Button>
    </Tooltip>
    <slot name="toolbar-extra" :lf="lf" :disabled="disabled" />
  </div>
</template>
