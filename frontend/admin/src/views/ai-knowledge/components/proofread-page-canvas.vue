<script setup lang="ts">
import type { ProofreadBox } from './proofread-box-utils';
import type { ProofreadDraftLine } from './proofread-editor-model';

import { computed, onBeforeUnmount, ref, watch } from 'vue';

import { useMudI18n } from '@mud/ui/locales';

import { boxToStyleString, pixelRectToBox } from './proofread-box-utils';

const props = withDefaults(
  defineProps<{
    drawMode?: boolean;
    imageUrl?: null | string;
    items: ProofreadDraftLine[];
    lowConfidenceThreshold?: number;
    pageHeight: number;
    pageWidth: number;
    selectedKey?: null | string;
    zoom?: number;
  }>(),
  {
    drawMode: false,
    imageUrl: null,
    lowConfidenceThreshold: 0.6,
    selectedKey: null,
    zoom: 1,
  },
);

const emit = defineEmits<{
  drawBox: [box: ProofreadBox];
  moveBox: [box: ProofreadBox, key: string];
  select: [key: string];
}>();

const { t } = useMudI18n();

const rootRef = ref<HTMLElement | null>(null);
const imageRef = ref<HTMLImageElement | null>(null);
const dragging = ref(false);
const movingKey = ref<null | string>(null);
const startPoint = ref({ x: 0, y: 0 });
const tempBox = ref<null | ProofreadBox>(null);

const lowConfidence = computed(() => props.lowConfidenceThreshold);

function eventPoint(event: MouseEvent) {
  const rect = imageRef.value?.getBoundingClientRect();
  if (!rect) {
    return null;
  }
  return {
    imageRect: { height: rect.height, width: rect.width },
    x: event.clientX - rect.left,
    y: event.clientY - rect.top,
  };
}

function startDraw(event: MouseEvent) {
  if (!props.drawMode) {
    return;
  }
  const point = eventPoint(event);
  if (!point) {
    return;
  }
  dragging.value = true;
  startPoint.value = { x: point.x, y: point.y };
  tempBox.value = { bottom: 0, left: 0, right: 0, top: 0 };
  window.addEventListener('mousemove', onDrawing);
  window.addEventListener('mouseup', finishDraw, { once: true });
}

function onDrawing(event: MouseEvent) {
  const point = eventPoint(event);
  if (!point || !dragging.value) {
    return;
  }
  const rect = {
    height: Math.abs(point.y - startPoint.value.y),
    width: Math.abs(point.x - startPoint.value.x),
    x: Math.min(point.x, startPoint.value.x),
    y: Math.min(point.y, startPoint.value.y),
  };
  tempBox.value = pixelRectToBox(
    rect,
    point.imageRect,
    props.pageWidth,
    props.pageHeight,
  );
}

function finishDraw() {
  window.removeEventListener('mousemove', onDrawing);
  window.removeEventListener('mouseup', finishDraw);
  dragging.value = false;
  if (
    tempBox.value &&
    tempBox.value.right - tempBox.value.left > 2 &&
    tempBox.value.bottom - tempBox.value.top > 2
  ) {
    emit('drawBox', tempBox.value);
  }
  tempBox.value = null;
}

/** 拖拽中的全局监听清理：组件卸载或新拖拽开始时必须解绑 */
let disposeMove: (() => void) | null = null;

function cleanupMove() {
  disposeMove?.();
  disposeMove = null;
}

function startMove(event: MouseEvent, item: ProofreadDraftLine) {
  if (props.drawMode || !item.box) {
    return;
  }
  event.preventDefault();
  const point = eventPoint(event);
  if (!point) {
    return;
  }
  cleanupMove();
  movingKey.value = item.clientKey;
  startPoint.value = { x: point.x, y: point.y };
  const origin = { ...item.box };
  const onMove = (moved: MouseEvent) => {
    const current = eventPoint(moved);
    if (!current) {
      return;
    }
    const scaleX = props.pageWidth / current.imageRect.width;
    const scaleY = props.pageHeight / current.imageRect.height;
    const dx = (current.x - startPoint.value.x) * scaleX;
    const dy = (current.y - startPoint.value.y) * scaleY;
    const width = origin.right - origin.left;
    const height = origin.bottom - origin.top;
    const left = Math.min(
      Math.max(origin.left + dx, 0),
      props.pageWidth - width,
    );
    const top = Math.min(
      Math.max(origin.top + dy, 0),
      props.pageHeight - height,
    );
    tempBox.value = {
      bottom: top + height,
      left,
      right: left + width,
      top,
    };
  };
  const onUp = () => {
    cleanupMove();
    if (tempBox.value) {
      emit('moveBox', tempBox.value, movingKey.value ?? '');
    }
    movingKey.value = null;
    tempBox.value = null;
  };
  disposeMove = () => {
    window.removeEventListener('mousemove', onMove);
    window.removeEventListener('mouseup', onUp);
  };
  window.addEventListener('mousemove', onMove);
  window.addEventListener('mouseup', onUp);
}

onBeforeUnmount(() => {
  window.removeEventListener('mousemove', onDrawing);
  window.removeEventListener('mouseup', finishDraw);
  cleanupMove();
  dragging.value = false;
  movingKey.value = null;
  tempBox.value = null;
});

