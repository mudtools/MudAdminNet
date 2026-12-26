<script lang="ts" setup>
import type { AiWorkflowNode } from '@mud/contracts/ai';

import type { WorkflowEditorApi } from '../../composables/workflow-editor-types';

import { computed, onBeforeUnmount, onMounted, ref } from 'vue';
import { useI18n } from 'vue-i18n';

import { DeleteOutlined, PartitionOutlined } from '@antdv-next/icons';
import { Tooltip } from 'antdv-next';

import OrchestrationNodeCard from './orchestration-node-card.vue';
import OrchestrationToolbar from './orchestration-toolbar.vue';
import { nodeOutputPort, useCanvasViewport } from './use-canvas-viewport';
import {
  deleteWorkflowSelection,
  duplicateWorkflowNode,
} from './workflow-canvas-ops';
import { getEdgePath } from './workflow-graph-model';
import { edgeVisual, NODE_HEIGHT, NODE_WIDTH } from './workflow-node-style';

defineOptions({ name: 'OrchestrationCanvas' });

const props = withDefaults(
  defineProps<{
    canRedo?: boolean;
    canUndo?: boolean;
    editor: WorkflowEditorApi;
  }>(),
  {
    canRedo: false,
    canUndo: false,
  },
);

const emit = defineEmits<{ redo: []; undo: [] }>();

const { t } = useI18n();
const uid = `orch-canvas-${Math.random().toString(36).slice(2, 8)}`;
const containerRef = ref<HTMLDivElement>();
const insertMenu = ref<null | { nodeId: string; x: number; y: number }>(null);

const view = useCanvasViewport(containerRef, props.editor, t);

const hasSelection = computed(
  () =>
    props.editor.selectedEdgeIndex.value >= 0 ||
    Boolean(props.editor.selectedNode.value),
);

const issueCountByNode = computed(() => {
  const map = new Map<string, number>();
  for (const issue of props.editor.issues.value) {
    if (issue.nodeId) {
      map.set(issue.nodeId, (map.get(issue.nodeId) ?? 0) + 1);
    }
  }
  return map;
});

const edgeViews = computed(() =>
  view.edges.value
    .map((edge, index) => {
      const from = view.positions.value[edge.from];
      const to = view.positions.value[edge.to];
      if (!from || !to) {
        return null;
      }
      const x1 = from.x + NODE_WIDTH;
      const y1 = nodeOutputPort(from).y;
      const x2 = to.x;
      const y2 = nodeOutputPort(to).y;
      const selected = props.editor.selectedEdgeIndex.value === index;
      const visual = edgeVisual(edge.kind, selected);
      const rawLabel =
        edge.kind === 'branch'
          ? edge.condition?.trim() || t('pages.ai.agent.orchDefaultBranch')
          : edge.kind !== 'sequential'
            ? t(
                `pages.ai.agent.edgeKind${edge.kind === 'fan_out' ? 'FanOut' : 'FanIn'}`,
              )
            : '';
      return {
        color: visual.color,
        dash: visual.dash,
        index,
        label: rawLabel.length > 26 ? `${rawLabel.slice(0, 26)}…` : rawLabel,
        marker: `${uid}-${visual.marker}`,
        mx: (x1 + x2) / 2,
        my: (y1 + y2) / 2,
        path: getEdgePath(x1, y1, x2, y2),
        selected,
      };
    })
    .filter((item): item is NonNullable<typeof item> => item !== null),
);

const tempConnectPath = computed(() => {
  const active = view.connecting.value;
  const from = active ? view.positions.value[active.from] : undefined;
  if (!from || !active) {
    return '';
  }
  const start = nodeOutputPort(from);
  return getEdgePath(start.x, start.y, active.x, active.y);
});

