<script setup lang="ts">
import type { Component } from 'vue';

import { computed, reactive, ref, watch } from 'vue';

import { Drawer } from 'antdv-next';

import {
  collaborativeWayFromRatio,
  joinListenerPath,
  joinListenerType,
  joinPermissionFlag,
  parseListenerRows,
  parseNodeRatio,
  parsePermissionFlag,
  parseSkipCondition,
} from '../../property/property-format';
import BetweenPanel from './between.vue';
import EndPanel from './end.vue';
import GatewayPanel from './gateway.vue';
import SkipPanel from './skip.vue';
import StartPanel from './start.vue';

defineOptions({ name: 'PropertySetting' });

const props = withDefaults(
  defineProps<{
    disabled?: boolean;
    /** 自定义表单路径树 */
    formPathList?: any[];
    /** LogicFlow 实例 */
    lf?: any;
    /** 当前选中的节点 / 边 model */
    node?: null | Record<string, any>;
    /** 画布节点列表 */
    nodes?: any[];
    /** 是否显示跳转名称/条件（仿钉钉模式隐藏） */
    skipConditionShow?: boolean;
    /** 画布边列表 */
    skips?: any[];
  }>(),
  {
    disabled: false,
    formPathList: () => [],
    lf: null,
    node: null,
    nodes: () => [],
    skipConditionShow: true,
    skips: () => [],
  },
);

const COMPONENT_LIST: Record<string, Component> = {
  start: StartPanel,
  between: BetweenPanel,
  serial: GatewayPanel,
  parallel: GatewayPanel,
  inclusive: GatewayPanel,
  end: EndPanel,
  skip: SkipPanel,
};

const TITLE_MAP: Record<string, string> = {
  skip: '设置边属性',
  serial: '设置串行网关属性',
  parallel: '设置并行网关属性',
  inclusive: '设置包含网关属性',
  start: '设置开始属性',
  end: '设置结束属性',
};

// Drawer 随 open 整体卸载（v-if）：antdv-next Drawer 关闭后 mask 仍命中画布点击
const open = ref(false);
/** 稳定引用：面板 setup 捕获后直接 mutation，容器负责同步回画布 */
const form = reactive<Record<string, any>>({});
const objId = ref<string>();
const nodeCode = ref<string>();
const panelRef = ref<{ validate?: () => Promise<boolean> }>();

const windowWidth = ref(window.innerWidth);
window.addEventListener('resize', () => {
  windowWidth.value = window.innerWidth;
});
const drawerWidth = computed(() => (windowWidth.value <= 768 ? '100%' : '37%'));

const title = computed(
  () => TITLE_MAP[props.node?.type ?? ''] ?? '设置中间属性',
);
const componentType = computed(() =>
  props.node?.type ? COMPONENT_LIST[props.node.type] : undefined,
);

/** 节点打开抽屉时的防抖标记：防止 blank:click 立即关闭 */
let lastOpenTime = 0;

function textValue(text: any): string {
  return text instanceof Object ? (text.value ?? '') : (text ?? '');
}

watch(
  () => props.node,
  (n) => {
    if (!n) return;
    objId.value = n.id;
    nodeCode.value = n.id;
    const properties = { ...(n.properties ?? {}) };
    let parsed: Record<string, any>;
    if (n.type === 'skip') {
      const parts = parseSkipCondition(properties.skipCondition);
      parsed = {
        nodeType: n.type,
        skipType: properties.skipType,
        skipName: textValue(n.text),
        skipCondition: properties.skipCondition ?? '',
        ...parts,
      };
    } else {
      const nodeRatio = properties.nodeRatio || '0';
      if (!properties.collaborativeWay) {
        properties.collaborativeWay = collaborativeWayFromRatio(nodeRatio);
      }
      if (properties.collaborativeWay === '2' && !properties.nodeRatio) {
        properties.nodeRatio = '50';
      }
      const ratioParts = parseNodeRatio(properties.nodeRatio);
      properties.formCustom =
        Object.keys(properties).length === 0
          ? 'N'
          : (properties.formCustom ??
            (props.formPathList.length > 0 ? 'Y' : 'N'));
      const listenerRows = parseListenerRows(
        properties.listenerType,
        properties.listenerPath,
      );
      parsed = {
        nodeType: n.type,
        nodeCode: n.id,
        ...properties,
        ext: properties.ext ?? {},
        nodeName: textValue(n.text),
        nodeRatioType: ratioParts.nodeRatioType,
        nodeRatioValue: ratioParts.nodeRatioValue,
        listenerRows: listenerRows.length > 0 ? listenerRows : [{}],
        permissionFlag: parsePermissionFlag(properties.permissionFlag),
      };
    }
    for (const key of Object.keys(form)) delete form[key];
    Object.assign(form, parsed);
  },
  { immediate: true },
);

