<!--
不兼容也不会兼容一些错误用法
比如: 菜单下放目录 菜单下放菜单
比如: 按钮下放目录 按钮下放菜单 按钮下放按钮
-->
<script setup lang="ts">
import type { MenuOption } from '@/api/system/menu/model';
import type { VxeGridInstance } from 'vxe-table';

import type { MenuPermissionOption } from './data';

import { useTemplateRef } from 'vue';

import { Alert, Checkbox, Input, RadioGroup, Space } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { useMenuSelectTable } from './use-menu-select-table';

defineOptions({
  name: 'MenuSelectTable',
  inheritAttrs: false,
});

const props = withDefaults(
  defineProps<{
    checkedKeys?: (number | string)[];
    defaultExpandAll?: boolean;
    menus: MenuOption[];
  }>(),
  {
    /**
     * 是否默认展开全部
     */
    defaultExpandAll: true,
    /**
     * 注意这里不是双向绑定 需要调用getCheckedKeys实例方法来获取真正选中的节点
     */
    checkedKeys: () => [],
  },
);

/**
 * 用户交互导致勾选变化时触发（仅用户操作，回显/程序化设置不触发）。
 * 供上层判断"未保存改动"，避免用整表单快照对比误判。
 */
const emit = defineEmits<{ change: [] }>();

/**
 * 是否节点关联
 */
const association = defineModel<boolean>('association', {
  default: true,
});

const tableRef =
  useTemplateRef<VxeGridInstance<MenuPermissionOption>>('tableRef');

const {
  checkedCount,
  getCheckedKeys,
  gridEvents,
  gridOptions,
  handleAssociationChange,
  handlePermissionChecked,
  keyword,
  nodeOptions,
  rowClassName,
  setExpandOrCollapse,
} = useMenuSelectTable(props, association, () => emit('change'), tableRef);

/**
 * 暴露给外部使用 获取已选中的key
 */
defineExpose({
  getCheckedKeys,
});
</script>

<template>
  <div class="flex h-full flex-col" id="menu-select-table">
    <VxeGrid
      ref="tableRef"
      class="pt-0 pb-2"
      v-bind="gridOptions"
      :row-class-name="rowClassName"
      v-on="gridEvents"
    >
      <template #toolbar-left>
        <RadioGroup
          v-model:value="association"
          :options="nodeOptions"
          button-style="solid"
          option-type="button"
          @change="handleAssociationChange"
        />
        <Alert
          type="info"
          :style="{
            '--ant-alert-default-padding': '4px 8px',
            marginLeft: '8px',
          }"
        >
          <template #message>
            <div>
              {{
                $t('pages.system.role.selectedSummary', {
                  menus: checkedCount.menus,
                  perms: checkedCount.buttons,
                })
              }}
            </div>
          </template>
        </Alert>
      </template>
      <template #toolbar-right>
        <Space>
          <Input
            v-model:value="keyword"
            :placeholder="$t('pages.system.role.menuSearchPlaceholder')"
            allow-clear
            class="w-[200px]"
          />
          <a-button @click="setExpandOrCollapse(false)">
            {{ $t('pages.common.collapse') }}
          </a-button>
          <a-button @click="setExpandOrCollapse(true)">
            {{ $t('pages.common.expand') }}
          </a-button>
        </Space>
      </template>
      <template #permissions="{ row }">
        <div class="flex flex-wrap gap-x-3 gap-y-1">
          <Checkbox
            v-for="permission in row.permissions"
            :key="permission.id"
            v-model:checked="permission.checked"
            @change="() => handlePermissionChecked(row)"
          >
            {{ permission.label }}
          </Checkbox>
        </div>
      </template>
    </VxeGrid>
  </div>
</template>

<style scoped>
/* 关键词过滤只隐藏不匹配行，数据与勾选状态保持不变 */
:deep(.menu-tree-filtered) {
  display: none;
}
</style>
