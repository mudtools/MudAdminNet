<script setup lang="ts">
import type { Menu } from '@/api/system/menu/model';
import type { MenuDomain } from '@mud/foundation';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { computed, h, onMounted, ref, useTemplateRef } from 'vue';

import { businessAppList } from '@/api/system/business-app';
import { menuCascadeRemove, menuList, menuRemove } from '@/api/system/menu';
import { Fallback, Page, useVbenDrawer, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { eachTree, listToTree, treeToList } from '@/utils';
import {
  AppstoreOutlined,
  DesktopOutlined,
  MenuFoldOutlined,
  PlusOutlined,
  SettingOutlined,
} from '@antdv-next/icons';
import {
  ADMIN_ROLE_KEY,
  MENU_DOMAINS,
  SUPERADMIN_ROLE_KEY,
} from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import {
  Popconfirm,
  Segmented,
  Space,
  Spin,
  Switch,
  Tag,
  Tooltip,
} from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns, MENU_APP_UNASSIGNED } from './data';
import menuDrawer from './menu-drawer.vue';
import menuImportModal from './menu-import-modal.vue';
import MenuSearchForm from './menu-search.vue';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const searchFormRef = ref<InstanceType<typeof MenuSearchForm>>();

/**
 * 当前页签（菜单域）：域是菜单第一分类维度，页签承担"看哪个端"，
 * 列表不再混排两域菜单。详见 docs/需求说明-02-组织机构权限架构.md。
 *
 * 页签状态只存组件内、不写路由 query：本页标签页 key 取 fullPath，
 * 写 query 会被工作台标签栏当成新标签页打开，与"仅在本页切换"冲突。
 */
const activeDomain = ref<MenuDomain>(MENU_DOMAINS.admin);
/** 两域顶级节点数；null 表示尚未加载，避免首帧闪出 (0) */
const domainCounts = ref<null | Record<MenuDomain, number>>(null);
const tableLoading = ref(false);
/** 是否级联删除（跨域切换时复位，避免误删另一域子树） */
const cascadingDeletion = ref(false);
/** 业务应用：下拉选项与列表名称映射共用一次查询 */
const appOptions = ref<{ label: string; value: string }[]>([]);
const appNames = ref<Record<string, string>>({});

const domainOptions = computed(() => [
  {
    icon: () => h(DesktopOutlined),
    label: `${t('pages.system.menu.domainTabAdmin')}${domainCounts.value ? ` (${domainCounts.value[MENU_DOMAINS.admin]})` : ''}`,
    value: MENU_DOMAINS.admin,
  },
  {
    icon: () => h(AppstoreOutlined),
    label: `${t('pages.system.menu.domainTabBiz')}${domainCounts.value ? ` (${domainCounts.value[MENU_DOMAINS.biz]})` : ''}`,
    value: MENU_DOMAINS.biz,
  },
]);

const domainHint = computed(() =>
  activeDomain.value === MENU_DOMAINS.biz
    ? t('pages.system.menu.domainHintBiz')
    : t('pages.system.menu.domainHintAdmin'),
);

async function loadBusinessApps() {
  try {
    const result = await businessAppList({ pageNum: 1, pageSize: 200 });
    const apps = result.rows ?? [];
    appOptions.value = apps.map((app) => ({
      label: app.name ?? `#${app.id}`,
      value: String(app.id),
    }));
    const names: Record<string, string> = {};
    for (const app of apps) {
      if (app.id != null) {
        names[String(app.id)] = app.name ?? `#${app.id}`;
      }
    }
    appNames.value = names;
  } catch {
    // 业务应用列表不可用时不阻断菜单维护，列内退化为「通用」/占位
    appOptions.value = [];
  }
}

onMounted(() => {
  void loadBusinessApps();
});

/** 按域拆分；缺失域的旧数据按管理端处理（与领域默认值一致） */
function splitByDomain(rows: Menu[]): Record<MenuDomain, Menu[]> {
  return {
    [MENU_DOMAINS.admin]: rows.filter((row) => row.domain !== MENU_DOMAINS.biz),
    [MENU_DOMAINS.biz]: rows.filter((row) => row.domain === MENU_DOMAINS.biz),
  };
}

/** 页签计数口径：当前筛选下的顶级节点数 */
function countTopLevel(rows: Menu[]) {
  return rows.filter((row) => Number(row.parentId) === 0).length;
}