function openInsertMenu(node: AiWorkflowNode) {
  const pos = view.positions.value[node.nodeId];
  if (!pos) {
    return;
  }
  const screen = view.toScreenPoint(
    { x: pos.x + NODE_WIDTH / 2, y: pos.y },
    NODE_HEIGHT + 14,
  );
  insertMenu.value = { nodeId: node.nodeId, x: screen.x, y: screen.y };
}

function insertChild(type: string) {
  if (insertMenu.value) {
    props.editor.addNode(type, undefined, insertMenu.value.nodeId);
  }
  insertMenu.value = null;
}

function removeNode(node: AiWorkflowNode) {
  // Begin 为流程入口不可删除，与工具栏/快捷键的删除规则保持一致
  if (node.type === 'Begin') {
    return;
  }
  props.editor.removeNode(node.nodeId);
}

function duplicateNode(node: AiWorkflowNode) {
  duplicateWorkflowNode(props.editor, node);
}

let observer: ResizeObserver | undefined;

onMounted(() => {
  view.syncViewportSize();
  requestAnimationFrame(view.fitView);
  const element = containerRef.value;
  if (typeof ResizeObserver !== 'undefined' && element) {
    observer = new ResizeObserver((entries) => {
      const rect = entries[0]?.contentRect;
      if (rect) {
        view.setViewportSize(rect.width, rect.height);
      }
    });
    observer.observe(element);
  }
});

onBeforeUnmount(() => {
  view.dispose();
  observer?.disconnect();
});

defineExpose({
  autoLayoutAndFit: () => {
    view.autoLayoutAndFit();
  },
  centerNode: view.centerNode,
  fitView: view.fitView,
  zoomIn: () => view.setZoomAt(view.zoom.value * 1.2),
  zoomOut: () => view.setZoomAt(view.zoom.value / 1.2),
});
</script>

