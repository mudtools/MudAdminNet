<script setup lang="ts">
import type { DefJson, TreeVo } from '@/api/workflow/designer/model';
import type { ListenerRow } from './property/property-format';

import {
  computed,
  nextTick,
  onMounted,
  onUnmounted,
  reactive,
  ref,
  watch,
} from 'vue';

import { workflowDefinitionInfo } from '@/api/workflow/definition';
import {
  queryDef,
  queryDefById,
  saveDesignerJson,
} from '@/api/workflow/designer';
import { usePreferences } from '@/core/preferences';
import { Alert, Spin } from 'antdv-next';

import { setCanvasDark } from './core/canvas-theme';
import initClassicsData from './core/init-data/initClassicsData.json';
import initMimicData from './core/init-data/initMimicData.json';
import {
  addBetweenNode,
  addGatewayNode,
  gatewayAddNode,
  removeNode,
} from './core/nodes/mimic/mimic';
import {
  getPreviousNodes,
  isClassics,
  isGateWay,
  json2LogicFlowJson,
  logicFlowJsonToWarmFlow,
} from './core/tool';
import { useLogicFlowCanvas } from './core/use-logic-flow-canvas';
import DesignerHeader from './designer-header.vue';
import DesignerToolbar from './designer-toolbar.vue';
import DiagramSidebar from './diagram-sidebar.vue';
import EdgeTooltip from './mimic/edge-tooltip.vue';
import { setupMimicNodeView } from './mimic/register';
import BaseInfo from './property/base-info.vue';
import {
  joinListenerPath,
  joinListenerType,
  parseListenerRows,
} from './property/property-format';
import PropertySetting from './property/property-setting.vue';

defineOptions({ name: 'FlowDesigner' });

const props = withDefaults(
  defineProps<{
    definitionId?: null | string;
    disabled?: boolean;
    /** 仅画布模式（无基础信息步骤） */
    onlyDesignShow?: boolean;
    showGrid?: boolean;
  }>(),
  {
    definitionId: null,
    disabled: false,
    onlyDesignShow: false,
    showGrid: true,
  },
);

const emit = defineEmits<{
  (e: 'close'): void;
  (e: 'saved', payload: { id: null | string; json: string }): void;
}>();

setupMimicNodeView();

const { isDark } = usePreferences();
watch(isDark, (v) => setCanvasDark(v), { immediate: true });

const disabled = ref(props.disabled);
const loading = ref(false);
const isEmpty = ref(false);
const activeStep = ref(0);
const logicJson = ref<Record<string, any>>({});
const defData = ref<DefJson | null>(null);
const categoryList = ref<TreeVo[]>([]);
const formPathList = ref<TreeVo[]>([]);
const sidebarVisible = ref(false);
const saving = ref(false);

const baseForm = reactive<Record<string, any>>({
  flowCode: '',
  flowName: '',
  modelValue: 'CLASSICS',
  categoryId: undefined,
  formCustom: 'N',
  formPath: '',
  formKey: '',
  listenerRows: [] as ListenerRow[],
  definitionId: props.definitionId ?? '',
});
const baseInfoRef = ref<InstanceType<typeof BaseInfo>>();

const containerRef = ref<HTMLElement>();
const propertyRef = ref<InstanceType<typeof PropertySetting>>();
const nodeClick = ref<any>(null);
const nodes = ref<any[]>([]);
const skips = ref<any[]>([]);
const skipConditionShow = ref(true);
const tooltipVisible = ref(false);
const tooltipPosition = ref({ x: 0, y: 0 });
const tooltipEdge = ref<Record<string, any>>({});

const flowName = computed(
  () => baseForm.flowName || logicJson.value.flowName || '',
);

function refreshGraph() {
  const graph = lf.value?.getGraphData();
  nodes.value = graph?.nodes ?? [];
  skips.value = graph?.edges ?? [];
}

function openProperty(data: any) {
  nodeClick.value = data;
  refreshGraph();
  nextTick(() => propertyRef.value?.show());
}

function getBaseInfo() {
  if (props.onlyDesignShow) return;
  logicJson.value = {
    ...logicJson.value,
    flowCode: baseForm.flowCode,
    flowName: baseForm.flowName,
    modelValue: baseForm.modelValue,
    category: baseForm.categoryId,
    formCustom: baseForm.formCustom,
    formPath: baseForm.formPath,
    listenerType: joinListenerType(baseForm.listenerRows),
    listenerPath: joinListenerPath(baseForm.listenerRows),
  };
}

function getFlowJson(): string {
  getBaseInfo();
  if (lf.value) {
    const graph = lf.value.getGraphData();
    logicJson.value.nodes = graph.nodes;
    logicJson.value.edges = graph.edges;
  }
  logicJson.value.id = props.definitionId;
  return logicFlowJsonToWarmFlow(logicJson.value);
}