/**
 * 把被筛掉的目录祖先补回，避免叶子菜单被顶成根节点。
 * 与后端 FilterAppRoutes 的"种子 + 目录闭包"同构。
 */
function withAncestors(rows: Menu[], universe: Menu[]): Menu[] {
  const kept = new Set(rows.map((row) => String(row.menuId)));
  const byId = new Map<string, Menu>();
  for (const row of universe) {
    byId.set(String(row.menuId), row);
  }
  let pending = rows.map((row) => String(row.parentId));
  while (pending.length > 0) {
    const next: string[] = [];
    for (const id of pending) {
      if (kept.has(id)) {
        continue;
      }
      const parent = byId.get(id);
      if (!parent) {
        continue;
      }
      kept.add(id);
      next.push(String(parent.parentId));
    }
    pending = next;
  }
  // 以服务端顺序（parentId/orderNum 升序）输出，保证同级节点顺序稳定
  return universe.filter((row) => kept.has(String(row.menuId)));
}

/** 业务域专有筛选（应用归属 / APP 入口）：行级筛选会打断父子链，需补回祖先 */
function applyDomainFilters(rows: Menu[], values: Record<string, any>): Menu[] {
  if (activeDomain.value !== MENU_DOMAINS.biz) {
    return rows;
  }
  const appId = values.businessAppId;
  // APP 入口筛选取值为 'true' / 'false'（字符串），空值表示不限
  const mobileFilter =
    values.mobile === undefined ||
    values.mobile === null ||
    values.mobile === ''
      ? null
      : values.mobile === true || values.mobile === 'true';
  const filtered = rows.filter((row) => {
    if (appId === MENU_APP_UNASSIGNED && row.businessAppId != null) {
      return false;
    }
    if (
      appId != null &&
      appId !== '' &&
      appId !== MENU_APP_UNASSIGNED &&
      String(row.businessAppId ?? '') !== String(appId)
    ) {
      return false;
    }
    if (mobileFilter !== null && row.mobile !== mobileFilter) {
      return false;
    }
    return true;
  });
  return filtered.length === rows.length
    ? filtered
    : withAncestors(filtered, rows);
}

const gridOptions = withDefaultVxeGridOptions<Menu>({
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {
    enabled: false,
  },
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async (_, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        tableLoading.value = true;
        try {
          // 一次查询同时产出两域计数与当前页签的树：计数与列表必须同源
          const allRows = await menuList({
            keyword: values.keyword,
            status: values.status,
            visible: values.visible,
          });
          const byDomain = splitByDomain(allRows);
          domainCounts.value = {
            [MENU_DOMAINS.admin]: countTopLevel(byDomain[MENU_DOMAINS.admin]),
            [MENU_DOMAINS.biz]: countTopLevel(byDomain[MENU_DOMAINS.biz]),
          };
          const domainRows = applyDomainFilters(
            byDomain[activeDomain.value],
            values,
          );
          // 手动转为树结构
          const treeData = listToTree(domainRows, {
            id: 'menuId',
            pid: 'parentId',
          });
          // 添加hasChildren字段
          eachTree(treeData, (item) => {
            item.hasChildren = !!(item.children && item.children.length > 0);
          });

          return { rows: treeData };
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
      tools: 'toolbar-right',
    },
  },
  rowConfig: {
    keyField: 'menuId',
    // 高亮点击行
    isCurrent: true,
  },
  /**
   * 开启虚拟滚动
   * 数据量小可以选择关闭
   * 如果遇到样式问题(空白、错位 滚动等)可以选择关闭虚拟滚动
   *
   * 由于已经重构为懒加载 不需要虚拟滚动(如果你觉得卡顿 依旧可以选择开启)
   */
  // scrollY: {
  //   enabled: true,
  //   gt: 0,
  // },
  treeConfig: {
    parentField: 'parentId',
    rowField: 'menuId',
    // 使用懒加载需要自行构造hasChild字段 不需要自动转换为树结构
    transform: false,
    // 刷新接口后 记录展开行的情况
    reserve: true,
    // 是否存在子节点的字段
    hasChildField: 'hasChildren',
    // 开启展开 懒加载
    lazy: true,
    // 懒加载方法 直接返回children
    loadMethod: async ({ row }) => row.children ?? [],
  },
  id: 'system-menu-index',
});

