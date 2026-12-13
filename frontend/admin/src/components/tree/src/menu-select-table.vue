<!--
不兼容也不会兼容一些错误用法
比如: 菜单下放目录 菜单下放菜单
比如: 按钮下放目录 按钮下放菜单 按钮下放按钮
-->
<script setup lang="tsx">
import type { MenuOption } from '@/api/system/menu/model';
import type { RadioChangeEvent } from 'antdv-next';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import type { MenuPermissionOption } from './data';

import {
  computed,
  nextTick,
  onMounted,
  ref,
  shallowRef,
  useTemplateRef,
  watch,
} from 'vue';

import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import { cloneDeep, findGroupParentIds } from '@/utils';
import { Alert, Checkbox, Input, RadioGroup, Space } from 'antdv-next';
import { uniq } from 'lodash-es';
import { VxeGrid } from 'vxe-table';

import { columns, nodeOptions } from './data';
import {
  menusWithPermissions,
  rowAndChildrenChecked,
  setPermissionsChecked,
  setTableChecked,
} from './helper';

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

const gridOptions = withDefaultVxeGridOptions({
  checkboxConfig: {
    // checkbox显示的字段
    labelField: 'label',
    // 是否严格模式 即节点不关联
    checkStrictly: !association.value,
  },
  size: 'small',
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {
    enabled: false,
  },
  proxyConfig: {
    enabled: false,
  },
  toolbarConfig: {
    refresh: false,
    custom: false,
    slots: {
      buttons: 'toolbar-left',
      tools: 'toolbar-right',
    },
  },
  rowConfig: {
    isHover: false,
    isCurrent: false,
    keyField: 'id',
  },
  /**
   * 关闭虚拟滚动：关键词过滤用 row-class-name 隐藏行（不改数据、不动勾选），
   * 虚拟滚动按"行数 × 固定行高"计算位移，隐藏行会留下空白并错位，故整表渲染。
   * 菜单树数据量小，整表渲染开销可接受。
   */
  scrollY: {
    enabled: false,
  },
  treeConfig: {
    parentField: 'parentId',
    rowField: 'id',
    transform: false,
  },
  // 溢出换行显示
  showOverflow: false,
});

const tableRef =
  useTemplateRef<VxeGridInstance<MenuPermissionOption>>('tableRef');

const gridEvents: VxeGridListeners = {
  // 勾选事件
  checkboxChange: (params) => {
    // 选中还是取消选中
    const checked = params.checked;
    // 行
    const record = params.row;
    if (association.value) {
      // 节点关联
      // 设置所有子节点选中状态
      rowAndChildrenChecked(record, checked);
    } else {
      // 节点独立
      // 点行会勾选/取消全部权限  点权限不会勾选行
      setPermissionsChecked(record, checked);
    }
    updateCheckedNumber();
    emit('change');
  },
  // 全选事件
  checkboxAll: (params) => {
    const records = params.$grid.getData();
    records.forEach((item) => {
      rowAndChildrenChecked(item, params.checked);
    });
    updateCheckedNumber();
    emit('change');
  },
};

/**
 * 用于界面显示选中的数量（菜单 / 按钮分开计数，父节点不混入按钮数）
 */
const checkedCount = ref({ buttons: 0, menus: 0 });

/** 菜单节点与按钮节点 ID 索引：计数时区分"菜单/目录"与"按钮" */
const menuNodeIds = new Set<number | string>();
const buttonNodeIds = new Set<number | string>();

function indexNodes(menus: MenuPermissionOption[]) {
  menus.forEach((item) => {
    if (item.menuType === 'F') {
      buttonNodeIds.add(item.id);
    } else {
      menuNodeIds.add(item.id);
    }
    item.permissions?.forEach((permission) => {
      buttonNodeIds.add(permission.id);
    });
    if (item.children && item.children.length > 0) {
      indexNodes(item.children as MenuPermissionOption[]);
    }
  });
}

/**
 * 更新选中的数量
 */
