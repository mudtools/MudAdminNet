import type { AiWorkflowNode } from '@mud/contracts/ai';

import type { Ref } from 'vue';

import type { WorkflowEditorApi } from '../../composables/workflow-editor-types';
import type { Point } from './workflow-graph-model';

import { computed, reactive, ref } from 'vue';

import { resolvePositions } from './workflow-graph-model';
import { NODE_HEIGHT, NODE_WIDTH, PORT_Y_OFFSET } from './workflow-node-style';

export function useCanvasViewport(
  containerRef: Ref<HTMLDivElement | undefined>,
  editor: WorkflowEditorApi,
  t: (key: string) => string,
) {
  const pan = reactive({ x: 40, y: 60 });
  const zoom = ref(1);
  const viewport = reactive({ width: 800, height: 560 });
  const connecting = ref<null | { from: string; x: number; y: number }>(null);
  const connectHoverId = ref('');

  const nodes = computed(() => editor.workflow.value?.nodes ?? []);
  const edges = computed(() => editor.workflow.value?.edges ?? []);
  const positions = computed(() =>
    resolvePositions(nodes.value, edges.value, editor.workflow.value?.layout),
  );

  let cleanupDrag: (() => void) | undefined;

  function clientToWorld(clientX: number, clientY: number): Point {
    const rect = containerRef.value?.getBoundingClientRect();
    return {
      x: (clientX - (rect?.left ?? 0) - pan.x) / zoom.value,
      y: (clientY - (rect?.top ?? 0) - pan.y) / zoom.value,
    };
  }

  function trackWindowDrag(
    onMove: (event: PointerEvent) => void,
    onEnd: (event: PointerEvent) => void,
  ) {
    cleanupDrag?.();
    const move = (event: PointerEvent) => onMove(event);
    const up = (event: PointerEvent) => {
      cleanupDrag?.();
      onEnd(event);
    };
    cleanupDrag = () => {
      window.removeEventListener('pointermove', move);
      window.removeEventListener('pointerup', up);
      cleanupDrag = undefined;
    };
    window.addEventListener('pointermove', move);
    window.addEventListener('pointerup', up);
  }

  function startPan(event: PointerEvent) {
    if (event.button !== 0 && event.button !== 1) {
      return;
    }
    editor.clearSelection();
    const startX = event.clientX;
    const startY = event.clientY;
    const originX = pan.x;
    const originY = pan.y;
    trackWindowDrag(
      (move) => {
        pan.x = originX + (move.clientX - startX);
        pan.y = originY + (move.clientY - startY);
      },
      () => {},
    );
  }

  function startNodeDrag(node: AiWorkflowNode, event: PointerEvent) {
    if (event.button !== 0) {
      return;
    }
    editor.selectNode(node.nodeId);
    const origin = { ...(positions.value[node.nodeId] ?? { x: 0, y: 0 }) };
    const startX = event.clientX;
    const startY = event.clientY;
    trackWindowDrag(
      (move) => {
        editor.setNodePosition(node.nodeId, {
          x: origin.x + (move.clientX - startX) / zoom.value,
          y: origin.y + (move.clientY - startY) / zoom.value,
        });
      },
      () => {},
    );
  }

  function hitTestNode(point: Point): AiWorkflowNode | undefined {
    return [...nodes.value].reverse().find((node) => {
      const pos = positions.value[node.nodeId];
      return (
        pos &&
        point.x >= pos.x - 12 &&
        point.x <= pos.x + NODE_WIDTH + 12 &&
        point.y >= pos.y - 12 &&
        point.y <= pos.y + NODE_HEIGHT + 12
      );
    });
  }

  function startConnect(node: AiWorkflowNode, event: PointerEvent) {
    event.preventDefault();
    const world = clientToWorld(event.clientX, event.clientY);
    connecting.value = { from: node.nodeId, x: world.x, y: world.y };
    trackWindowDrag(
      (move) => {
        const point = clientToWorld(move.clientX, move.clientY);
        connecting.value = { from: node.nodeId, x: point.x, y: point.y };
        connectHoverId.value = hitTestNode(point)?.nodeId ?? '';
      },
      (end) => {
        const target = hitTestNode(clientToWorld(end.clientX, end.clientY));
        if (target && target.nodeId !== node.nodeId) {
          if (!editor.connectNodes(node.nodeId, target.nodeId)) {
            window.message?.warning(t('pages.ai.agent.edgeAddFailed'));
          }
        }
        connecting.value = null;
        connectHoverId.value = '';
      },
    );
  }

  function setZoomAt(nextZoom: number, clientX?: number, clientY?: number) {
    const clamped = Math.min(
      2,
      Math.max(0.25, Math.round(nextZoom * 100) / 100),
    );
    const rect = containerRef.value?.getBoundingClientRect();
    const mx =
      clientX !== undefined && rect ? clientX - rect.left : viewport.width / 2;
    const my =
      clientY !== undefined && rect ? clientY - rect.top : viewport.height / 2;
    const ratio = clamped / zoom.value;
    pan.x = mx - (mx - pan.x) * ratio;
    pan.y = my - (my - pan.y) * ratio;
    zoom.value = clamped;
  }

  function onWheel(event: WheelEvent) {
    event.preventDefault();
    setZoomAt(
      zoom.value * (event.deltaY < 0 ? 1.1 : 1 / 1.1),
      event.clientX,
      event.clientY,
    );
  }

  function onDrop(event: DragEvent) {
    event.preventDefault();
    const type = event.dataTransfer?.getData('application/x-ai-node');
    if (!type) {
      return;
    }
    const world = clientToWorld(event.clientX, event.clientY);
    editor.addNode(type, {
      x: world.x - NODE_WIDTH / 2,
      y: world.y - NODE_HEIGHT / 2,
    });
  }

  function fitView() {
    if (nodes.value.length === 0) {
      pan.x = 40;
      pan.y = 60;
      zoom.value = 1;
      return;
    }
    const list = Object.values(positions.value);
    const minX = Math.min(...list.map((item) => item.x)) - 60;
    const minY = Math.min(...list.map((item) => item.y)) - 60;
    const maxX = Math.max(...list.map((item) => item.x + NODE_WIDTH)) + 60;
    const maxY = Math.max(...list.map((item) => item.y + NODE_HEIGHT)) + 60;
    const nextZoom = Math.min(
      1.2,
      Math.max(
        0.75,
        Math.min(
          viewport.width / (maxX - minX),
          viewport.height / (maxY - minY),
        ),
      ),
    );
    zoom.value = nextZoom;
    pan.x = (viewport.width - (maxX - minX) * nextZoom) / 2 - minX * nextZoom;
    pan.y = (viewport.height - (maxY - minY) * nextZoom) / 2 - minY * nextZoom;
  }

  function centerNode(nodeId: string) {
    const pos = positions.value[nodeId];
    if (!pos) {
      return;
    }
    pan.x = viewport.width / 2 - (pos.x + NODE_WIDTH / 2) * zoom.value;
    pan.y = viewport.height / 2 - (pos.y + NODE_HEIGHT / 2) * zoom.value;
  }

  function autoLayoutAndFit() {
    editor.autoLayout();
    requestAnimationFrame(fitView);
  }

  function toScreenPoint(world: Point, dy = 0) {
    return {
      x: world.x * zoom.value + pan.x,
      y: world.y * zoom.value + pan.y + dy,
    };
  }

  const minimap = computed(() => {
    const list = Object.values(positions.value);
    if (list.length === 0) {
      return null;
    }
    const minX = Math.min(...list.map((item) => item.x)) - 80;
    const minY = Math.min(...list.map((item) => item.y)) - 80;
    const maxX = Math.max(...list.map((item) => item.x + NODE_WIDTH)) + 80;
    const maxY = Math.max(...list.map((item) => item.y + NODE_HEIGHT)) + 80;
    const scale = Math.min(172 / (maxX - minX), 104 / (maxY - minY));
    return {
      minX,
      minY,
      scale,
      viewBox: `${minX} ${minY} ${172 / scale} ${104 / scale}`,
      viewportBox: {
        height: viewport.height / zoom.value,
        width: viewport.width / zoom.value,
        x: -pan.x / zoom.value,
        y: -pan.y / zoom.value,
      },
    };
  });

  const minimapManual = ref<boolean | null>(null);

  const showMinimap = computed(() => {
    if (minimapManual.value !== null) {
      return minimapManual.value;
    }
    const hasOutOfView = nodes.value.some((node) => {
      const pos = positions.value[node.nodeId];
      if (!pos) {
        return false;
      }
      const left = pos.x * zoom.value + pan.x;
      const top = pos.y * zoom.value + pan.y;
      return (
        left < 0 ||
        top < 0 ||
        left + NODE_WIDTH * zoom.value > viewport.width ||
        top + NODE_HEIGHT * zoom.value > viewport.height
      );
    });
    return nodes.value.length > 6 || hasOutOfView;
  });

  function toggleMinimap() {
    minimapManual.value = !showMinimap.value;
  }

  function onMinimapClick(event: MouseEvent) {
    if (!minimap.value) {
      return;
    }
    const box = (event.currentTarget as SVGSVGElement).getBoundingClientRect();
    const world = {
      x:
        minimap.value.minX +
        ((event.clientX - box.left) / box.width) * (172 / minimap.value.scale),
      y:
        minimap.value.minY +
        ((event.clientY - box.top) / box.height) * (104 / minimap.value.scale),
    };
    pan.x = viewport.width / 2 - world.x * zoom.value;
    pan.y = viewport.height / 2 - world.y * zoom.value;
  }

  function syncViewportSize() {
    const rect = containerRef.value?.getBoundingClientRect();
    if (rect && rect.width > 0 && rect.height > 0) {
      viewport.width = rect.width;
      viewport.height = rect.height;
    }
  }

  return {
    autoLayoutAndFit,
    centerNode,
    clientToWorld,
    connectHoverId,
    connecting,
    dispose: () => cleanupDrag?.(),
    edges,
    fitView,
    minimap,
    nodes,
    onDrop,
    onMinimapClick,
    onWheel,
    pan,
    positions,
    showMinimap,
    toggleMinimap,
    setViewportSize: (width: number, height: number) => {
      viewport.width = width;
      viewport.height = height;
    },
    startConnect,
    startNodeDrag,
    startPan,
    syncViewportSize,
    toScreenPoint,
    viewport,
    zoom,
    setZoomAt,
  };
}

export function nodeOutputPort(pos: Point) {
  return { x: pos.x + NODE_WIDTH, y: pos.y + PORT_Y_OFFSET };
}