const gridEvents: VxeGridListeners = {
  cellDblclick: (e) => {
    const { row = {} } = e;
    if (!row?.children) {
      return;
    }
    const isExpanded = row?.expand;
    tableRef.value?.setTreeExpand(row, !isExpanded);
    row.expand = !isExpanded;
  },
  // 需要监听使用箭头展开的情况 否则展开/折叠的数据不一致
  toggleTreeExpand: (e) => {
    const { row = {}, expanded } = e;
    row.expand = expanded;
  },
};

const tableRef = useTemplateRef<VxeGridInstance<Menu>>('tableRef');
const { query, reload } = useTableQuery(searchFormRef, tableRef);

/** 切页签：只在本页内切换，清掉跨域残留（展开态、级联删除开关）后重新查询 */
async function handleDomainChange(value: unknown) {
  const domain =
    value === MENU_DOMAINS.biz ? MENU_DOMAINS.biz : MENU_DOMAINS.admin;
  if (domain === activeDomain.value) {
    return;
  }
  activeDomain.value = domain;
  cascadingDeletion.value = false;
  tableRef.value?.setAllTreeExpand(false);
  await query();
}

const [MenuDrawer, drawerApi] = useVbenDrawer({
  connectedComponent: menuDrawer,
});

const [MenuImportModal, importModalApi] = useVbenModal({
  connectedComponent: menuImportModal,
});

function handleAdd() {
  drawerApi.setData({ domain: activeDomain.value });
  drawerApi.open();
}

function handleImport() {
  importModalApi.open();
}

function handleImported(record: Partial<Menu>) {
  drawerApi.setData({ record, update: false });
  drawerApi.open();
}

function handleSubAdd(row: Menu) {
  const { menuId } = row;
  // 子菜单不能跨域：默认域跟随父行，避免在业务端页签新增出管理端菜单
  drawerApi.setData({
    domain: row.domain ?? activeDomain.value,
    id: menuId,
    update: false,
  });
  drawerApi.open();
}

async function handleEdit(record: Menu) {
  drawerApi.setData({ id: record.menuId, update: true });
  drawerApi.open();
}

async function handleDelete(row: Menu) {
  if (cascadingDeletion.value) {
    // 级联删除
    const menuAndChildren: Menu[] = treeToList([row], { id: 'menuId' });
    await menuCascadeRemove(menuAndChildren.map((item) => item.menuId));
  } else {
    // 单删除
    await menuRemove([row.menuId]);
  }
  // 取消该行选中状态，避免 reserve 记录残留
  tableRef.value?.setCheckboxRow(row, false);
  await query();
}

function removeConfirmTitle(row: Menu) {
  const menuName = t(row.menuName);
  if (!cascadingDeletion.value) {
    return t('pages.system.menu.removeConfirm', { name: menuName });
  }
  const menuAndChildren = treeToList([row], { id: 'menuId' });
  if (menuAndChildren.length === 1) {
    return t('pages.system.menu.removeConfirm', { name: menuName });
  }
  return t('pages.system.menu.removeConfirmChildren', {
    count: menuAndChildren.length - 1,
    name: menuName,
  });
}

/**
 * 编辑/添加成功后刷新表格，并按"记录所属域"落位：
 * 跨页签新增（如在管理端页签建了业务端菜单）不应让用户以为菜单丢了
 */
async function afterEditOrAdd(domain?: string) {
  const target =
    domain === MENU_DOMAINS.biz ? MENU_DOMAINS.biz : MENU_DOMAINS.admin;
  if (target === activeDomain.value) {
    await query();
    return;
  }
  await handleDomainChange(target);
}

/**
 * 全部展开/折叠
 * @param expand 是否展开
 */
function setExpandOrCollapse(expand: boolean) {
  eachTree(tableRef.value?.getData() ?? [], (item) => (item.expand = expand));
  tableRef.value?.setAllTreeExpand(expand);
}

/**
 * 与后台逻辑相同
 * 只有租户管理和超级管理能访问菜单管理
 * 注意: 只有超管才能对菜单进行`增删改`操作
 * 注意: 只有超管才能对菜单进行`增删改`操作
 * 注意: 只有超管才能对菜单进行`增删改`操作
 */
const { hasAccessByRoles } = useAccess();
const isAdmin = computed(() => {
  return hasAccessByRoles([ADMIN_ROLE_KEY, SUPERADMIN_ROLE_KEY]);
});

function handleSearchSubmit(data: Record<string, any>) {
  reload(data);
}

function handleSearchReset() {
  reload();
}
</script>