function updateCheckedNumber() {
  let menus = 0;
  let buttons = 0;
  getCheckedKeys().forEach((key) => {
    if (buttonNodeIds.has(key)) {
      buttons += 1;
    } else if (menuNodeIds.has(key)) {
      menus += 1;
    }
  });
  checkedCount.value = { buttons, menus };
}

/** 转换后的树（含 permissions），供关键词过滤使用 */
const allMenus = shallowRef<MenuPermissionOption[]>([]);
const keyword = ref('');

function matchesKeyword(item: MenuPermissionOption, text: string) {
  const label = String(item.label ?? '').toLowerCase();
  const perms = String(item.perms ?? '').toLowerCase();
  if (label.includes(text) || perms.includes(text)) {
    return true;
  }
  return (item.permissions ?? []).some(
    (permission) =>
      String(permission.label ?? '')
        .toLowerCase()
        .includes(text) ||
      String(permission.perms ?? '')
        .toLowerCase()
        .includes(text),
  );
}

/**
 * 关键词命中的节点 + 其祖先（只过滤展示，不改勾选）。
 * null 表示无关键词、全部可见。
 */
const visibleIds = computed<null | Set<number | string>>(() => {
  const text = keyword.value.trim().toLowerCase();
  if (!text) {
    return null;
  }
  const keep = new Set<number | string>();
  const walk = (menus: MenuPermissionOption[]): boolean => {
    let matched = false;
    menus.forEach((item) => {
      const selfMatched = matchesKeyword(item, text);
      const childMatched =
        item.children && item.children.length > 0
          ? walk(item.children as MenuPermissionOption[])
          : false;
      if (selfMatched || childMatched) {
        keep.add(item.id);
        matched = true;
      }
    });
    return matched;
  };
  walk(allMenus.value);
  return keep;
});

/** 命中的节点展示，其余行隐藏（行数据与勾选状态都不变） */
function rowClassName({ row }: { row: MenuPermissionOption }) {
  return visibleIds.value && !visibleIds.value.has(row.id)
    ? 'menu-tree-filtered'
    : '';
}

/**
 * 设置表格选中
 * @param menus menu
 * @param keys 选中的key
 * @param triggerOnchange 节点独立情况 不需要触发onChange(false)
 */
function setCheckedByKeys(
  menus: MenuPermissionOption[],
  keys: (number | string)[],
  triggerOnchange: boolean,
) {
  menus.forEach((item) => {
    // 设置行选中
    if (keys.includes(item.id)) {
      tableRef.value?.setCheckboxRow(item, true);
    }
    // 设置权限columns选中
    if (item.permissions && item.permissions.length > 0) {
      // 遍历 设置勾选
      item.permissions.forEach((permission) => {
        if (keys.includes(permission.id)) {
          permission.checked = true;
          // 手动触发onChange来选中 节点独立情况不需要处理
          if (triggerOnchange) {
            handlePermissionChange(item);
          }
        }
      });
    }
    // 设置children选中
    if (item.children && item.children.length > 0) {
      setCheckedByKeys(item.children as any, keys, triggerOnchange);
    }
  });
}

onMounted(() => {
  /**
   * 加载表格数据 转为指定结构
   */
  watch(
    () => props.menus,
    async (menus) => {
      const clonedMenus = cloneDeep(menus);
      menusWithPermissions(clonedMenus);
      const menuTree = clonedMenus as MenuPermissionOption[];
      menuNodeIds.clear();
      buttonNodeIds.clear();
      indexNodes(menuTree);
      allMenus.value = menuTree;
      // console.log(clonedMenus);
      await tableRef.value?.loadData(menuTree);
      // 展开全部 默认true
      if (props.defaultExpandAll) {
        await nextTick();
        setExpandOrCollapse(true);
      }
    },
  );

  /**
   * 节点关联变动 更新表格勾选效果
   */
  watch(association, (value) => {
    gridOptions.checkboxConfig = {
      ...gridOptions.checkboxConfig,
      checkStrictly: !value,
    } as any;
  });

  /**
   * checkedKeys依赖menus
   * 要注意加载顺序
   * !!!要在外部确保menus先加载!!!
   */
  watch(
    () => props.checkedKeys,
    (value) => {
      const allCheckedKeys = uniq([...value]);
      // 获取表格data 如果checkedKeys在menus的watch之前触发 这里会拿到空 导致勾选异常
      const records = tableRef.value?.getData() ?? [];
      setCheckedByKeys(records, allCheckedKeys, association.value);
      updateCheckedNumber();
    },
  );
});

