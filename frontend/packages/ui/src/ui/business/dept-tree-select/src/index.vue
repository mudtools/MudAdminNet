<!--
  部门树选择（公共组件）：
  - 统一数据加载、全路径回填、节点图标与弹层挂载，避免各页面重复实现；
  - 默认数据源为部门树接口，字段名不同的数据源（如部门管理的 deptName/deptId）通过 fieldNames 映射；
  - 弹层默认挂 body：挂在表单上时，长部门树会被可滚动的模态框内容区裁掉，最后一行错位；
  - 岗位联动等业务副作用留在调用方，通过透传的 select 事件处理。
-->
<script setup lang="ts">
import type { ID } from '@mud/contracts';

import type { DeptTreeNode } from './tree-data';

import { computed, h, onMounted, ref } from 'vue';

import { ApartmentOutlined, TeamOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { TreeSelect } from 'antdv-next';

import { buildDeptTree } from './tree-data';

defineOptions({ name: 'DeptTreeSelect', inheritAttrs: false });

const props = withDefaults(
  defineProps<{
    /** 是否允许清空 */
    allowClear?: boolean;
    /** 数据源加载函数（必填，由应用注入，如部门树接口） */
    api: () => Promise<unknown[]>;
    /** 需要从候选中剔除的分支（连同其子树），如「上级部门不能选自己」 */
    excludeId?: ID | null;
    /** 源数据字段映射 */
    fieldNames?: { children?: string; label?: string; value?: string };
    /** 全路径分隔符；传空串则输入框只回填节点名 */
    fullNameSeparator?: string;
    /** 挂载后是否自动加载；需要按参数重新加载时用 ref 调用 reload() */
    immediate?: boolean;
    /**
     * 是否多选：
     * - 单选（默认）绑定 `v-model:value`，值为单个 ID；
     * - 多选绑定 `v-model:values`，值为字符串数组（与后端 id 数组对齐）。
     */
    multiple?: boolean;
    /** 扁平列表的父级字段名（如 parentId）；提供时组件内部先建树 */
    pidField?: string;
    placeholder?: string;
    /** 弹层挂到 body，避免被可滚动的模态框内容区裁剪 */
    popupToBody?: boolean;
    /** 是否渲染组织 / 部门图标 */
    showNodeIcon?: boolean;
    showSearch?: boolean;
  }>(),
  {
    allowClear: true,
    excludeId: null,
    fieldNames: () => ({ children: 'children', label: 'label', value: 'id' }),
    fullNameSeparator: ' / ',
    immediate: true,
    multiple: false,
    pidField: undefined,
    placeholder: undefined,
    popupToBody: true,
    showNodeIcon: true,
    showSearch: true,
  },
);

/**
 * If the node is holding inside a form, return the form element,
 * otherwise return the parent node of the given element or
 * the document body if the element is not provided.
 */
function getPopupContainer(node?: HTMLElement): HTMLElement {
  return (
    node?.closest('form') ?? (node?.parentNode as HTMLElement) ?? document.body
  );
}

/** 弹层挂到 body，避免被可滚动的模态框内容区裁剪 */
function getBodyPopupContainer(): HTMLElement {
  return document.body;
}

const { t: $t } = useI18n();

/** 表单里统一用 v-model:value 绑定，保持与其它表单控件写法一致 */
const value = defineModel<ID | undefined>('value');
/** 多选绑定值；统一回传字符串数组，避免 number / string 混用导致回填失败 */
const values = defineModel<string[]>('values');

/** 单选 / 多选共用同一棵树，按 multiple 切换绑定通道 */
const modelValue = computed<ID | ID[] | undefined>({
  get: () => (props.multiple ? (values.value ?? []) : value.value),
  set: (raw) => {
    if (props.multiple) {
      const list = Array.isArray(raw) ? raw : raw == null ? [] : [raw];
      values.value = list.map((item) => String(item));
      return;
    }
    value.value = Array.isArray(raw) ? raw[0] : (raw ?? undefined);
  },
});

const treeData = ref<DeptTreeNode[]>([]);

const iconClass = 'text-[var(--ant-color-text-tertiary)]';

function renderNode(node: DeptTreeNode) {
  return h('span', { class: 'inline-flex items-center gap-1' }, [
    node.children && node.children.length > 0
      ? h(ApartmentOutlined, { class: iconClass })
      : h(TeamOutlined, { class: iconClass }),
    h('span', null, node.label),
  ]);
}

function getPopupContainerByMode(triggerNode?: HTMLElement) {
  return props.popupToBody
    ? getBodyPopupContainer()
    : getPopupContainer(triggerNode);
}

/** 拉取并归一化树数据；父级在参数变化（如新增 / 编辑切换）后可再次调用 */
async function reload() {
  const list = await props.api();
  treeData.value = buildDeptTree(list, {
    childrenField: props.fieldNames.children,
    excludeId: props.excludeId,
    labelField: props.fieldNames.label,
    pidField: props.pidField,
    separator: props.fullNameSeparator,
    valueField: props.fieldNames.value,
  });
}

onMounted(async () => {
  if (props.immediate) {
    await reload();
  }
});

defineExpose({ reload });
</script>

<template>
  <TreeSelect
    v-bind="$attrs"
    :allow-clear="allowClear"
    class="w-full"
    :field-names="{ children: 'children', label: 'label', value: 'value' }"
    :get-popup-container="getPopupContainerByMode"
    :multiple="multiple"
    :placeholder="placeholder ?? $t('ui.placeholder.select')"
    :show-search="showSearch"
    :tree-data="treeData"
    tree-default-expand-all
    :tree-line="{ showLeafIcon: false }"
    tree-node-filter-prop="label"
    tree-node-label-prop="fullName"
    :tree-title-render="showNodeIcon ? renderNode : undefined"
    v-model:value="modelValue"
  />
</template>