function initEvent() {
  const { eventCenter } = lf.value.graphModel;
  if (isClassics(logicJson.value.modelValue)) {
    eventCenter.on('node:click', ({ data }: any) => openProperty(data));
    eventCenter.on('edge:click', ({ data }: any) => {
      const source = lf.value.getNodeModelById(data.sourceNodeId);
      skipConditionShow.value = ['serial', 'inclusive'].includes(source?.type);
      openProperty(data);
    });
  } else {
    eventCenter.on('update:nodeName', (data: any) => {
      if (disabled.value) return;
      lf.value.updateText(data.id, data.nodeName);
      lf.value.setProperties(data.id, { nodeName: data.nodeName });
    });
    eventCenter.on('node:click', ({ data }: any) => {
      if (isGateWay(data.type) && !disabled.value) {
        gatewayAddNode(lf.value, lf.value.getNodeModelById(data.id));
        refreshGraph();
      }
    });
    eventCenter.on('edit:node', (args: any) => {
      if (args.click) openProperty(lf.value.getNodeModelById(args.id));
    });
    eventCenter.on('delete:node', (args: any) => {
      if (disabled.value) return;
      removeNode(lf.value, lf.value.getNodeModelById(args.id));
      refreshGraph();
    });
    eventCenter.on('show:EdgeSetting', (args: any) => {
      const edge = lf.value.getEdgeModelById(args.id);
      const source = lf.value.getNodeModelById(edge.sourceNodeId);
      skipConditionShow.value = ['serial', 'inclusive'].includes(source?.type);
      openProperty(edge);
    });
    eventCenter.on('show:EdgeTooltip', (args: any) => {
      if (disabled.value) return;
      tooltipVisible.value = true;
      tooltipPosition.value = { x: args.e.clientX, y: args.e.clientY };
      tooltipEdge.value = lf.value.getEdgeModelById(args.id);
    });
    eventCenter.on('hide:EdgeTooltip', () => {
      tooltipVisible.value = false;
    });
  }
  eventCenter.on('edge:add', ({ data }: any) => {
    const graph = lf.value.getGraphData();
    const previousNodes = getPreviousNodes(
      graph.nodes,
      graph.edges,
      data.sourceNodeId,
    );
    lf.value.changeEdgeType(data.id, 'skip');
    lf.value.setProperties(data.id, {
      skipType: previousNodes.some((node: any) => node.id === data.targetNodeId)
        ? 'REJECT'
        : 'PASS',
    });
  });
  eventCenter.on('blank:click', () => {
    nodeClick.value = null;
    nextTick(() => propertyRef.value?.handleClose());
  });
}

const {
  lf,
  initLogicFlow,
  zoomViewport,
  undoOrRedo,
  clear,
  downLoad,
  downJson,
  fitViewAll,
  fitViewIfMobile,
  handleDragInNode,
} = useLogicFlowCanvas({
  props: { showGrid: props.showGrid },
  containerRef,
  logicJson,
  disabled,
  getBaseInfo,
  bindEvents: initEvent,
  onReady: () => {
    if (isClassics(logicJson.value.modelValue)) {
      sidebarVisible.value = true;
    }
  },
});

function applyDefinition(data: DefJson | null) {
  loading.value = false;
  isEmpty.value = !data;
  defData.value = data;
  if (!data) return;
  // ADR-04：已发布定义禁止原地编辑
  if (data.isPublish && data.isPublish !== 0) {
    disabled.value = true;
  }
  categoryList.value = data.categoryList ?? [];
  formPathList.value = data.formPathList ?? [];
  logicJson.value = json2LogicFlowJson(data) as Record<string, any>;
  if (!logicJson.value.nodes || logicJson.value.nodes.length === 0) {
    const initData = isClassics(logicJson.value.modelValue)
      ? initClassicsData
      : initMimicData;
    logicJson.value = { ...logicJson.value, ...initData };
  }
  Object.assign(baseForm, {
    flowCode: data.flowCode ?? '',
    flowName: data.flowName ?? '',
    modelValue: data.modelValue ?? 'CLASSICS',
    categoryId: data.category,
    formCustom: data.formCustom ?? 'N',
    formPath: data.formPath ?? '',
    listenerRows: parseListenerRows(data.listenerType, data.listenerPath),
    definitionId: props.definitionId ?? '',
  });
  if (props.onlyDesignShow) {
    activeStep.value = 1;
    nextTick(() => initLogicFlow());
  }
}

async function handleStepClick(index: number) {
  if (activeStep.value === 0 && index === 1 && !props.onlyDesignShow) {
    if (!(await baseInfoRef.value?.validate())) return;
  }
  activeStep.value = index;
  if (index === 1 && !lf.value) {
    getBaseInfo();
    sidebarVisible.value = false;
    nextTick(() => initLogicFlow());
  }
}

