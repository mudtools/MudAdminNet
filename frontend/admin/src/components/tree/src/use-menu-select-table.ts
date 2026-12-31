import type { MenuOption } from '@/api/system/menu/model';
import type { RadioChangeEvent } from 'antdv-next';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import type { Ref } from 'vue';

import type { MenuPermissionOption } from './data';

import {
  computed,
  nextTick,
  onMounted,
  reactive,
  ref,
  shallowRef,
  watch,
} from 'vue';

import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import { cloneDeep } from '@/utils';
import { uniq } from 'lodash-es';

import { columns, nodeOptions } from './data';
import {
  menusWithPermissions,
  rowAndChildrenChecked,
  setPermissionsChecked,
  setTableChecked,
} from './helper';
import {
  collectCheckedKeys,
  countCheckedKeys,
  filterVisibleIds,
  indexMenuNodes,
} from './menu-table-utils';

interface MenuSelectTableProps {
  checkedKeys: (number | string)[];
  defaultExpandAll: boolean;
  menus: MenuOption[];
}

export function useMenuSelectTable(
  props: MenuSelectTableProps,
  association: Ref<boolean>,
  emitChange: () => void,
  tableRef: Readonly<Ref<null | VxeGridInstance<MenuPermissionOption>>>,
) {
  const gridOptions = reactive(
    withDefaultVxeGridOptions({
      checkboxConfig: {
        labelField: 'label',
        checkStrictly: !association.value,
      },
      size: 'small',
      columns,
      height: 'auto',
      keepSource: true,
      pagerConfig: { enabled: false },
      proxyConfig: { enabled: false },
      toolbarConfig: {
        refresh: false,
        custom: false,
        slots: { buttons: 'toolbar-left', tools: 'toolbar-right' },
      },
      rowConfig: { isHover: false, isCurrent: false, keyField: 'id' },
      // 关闭虚拟滚动：关键词过滤用 row-class-name 隐藏行（不改数据、不动勾选）
      scrollY: { enabled: false },
      treeConfig: { parentField: 'parentId', rowField: 'id', transform: false },
      showOverflow: false,
    }),
  );

  const gridEvents: VxeGridListeners = {
    checkboxChange: (params) => {
      const { checked, row: record } = params;
      if (association.value) {
        rowAndChildrenChecked(record, checked);
      } else {
        setPermissionsChecked(record, checked);
      }
      updateCheckedNumber();
      emitChange();
    },
    checkboxAll: (params) => {
      const records = params.$grid.getData();
      records.forEach((item) => {
        rowAndChildrenChecked(item, params.checked);
      });
      updateCheckedNumber();
      emitChange();
    },
  };

  const checkedCount = ref({ buttons: 0, menus: 0 });
  const menuNodeIds = new Set<number | string>();
  const buttonNodeIds = new Set<number | string>();

  function updateCheckedNumber() {
    checkedCount.value = countCheckedKeys(
      getCheckedKeys(),
      menuNodeIds,
      buttonNodeIds,
    );
  }

  const allMenus = shallowRef<MenuPermissionOption[]>([]);
  const keyword = ref('');
  const visibleIds = computed(() =>
    filterVisibleIds(allMenus.value, keyword.value),
  );

  function rowClassName({ row }: { row: MenuPermissionOption }) {
    return visibleIds.value && !visibleIds.value.has(row.id)
      ? 'menu-tree-filtered'
      : '';
  }

  function setCheckedByKeys(
    menus: MenuPermissionOption[],
    keys: (number | string)[],
    triggerOnchange: boolean,
  ) {
    const keySet = new Set(keys.map(String));
    menus.forEach((item) => {
      if (keySet.has(String(item.id))) {
        tableRef.value?.setCheckboxRow(item, true);
      }
      if (item.permissions && item.permissions.length > 0) {
        item.permissions.forEach((permission) => {
          if (keySet.has(String(permission.id))) {
            permission.checked = true;
            if (triggerOnchange) {
              handlePermissionChange(item);
            }
          }
        });
      }
      if (item.children && item.children.length > 0) {
        setCheckedByKeys(
          item.children as MenuPermissionOption[],
          keys,
          triggerOnchange,
        );
      }
    });
  }

  function applyCheckedKeys(keys: (number | string)[]) {
    const allCheckedKeys = uniq([...keys]);
    const records = tableRef.value?.getData() ?? [];
    if (records.length === 0) {
      return;
    }
    setCheckedByKeys(records, allCheckedKeys, association.value);
    updateCheckedNumber();
  }

  async function loadMenus(menus: MenuOption[]) {
    const clonedMenus = cloneDeep(menus) as MenuPermissionOption[];
    menusWithPermissions(clonedMenus);
    menuNodeIds.clear();
    buttonNodeIds.clear();
    indexMenuNodes(clonedMenus, menuNodeIds, buttonNodeIds);
    allMenus.value = clonedMenus;
    await nextTick();
    await tableRef.value?.loadData(clonedMenus);
    if (props.defaultExpandAll) {
      await nextTick();
      setExpandOrCollapse(true);
    }
    // menus 与 checkedKeys 同 tick 更新时，以加载完成后的表格数据回显
    applyCheckedKeys(props.checkedKeys);
  }

  watch(
    () => props.menus,
    (menus) => void loadMenus(menus),
  );

  onMounted(() => void loadMenus(props.menus));

  watch(association, (value) => {
    gridOptions.checkboxConfig = {
      ...gridOptions.checkboxConfig,
      checkStrictly: !value,
    };
  });

  watch(
    () => props.checkedKeys,
    (value) => {
      applyCheckedKeys(value);
    },
  );

  const lastCheckedKeys = shallowRef<(number | string)[]>([]);

  async function handleAssociationChange(e: RadioChangeEvent) {
    lastCheckedKeys.value = getCheckedKeys();
    const records = tableRef.value?.getData() ?? [];
    records.forEach((item) => {
      rowAndChildrenChecked(item, false);
    });
    await tableRef.value?.clearCheckboxRow();
    await tableRef.value?.scrollTo(0, 0);

    const grid = tableRef.value;
    if (!grid) {
      return;
    }
    setTableChecked(lastCheckedKeys.value, records, grid, !e.target.value);

    updateCheckedNumber();
    emitChange();
  }

  function setExpandOrCollapse(expand: boolean) {
    tableRef.value?.setAllTreeExpand(expand);
  }

  function handlePermissionChecked(row: MenuPermissionOption) {
    handlePermissionChange(row);
    emitChange();
  }

  function handlePermissionChange(row: MenuPermissionOption) {
    if (association.value) {
      const checkedPermissions = row.permissions.filter(
        (item) => item.checked === true,
      );
      if (checkedPermissions.length > 0) {
        tableRef.value?.setCheckboxRow(row, true);
      }
      if (checkedPermissions.length === 0) {
        tableRef.value?.setCheckboxRow(row, false);
      }
    }
    updateCheckedNumber();
  }

  function getCheckedKeys() {
    return collectCheckedKeys({
      allRecords: tableRef.value?.getData?.() ?? [],
      association: association.value,
      checkedRecords: tableRef.value?.getCheckboxRecords?.(true) ?? [],
      menus: props.menus,
    });
  }

  return {
    checkedCount,
    getCheckedKeys,
    gridEvents,
    gridOptions,
    handleAssociationChange,
    handlePermissionChecked,
    handlePermissionChange,
    keyword,
    nodeOptions,
    rowClassName,
    setExpandOrCollapse,
    tableRef,
  };
}