/** 以下 watch 与上游 propertySetting 逐条对齐：表单变化同步回 LogicFlow */
function sync(properties: Record<string, any>) {
  if (!open.value || !props.lf || !objId.value) return;
  props.lf.setProperties(objId.value, properties);
}

watch(
  () => form.nodeCode,
  (n) => {
    nodeCode.value = n;
  },
);

watch(
  () => form.skipType,
  (n) => sync({ skipType: n }),
);
watch(
  () => form.nodeName,
  (n) => {
    if (!open.value || !props.lf || !objId.value) return;
    props.lf.updateText(objId.value, n);
    sync({ nodeName: n });
  },
);
watch(
  () => form.collaborativeWay,
  (n) => sync({ nodeRatio: n === '1' ? '0' : n === '3' ? '100' : '50' }),
);
watch(
  () => form.nodeRatio,
  (n) => sync({ nodeRatio: n }),
);
watch(
  () => form.permissionFlag,
  (n) =>
    sync({
      permissionFlag: Array.isArray(n) ? joinPermissionFlag(n) : n,
    }),
  { deep: true },
);
watch(
  () => form.anyNodeSkip,
  (n) => sync({ anyNodeSkip: n }),
);
watch(
  () => form.listenerRows?.map((row: any) => row.listenerType),
  (n) =>
    sync({
      listenerType: Array.isArray(n) ? joinListenerType(form.listenerRows) : n,
    }),
  { deep: true },
);
watch(
  () => form.listenerRows?.map((row: any) => row.listenerPath),
  (n) =>
    sync({
      listenerPath: Array.isArray(n) ? joinListenerPath(form.listenerRows) : n,
    }),
  { deep: true },
);
watch(
  () => form.formCustom,
  (n) => sync({ formCustom: n || '' }),
);
watch(
  () => form.formPath,
  (n) => sync({ formPath: n }),
);
watch(
  () => form.skipName,
  (n) => {
    if (props.node?.type !== 'skip') return;
    if (!open.value || !props.lf || !objId.value) return;
    props.lf.updateText(objId.value, n);
    sync({ skipName: n });
  },
);
watch(
  () => form.skipCondition,
  (n) => sync({ skipCondition: n }),
);
watch(
  () => form.ext,
  (n) => sync({ ext: n }),
  { deep: true },
);

function show() {
  lastOpenTime = Date.now();
  open.value = true;
}

async function handleClose() {
  // 防抖：节点打开后 200ms 内的 blank:click 不执行关闭
  if (Date.now() - lastOpenTime < 200) return;
  if (!open.value) return;
  if (!props.disabled && panelRef.value?.validate) {
    const valid = await panelRef.value.validate();
    if (!valid) return;
  }
  finalizeClose();
}

function finalizeClose() {
  if (nodeCode.value && objId.value && nodeCode.value !== objId.value) {
    if (props.node?.type === 'skip') {
      if (!props.lf.getEdgeModelById(nodeCode.value)) {
        props.lf.changeEdgeId(objId.value, nodeCode.value);
      }
    } else if (!props.lf.getNodeModelById(nodeCode.value)) {
      props.lf.changeNodeId(objId.value, nodeCode.value);
    }
  }
  open.value = false;
}

defineExpose({ show, handleClose });
</script>

<template>
  <Drawer
    v-if="open"
    :open="open"
    :title="title"
    :size="drawerWidth"
    placement="right"
    @close="handleClose"
  >
    <component
      :is="componentType"
      v-if="componentType"
      ref="panelRef"
      :model-value="form"
      :disabled="disabled"
      :skip-condition-show="skipConditionShow"
      :nodes="nodes"
      :skips="skips"
      :form-path-list="formPathList"
    />
  </Drawer>
</template>