// 缓存上次(切换节点关系前)选中的keys
const lastCheckedKeys = shallowRef<(number | string)[]>([]);
/**
 * 节点关联变动 事件
 */
async function handleAssociationChange(e: RadioChangeEvent) {
  lastCheckedKeys.value = getCheckedKeys();
  // 清空全部permissions选中
  const records = tableRef.value?.getData() ?? [];
  records.forEach((item) => {
    rowAndChildrenChecked(item, false);
  });
  // 需要清空全部勾选
  await tableRef.value?.clearCheckboxRow();
  // 滚动到顶部
  await tableRef.value?.scrollTo(0, 0);

  // 节点切换 不同的选中
  setTableChecked(
    lastCheckedKeys.value,
    records,
    tableRef.value!,
    !e.target.value,
  );

  updateCheckedNumber();
  emit('change');
}

/**
 * 全部展开/折叠
 * @param expand 是否展开
 */
function setExpandOrCollapse(expand: boolean) {
  tableRef.value?.setAllTreeExpand(expand);
}

/**
 * 权限列表 checkbox 勾选事件（用户点击）：回写行勾选状态并上报改动
 * @param row 行
 */
function handlePermissionChecked(row: any) {
  handlePermissionChange(row);
  emit('change');
}

/**
 * 权限列表 checkbox勾选的事件
 * @param row 行
 */
function handlePermissionChange(row: any) {
  // 节点关联
  if (association.value) {
    const checkedPermissions = row.permissions.filter(
      (item: any) => item.checked === true,
    );
    // 有一条选中 则整个行选中
    if (checkedPermissions.length > 0) {
      tableRef.value?.setCheckboxRow(row, true);
    }
    // 无任何选中 则整个行不选中
    if (checkedPermissions.length === 0) {
      tableRef.value?.setCheckboxRow(row, false);
    }
  }
  // 节点独立 不处理
  updateCheckedNumber();
}

/**
 * 获取勾选的key
 * @param records 行记录列表
 * @param addCurrent 是否添加当前行的id
 */
function getKeys(records: MenuPermissionOption[], addCurrent: boolean) {
  const allKeys: (number | string)[] = [];
  records.forEach((item) => {
    // 处理children
    if (item.children && item.children.length > 0) {
      const keys = getKeys(item.children as MenuPermissionOption[], addCurrent);
      allKeys.push(...keys);
    } else {
      // 当前行的id
      if (addCurrent) {
        allKeys.push(item.id);
      }
      // 当前行权限id 获取已经选中的
      if (item.permissions && item.permissions.length > 0) {
        const ids = item.permissions
          .filter((m) => m.checked === true)
          .map((m) => m.id);
        allKeys.push(...ids);
      }
    }
  });
  return uniq(allKeys);
}

/**
 * 获取选中的key
 */
function getCheckedKeys() {
  // 节点关联
  if (association.value) {
    const records = tableRef.value?.getCheckboxRecords?.(true) ?? [];
    // 子节点
    const nodeKeys = getKeys(records, true);
    // 所有父节点
    const parentIds = findGroupParentIds(props.menus, nodeKeys as number[]);
    // 拼接 去重
    const realKeys = uniq([...parentIds, ...nodeKeys]);
    return realKeys;
  }
  // 节点独立

  // 勾选的行
  const records = tableRef.value?.getCheckboxRecords?.(true) ?? [];
  // 全部数据 用于获取permissions
  const allRecords = tableRef.value?.getData?.() ?? [];
  // 表格已经选中的行ids
  const checkedIds = records.map((item) => item.id);
  // 所有已经勾选权限的ids
  const permissionIds = getKeys(allRecords, false);
  // 合并 去重
  const allIds = uniq([...checkedIds, ...permissionIds]);
  return allIds;
}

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