/** 模型切换：重置画布节点（保存后由 base-info modelLocked 禁止切换） */
function handleModelChange() {
  getBaseInfo();
  sidebarVisible.value = false;
  const initData = isClassics(baseForm.modelValue)
    ? initClassicsData
    : initMimicData;
  logicJson.value = { ...logicJson.value, ...initData };
  if (lf.value) {
    nextTick(() => initLogicFlow());
  }
}

async function handleSave() {
  if (!props.onlyDesignShow && !(await baseInfoRef.value?.validate())) {
    activeStep.value = 0;
    return;
  }
  saving.value = true;
  try {
    const json = getFlowJson();
    await saveDesignerJson(JSON.parse(json) as DefJson);
    emit('saved', { id: props.definitionId, json });
    setTimeout(() => emit('close'), 500);
  } finally {
    saving.value = false;
  }
}

function handleOptionClick(item: Record<string, any>) {
  if (item.icon === 'between') {
    addBetweenNode(lf.value, item.tooltipEdge);
  } else {
    addGatewayNode(lf.value, item.tooltipEdge, item.icon);
  }
  tooltipVisible.value = false;
  refreshGraph();
  fitViewIfMobile();
}

watch(activeStep, (v) => {
  if (v === 1 && lf.value) {
    const doFit = () => {
      lf.value?.resize?.();
      requestAnimationFrame(fitViewAll);
    };
    nextTick(doFit);
    setTimeout(doFit, 150);
    setTimeout(doFit, 400);
  }
});

onMounted(() => {
  document.body.style.overflow = 'hidden';
  window.__WF_FLOW_DESIGN_MODE__ = true;
  loading.value = true;
  const request = props.definitionId
    ? queryDefById(props.definitionId)
    : queryDef();
  request
    .then(async (data) => {
      // warm-flow/query-def 契约不含发布状态，经定义详情接口补齐（ADR-04 只读判定依赖 isPublish）
      if (data && props.definitionId && data.isPublish === undefined) {
        const info = await workflowDefinitionInfo(props.definitionId);
        data.isPublish = info.isPublish;
      }
      applyDefinition(data);
    })
    .catch(() => applyDefinition(null));
});

onUnmounted(() => {
  document.body.style.overflow = '';
  window.__WF_FLOW_DESIGN_MODE__ = false;
});

defineExpose({ getFlowJson, validate: () => baseInfoRef.value?.validate() });
</script>

<template>
  <div class="flex h-full flex-col bg-[var(--wf-bg-white,#fff)]">
    <DesignerHeader
      :flow-name="flowName"
      :active-step="activeStep"
      :disabled="disabled"
      @step-click="handleStepClick"
      @save="handleSave"
    />
    <Alert
      v-if="disabled"
      type="warning"
      show-icon
      banner
      message="当前流程已发布，禁止原地编辑；如需修改请在流程定义列表复制新版本后再设计。"
    />
    <div class="relative min-h-0 flex-1">
      <div v-if="loading" class="flex h-full items-center justify-center">
        <Spin tip="加载中" />
      </div>
      <div v-else-if="isEmpty" class="flex h-full items-center justify-center">
        未加载到流程定义数据
      </div>
      <template v-else>
        <div v-show="activeStep === 0" class="h-full overflow-y-auto p-4">
          <div class="mx-auto max-w-[720px]">
            <BaseInfo
              ref="baseInfoRef"
              :model-value="baseForm"
              :disabled="disabled"
              @model-change="handleModelChange"
            />
          </div>
        </div>
        <div v-show="activeStep === 1" class="flex h-full flex-col">
          <DesignerToolbar
            :active-step="activeStep"
            :disabled="disabled"
            :lf="lf"
            :only-design-show="onlyDesignShow"
            @zoom-out="zoomViewport(false)"
            @zoom-in="zoomViewport(true)"
            @fit-view="fitViewAll()"
            @undo="undoOrRedo(true)"
            @redo="undoOrRedo(false)"
            @clear="clear()"
            @download-image="downLoad()"
            @download-json="downJson()"
            @save="handleSave"
          />
          <div class="relative min-h-0 flex-1">
            <div ref="containerRef" class="size-full"></div>
            <DiagramSidebar
              v-if="sidebarVisible && !disabled"
              @drag-in-node="handleDragInNode"
            />
            <EdgeTooltip
              v-if="tooltipVisible"
              :position="tooltipPosition"
              :tooltip-edge="tooltipEdge"
              @option-click="handleOptionClick"
              @close-tooltip="tooltipVisible = false"
            />
            <PropertySetting
              ref="propertyRef"
              :lf="lf"
              :node="nodeClick"
              :nodes="nodes"
              :skips="skips"
              :disabled="disabled"
              :skip-condition-show="skipConditionShow"
              :form-path-list="formPathList"
            />
          </div>
        </div>
      </template>
      <div
        v-if="saving"
        class="absolute inset-0 z-50 flex items-center justify-center bg-white/60"
      >
        <Spin tip="保存中" />
      </div>
    </div>
  </div>
</template>
