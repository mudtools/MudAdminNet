<script setup lang="ts">
import type { CheckboxEmits, TreeDataNode } from 'antdv-next';

import { computed, nextTick, onMounted, ref } from 'vue';

import { $t } from '@/locales';
import { treeToList } from '@/utils';
import { Checkbox, Tree } from 'antdv-next';

type CheckedKeys = (number | string)[];
type CheckedKeysModel =
  CheckedKeys | { checked: CheckedKeys; halfChecked: CheckedKeys };

/** 需要禁止透传 */
defineOptions({ inheritAttrs: false });

const props = withDefaults(defineProps<Props>(), {
  expandAllOnInit: false,
  fieldNames: () => ({ key: 'id', title: 'label' }),
  resetOnStrictlyChange: true,
  treeData: () => [],
});

interface Props {
  /**
   * 是否展开所有节点 mount
   */
  expandAllOnInit?: boolean;
  /**
   * 自定义字段
   */
  fieldNames?: { key: string; title: string };
  /**
   * 点击节点关联/独立时 清空已勾选的节点
   */
  resetOnStrictlyChange?: boolean;
  /**
   * 树结构数据
   */
  treeData?: TreeDataNode[];
}

/**
 * 展开的状态
 */
const expandStatus = ref(false);
/**
 * 全选状态
 */
const selectAllStatus = ref(false);

const associationText = computed(() => {
  return checkStrictly.value
    ? $t('ui.treeSelect.linked')
    : $t('ui.treeSelect.independent');
});

/**
 * 这个只用于界面显示
 * 关联情况下 只会有最末尾的节点被选中
 */
const checkedKeys = defineModel<(number | string)[]>('value', {
  default: () => [],
});

/**
 * 是否节点关联 后端字段跟前端字段是反的
 */
const checkStrictly = defineModel<boolean>('checkStrictly', {
  default: () => true,
});

const computedCheckedKeys = computed<CheckedKeysModel>({
  get() {
    return checkedKeys.value;
  },
  set(value) {
    // antdv-next 的 update:checkedKeys 恒为数组(对象形态会被拍平)，
    // 这里兼容对象/数组两种回传；对象形态只取 checked，半选节点不并入勾选值
    if (Array.isArray(value)) {
      checkedKeys.value = value;
      return;
    }
    checkedKeys.value = [...(value?.checked ?? [])];
  },
});

// 所有节点的ID
const allKeys = computed<CheckedKeys>(() => {
  const idField = props.fieldNames.key;
  return treeToList(props.treeData).map(
    (item: Record<string, unknown>) => item[idField] as number | string,
  );
});

function handleCheckedAllChange(e: Parameters<CheckboxEmits['change']>[0]) {
  // 这个用于展示
  checkedKeys.value = e.target.checked ? allKeys.value : [];
}

const expandedKeys = ref<CheckedKeys>([]);
function handleExpandOrCollapseAll() {
  expandStatus.value = !expandStatus.value;
  expandedKeys.value = expandStatus.value ? allKeys.value : [];
}

function handleCheckStrictlyChange() {
  if (props.resetOnStrictlyChange) {
    checkedKeys.value = [];
  }
}

onMounted(async () => {
  if (props.expandAllOnInit) {
    await nextTick();
    expandedKeys.value = allKeys.value;
  }
});
</script>

<template>
  <div class="bg-background w-full rounded-lg border-[1px] p-[12px]">
    <div class="flex items-center justify-between gap-2 border-b-[1px] pb-2">
      <div class="opacity-75">
        <span>{{ $t('ui.treeSelect.nodeStatus') }} </span>
        <span :class="[checkStrictly ? 'text-primary' : 'text-red-500']">
          {{ associationText }}
        </span>
      </div>
    </div>
    <div
      class="flex flex-wrap items-center justify-between border-b-[1px] py-2"
    >
      <a-button size="small" @click="handleExpandOrCollapseAll">
        {{ $t('ui.treeSelect.expandCollapseAll') }}
      </a-button>
      <Checkbox
        v-model:checked="selectAllStatus"
        @change="handleCheckedAllChange"
      >
        {{ $t('ui.treeSelect.selectAllOrDeselectAll') }}
      </Checkbox>
      <Checkbox
        v-model:checked="checkStrictly"
        @change="handleCheckStrictlyChange"
      >
        {{ $t('ui.treeSelect.checkStrictly') }}
      </Checkbox>
    </div>
    <div class="py-2">
      <Tree
        :check-strictly="!checkStrictly"
        v-model:checked-keys="computedCheckedKeys"
        v-model:expanded-keys="expandedKeys"
        :checkable="true"
        :field-names="fieldNames"
        :selectable="false"
        :tree-data="treeData"
      >
      </Tree>
    </div>
  </div>
</template>