/** 页图显示宽度 = 显示 pt 宽 × 缩放；高度由图片等比自适应 */
function imageStyle() {
  const width = Math.max(1, Math.round(props.pageWidth * props.zoom));
  return { width: `${width}px` };
}

function styleOf(item: ProofreadDraftLine) {
  if (!item.box) {
    return null;
  }
  return boxToStyleString(item.box, props.pageWidth, props.pageHeight);
}

function classNameOf(item: ProofreadDraftLine) {
  return [
    'proofread-line-box',
    item.origin === 'manual' ? 'is-manual' : '',
    item.modified ? 'is-modified' : '',
    item.needsReview ? 'is-review' : '',
    item.score != null && item.score < lowConfidence.value ? 'is-low' : '',
    item.clientKey === props.selectedKey ? 'is-selected' : '',
  ]
    .filter(Boolean)
    .join(' ');
}

watch(
  () => props.selectedKey,
  (key) => {
    if (!key) {
      return;
    }
    // 仅在本画布内查找：右侧文本列表复用同一 data-client-key，全局查询会误命中
    rootRef.value
      ?.querySelector(`[data-client-key="${CSS.escape(key)}"]`)
      ?.scrollIntoView({ block: 'nearest' });
  },
);
</script>

<template>
  <div ref="rootRef" class="proofread-canvas">
    <div v-if="imageUrl" ref="imageRef" class="proofread-canvas-frame">
      <img
        :src="imageUrl"
        alt=""
        class="proofread-page-image"
        :style="imageStyle()"
        @mousedown.prevent="startDraw"
      />
      <div
        v-for="item in items"
        v-show="styleOf(item)"
        :key="item.clientKey"
        :class="classNameOf(item)"
        :data-client-key="item.clientKey"
        :style="styleOf(item) ?? undefined"
        @mousedown="startMove($event, item)"
        @click.stop="emit('select', item.clientKey)"
      >
        <span class="proofread-line-index">{{
          item.score?.toFixed(2) ?? ''
        }}</span>
      </div>
      <div
        v-if="tempBox"
        class="proofread-line-box is-temp"
        :style="boxToStyleString(tempBox, pageWidth, pageHeight)"
      />
      <div v-if="drawMode" class="proofread-draw-hint">
        {{ t('pages.ai.knowledge.proofread.drawHint') }}
      </div>
    </div>
    <div v-else class="proofread-canvas-empty">
      {{ t('pages.ai.knowledge.proofread.imageLoadFailed') }}
    </div>
  </div>
</template>

<style scoped>
.proofread-canvas {
  min-height: 0;
  padding: 12px;
  overflow: auto;
}

.proofread-canvas-frame {
  position: relative;
  width: fit-content;
  margin: 0 auto;
}

.proofread-page-image {
  display: block;
  max-width: none;
  user-select: none;
  background: #fff;
  border-radius: 6px;
  box-shadow:
    0 10px 28px rgb(15 23 42 / 12%),
    0 1px 4px rgb(15 23 42 / 8%);
}

.proofread-line-box {
  position: absolute;
  cursor: pointer;
  background: rgb(148 163 184 / 6%);
  border: 1px solid rgb(148 163 184 / 60%);
  border-radius: 2px;
  transition:
    border-color 0.16s ease,
    background 0.16s ease,
    box-shadow 0.16s ease;
}

.proofread-line-box:hover {
  background: rgb(59 130 246 / 10%);
  border-color: rgb(59 130 246 / 70%);
}

.proofread-line-box.is-low {
  background: rgb(245 158 11 / 8%);
  border: 1px dashed #f59e0b;
}

.proofread-line-box.is-modified {
  background: rgb(34 197 94 / 8%);
  border-color: #22c55e;
}

.proofread-line-box.is-manual {
  background: rgb(147 51 234 / 8%);
  border-color: #9333ea;
}

.proofread-line-box.is-review {
  border-color: #eab308;
}

.proofread-line-box.is-selected {
  background: rgb(37 99 235 / 12%);
  border: 2px solid #2563eb;
  box-shadow: 0 0 0 3px rgb(37 99 235 / 18%);
}

.proofread-line-box.is-temp {
  background: rgb(37 99 235 / 12%);
  border: 1px dashed #2563eb;
}

.proofread-line-index {
  position: absolute;
  top: -18px;
  right: 0;
  padding: 0 4px;
  font-size: 10px;
  line-height: 15px;
  color: var(--ant-color-text-secondary);
  background: var(--ant-color-bg-container);
  border: 1px solid var(--ant-color-border);
  border-radius: 4px;
  box-shadow: 0 1px 2px rgb(0 0 0 / 10%);
}

.proofread-draw-hint {
  position: absolute;
  top: 10px;
  left: 50%;
  padding: 4px 12px;
  font-size: 12px;
  font-weight: 500;
  color: #fff;
  pointer-events: none;
  background: linear-gradient(135deg, #3b82f6 0%, #6366f1 100%);
  border-radius: 999px;
  box-shadow: 0 4px 12px rgb(59 130 246 / 35%);
  transform: translateX(-50%);
}

.proofread-canvas-empty {
  display: flex;
  align-items: center;
  justify-content: center;
  height: 100%;
  min-height: 160px;
  margin: 12px;
  font-size: 13px;
  color: var(--ant-color-text-quaternary);
  background: var(--ant-color-bg-container);
  border: 1px dashed var(--ant-color-border);
  border-radius: 12px;
}
</style>