<template>
  <div
    ref="containerRef"
    class="relative h-full min-h-0 w-full overflow-hidden rounded-lg border select-none"
    :style="{
      backgroundColor:
        'color-mix(in srgb, var(--ant-color-bg-layout) 65%, var(--ant-color-border) 35%)',
      backgroundImage:
        'radial-gradient(circle, var(--ant-color-border) 1.2px, transparent 1.4px)',
      backgroundSize: `${20 * view.zoom.value}px ${20 * view.zoom.value}px`,
      backgroundPosition: `${view.pan.x}px ${view.pan.y}px`,
    }"
    @dragover.prevent
    @drop="view.onDrop"
    @pointerdown="view.startPan($event)"
    @wheel="view.onWheel"
  >
    <div
      class="pointer-events-none absolute top-0 left-0 origin-top-left will-change-transform"
      :style="{
        transform: `translate(${view.pan.x}px, ${view.pan.y}px) scale(${view.zoom.value})`,
      }"
    >
      <svg
        class="pointer-events-none absolute overflow-visible"
        height="1"
        width="1"
      >
        <defs>
          <marker
            :id="`${uid}-default`"
            markerHeight="8"
            markerUnits="userSpaceOnUse"
            markerWidth="10"
            orient="auto"
            refX="9"
            refY="4"
          >
            <path d="M0,0 L10,4 L0,8 Z" fill="#94a3b8" />
          </marker>
          <marker
            :id="`${uid}-branch`"
            markerHeight="8"
            markerUnits="userSpaceOnUse"
            markerWidth="10"
            orient="auto"
            refX="9"
            refY="4"
          >
            <path d="M0,0 L10,4 L0,8 Z" fill="#9333ea" />
          </marker>
          <marker
            :id="`${uid}-parallel`"
            markerHeight="8"
            markerUnits="userSpaceOnUse"
            markerWidth="10"
            orient="auto"
            refX="9"
            refY="4"
          >
            <path d="M0,0 L10,4 L0,8 Z" fill="#0284c7" />
          </marker>
          <marker
            :id="`${uid}-selected`"
            markerHeight="8"
            markerUnits="userSpaceOnUse"
            markerWidth="10"
            orient="auto"
            refX="9"
            refY="4"
          >
            <path d="M0,0 L10,4 L0,8 Z" fill="#1677ff" />
          </marker>
        </defs>
        <path
          d="M -10000 -10000 H 10000 V 10000 H -10000 Z"
          fill="transparent"
          style="pointer-events: all"
          class="pointer-events-auto cursor-grab active:cursor-grabbing"
        />
        <template v-for="item in edgeViews" :key="`edge-${item.index}`">
          <path
            class="pointer-events-none"
            :d="item.path"
            fill="none"
            :stroke="item.selected ? '#1677ff' : item.color"
            :stroke-dasharray="item.dash"
            :stroke-width="item.selected ? 2.6 : 2"
            :marker-end="`url(#${item.marker})`"
          />
          <path
            :d="item.path"
            class="cursor-pointer"
            style="pointer-events: stroke"
            fill="none"
            stroke="transparent"
            stroke-width="16"
            @click.stop="editor.selectEdge(item.index)"
            @pointerdown.stop
          />
        </template>
        <path
          v-if="tempConnectPath"
          :d="tempConnectPath"
          fill="none"
          stroke="#1677ff"
          stroke-dasharray="5 4"
          stroke-width="2"
        />
      </svg>

      <div
        v-for="item in edgeViews"
        v-show="item.label || item.selected"
        :key="`label-${item.index}`"
        class="pointer-events-auto absolute flex items-center gap-1"
        :style="{
          left: `${item.mx}px`,
          top: `${item.my}px`,
          transform: 'translate(-50%, -50%)',
        }"
      >
        <button
          type="button"
          class="bg-card max-w-[190px] cursor-pointer truncate rounded-full border px-2 py-0.5 text-[10px] shadow-2xs"
          :class="
            item.selected
              ? 'border-primary text-primary ring-primary/30 ring-1'
              : 'border-border text-muted-foreground hover:border-primary/50'
          "
          :title="item.label"
          @click.stop="editor.selectEdge(item.index)"
          @pointerdown.stop
        >
          {{ item.label || t('pages.ai.agent.edgeKindSequential') }}
        </button>
        <Tooltip v-if="item.selected">
          <template #title>{{ t('pages.ai.agent.edgeRemove') }}</template>
          <button
            type="button"
            class="bg-card inline-flex size-4 cursor-pointer items-center justify-center rounded-full text-red-500 transition-colors hover:bg-red-500 hover:text-white"
            @click.stop="editor.removeEdge(item.index)"
            @pointerdown.stop
          >
            <DeleteOutlined class="text-[9px]" />
          </button>
        </Tooltip>
      </div>

      <div
        v-for="node in view.nodes.value"
        :key="node.nodeId"
        :data-node-id="node.nodeId"
        class="pointer-events-auto absolute cursor-grab active:cursor-grabbing"
        :style="{
          left: `${view.positions.value[node.nodeId]?.x ?? 0}px`,
          top: `${view.positions.value[node.nodeId]?.y ?? 0}px`,
          width: `${NODE_WIDTH}px`,
        }"
        @pointerdown.stop="view.startNodeDrag(node, $event)"
      >
        <OrchestrationNodeCard
          :issue-count="issueCountByNode.get(node.nodeId) ?? 0"
          :node="node"
          :selected="
            editor.selectedNodeId.value === node.nodeId ||
            view.connectHoverId.value === node.nodeId
          "
          @connect-start="view.startConnect(node, $event)"
          @duplicate="duplicateNode"
          @insert-after="openInsertMenu"
          @remove="removeNode"
          @select="editor.selectNode"
        />
      </div>
    </div>

    <!-- 画布悬浮 Dock -->
    <OrchestrationToolbar
      class="absolute top-3 right-3 left-3 z-10"
      :can-redo="canRedo"
      :can-undo="canUndo"
      :editor="editor"
      :has-selection="hasSelection"
      :minimap-visible="view.showMinimap.value"
      :zoom="view.zoom.value"
      @auto-layout="view.autoLayoutAndFit()"
      @delete-selected="deleteWorkflowSelection(editor)"
      @fit-view="view.fitView()"
      @focus-node="view.centerNode"
      @redo="emit('redo')"
      @reset-zoom="view.setZoomAt(1)"
      @toggle-minimap="view.toggleMinimap()"
      @undo="emit('undo')"
      @zoom-in="view.setZoomAt(view.zoom.value * 1.2)"
      @zoom-out="view.setZoomAt(view.zoom.value / 1.2)"
    />

    <!-- 空画布提示 -->
    <div
      v-if="view.nodes.value.length === 0"
      class="pointer-events-none absolute inset-0 flex flex-col items-center justify-center gap-2 p-6 text-center"
    >
      <PartitionOutlined class="text-muted-foreground/50 text-4xl" />
      <div class="text-muted-foreground text-sm font-medium">
        {{ t('pages.ai.agent.orchCanvasEmptyTitle') }}
      </div>
      <div class="text-muted-foreground text-xs">
        {{ t('pages.ai.agent.orchConnectHint') }}
      </div>
    </div>

    <!-- 小地图 -->
    <div
      v-if="view.minimap.value && view.showMinimap.value"
      class="bg-card/95 absolute right-3 bottom-3 z-10 rounded-md border p-1 shadow-xs backdrop-blur"
      @pointerdown.stop
    >
      <svg
        :viewBox="view.minimap.value.viewBox"
        height="108"
        width="176"
        class="block cursor-crosshair"
        @click="view.onMinimapClick"
      >
        <rect
          v-for="node in view.nodes.value"
          :key="`mini-${node.nodeId}`"
          :x="view.positions.value[node.nodeId]?.x ?? 0"
          :y="view.positions.value[node.nodeId]?.y ?? 0"
          :width="NODE_WIDTH"
          :height="NODE_HEIGHT"
          rx="16"
          fill="var(--ant-color-primary)"
          fill-opacity="0.25"
        />
        <rect
          :x="view.minimap.value.viewportBox.x"
          :y="view.minimap.value.viewportBox.y"
          :width="view.minimap.value.viewportBox.width"
          :height="view.minimap.value.viewportBox.height"
          fill="var(--ant-color-primary)"
          fill-opacity="0.08"
          stroke="var(--ant-color-primary)"
          stroke-width="6"
        />
      </svg>
    </div>

    <!-- 下游快捷插入面板 -->
    <template v-if="insertMenu">
      <div
        class="fixed inset-0 z-20"
        @click="insertMenu = null"
        @pointerdown="insertMenu = null"
      ></div>
      <div
        class="bg-card absolute z-30 max-h-72 w-56 overflow-y-auto rounded-lg border p-2 shadow-xl"
        :style="{
          left: `${Math.min(Math.max(8, insertMenu.x - 112), view.viewport.width - 232)}px`,
          top: `${Math.min(insertMenu.y, view.viewport.height - 300)}px`,
        }"
        @pointerdown.stop
      >
        <div class="text-muted-foreground px-1.5 pb-1.5 text-xs font-medium">
          {{ t('pages.ai.agent.orchQuickInsertTitle') }}
        </div>
        <div
          v-for="group in editor.categories.value"
          :key="group.category"
          class="mb-1"
        >
          <div class="text-muted-foreground px-1.5 py-1 text-[11px]">
            {{ group.category }}
          </div>
          <button
            v-for="item in group.items"
            :key="item.type"
            type="button"
            class="hover:bg-muted flex w-full items-center gap-2 rounded px-2 py-1.5 text-left text-xs"
            @click.stop="insertChild(item.type)"
          >
            {{ item.displayName }}
            <span class="text-muted-foreground ml-auto font-mono text-[10px]">{{
              item.type
            }}</span>
          </button>
        </div>
      </div>
    </template>
  </div>
</template>