<template>
  <Page v-if="isAdmin" :auto-content-height="true">
    <Spin
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
      :spinning="tableLoading"
      size="large"
      :delay="300"
    >
      <div class="flex h-full flex-col gap-3">
        <MenuSearchForm
          ref="searchFormRef"
          :app-options="appOptions"
          :domain="activeDomain"
          @submit="handleSearchSubmit"
          @reset="handleSearchReset"
        >
          <template #toolbar>
            <Space>
              <a-button
                :icon="h(PlusOutlined)"
                type="primary"
                v-access:code="['system:menu:add']"
                v-access:role="[SUPERADMIN_ROLE_KEY]"
                @click="handleAdd"
              >
                {{ $t('pages.common.add') }}
              </a-button>
              <a-button
                color="green"
                variant="solid"
                :icon="h(SettingOutlined)"
                v-access:code="['system:menu:add']"
                v-access:role="[SUPERADMIN_ROLE_KEY]"
                @click="handleImport"
              >
                {{ $t('pages.system.menu.importConfig') }}
              </a-button>
            </Space>
          </template>
        </MenuSearchForm>
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            class="pt-0 pb-2"
            v-bind="gridOptions"
            v-on="gridEvents"
          >
            <template #toolbar-left>
              <Segmented
                :options="domainOptions"
                :value="activeDomain"
                @change="handleDomainChange"
              />
              <div class="ml-2 text-[13px] text-[#999]">
                {{ domainHint }}
              </div>
            </template>
            <template #toolbar-right>
              <Space>
                <Tooltip :title="$t('pages.system.menu.cascadeDeleteTip')">
                  <div
                    v-access:role="[SUPERADMIN_ROLE_KEY]"
                    v-access:code="['system:menu:remove']"
                    class="mr-2 flex items-center"
                  >
                    <span class="mr-2 text-sm text-[#666666]">
                      {{ $t('pages.system.menu.cascadeDelete') }}
                    </span>
                    <Switch v-model:checked="cascadingDeletion" />
                  </div>
                </Tooltip>

                <a-button
                  :icon="h(MenuFoldOutlined)"
                  @click="setExpandOrCollapse(false)"
                >
                  {{ $t('pages.common.collapse') }}
                </a-button>
              </Space>
            </template>
            <template #app="{ row }">
              <Space :size="4" wrap>
                <Tag
                  :color="row.domain === MENU_DOMAINS.biz ? 'green' : 'default'"
                >
                  {{
                    row.domain === MENU_DOMAINS.biz
                      ? $t('pages.system.menu.domainBizTag')
                      : $t('pages.common.adminDomain')
                  }}
                </Tag>
                <template v-if="row.domain === MENU_DOMAINS.biz">
                  <Tag v-if="row.businessAppId != null">
                    {{
                      appNames[String(row.businessAppId)] ??
                      `#${row.businessAppId}`
                    }}
                  </Tag>
                  <Tag v-else>{{ $t('pages.system.menu.generic') }}</Tag>
                </template>
                <Tag v-if="row.mobile" color="blue">APP</Tag>
              </Space>
            </template>
            <template #action="{ row }">
              <Space>
                <action-button
                  v-access:code="['system:menu:edit']"
                  v-access:role="[SUPERADMIN_ROLE_KEY]"
                  @click="handleEdit(row)"
                >
                  {{ $t('pages.common.edit') }}
                </action-button>
                <!-- '按钮类型'无法再添加子菜单 -->
                <action-button
                  v-if="row.menuType !== 'F'"
                  variant="link"
                  color="green"
                  v-access:code="['system:menu:add']"
                  v-access:role="[SUPERADMIN_ROLE_KEY]"
                  @click="handleSubAdd(row)"
                >
                  {{ $t('pages.common.add') }}
                </action-button>
                <Popconfirm
                  placement="left"
                  :title="removeConfirmTitle(row)"
                  @confirm="handleDelete(row)"
                >
                  <action-button
                    danger
                    v-access:code="['system:menu:remove']"
                    v-access:role="[SUPERADMIN_ROLE_KEY]"
                    @click.stop=""
                  >
                    {{ $t('pages.common.delete') }}
                  </action-button>
                </Popconfirm>
              </Space>
            </template>
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>
        </div>
      </div>
    </Spin>
    <MenuDrawer @reload="afterEditOrAdd" />
    <MenuImportModal @import="handleImported" />
  </Page>
  <Fallback
    v-else
    :description="$t('pages.system.menu.noPermission')"
    status="403"
  />
</template>
