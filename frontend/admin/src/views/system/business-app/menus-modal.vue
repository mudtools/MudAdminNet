<script setup lang="ts">
import type { Menu } from '@/api/system/menu/model';
import type { TreeProps } from 'antdv-next';

import { computed, ref } from 'vue';

import { businessAppUpdateMenus } from '@/api/system/business-app';
import { menuList } from '@/api/system/menu';
import { useVbenModal } from '@/components';
import { useI18n } from '@mud/ui/locales';
import { Alert, Empty, Spin, Tree } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

interface MenuNode {
  children?: MenuNode[];
  disableCheckbox: boolean;
  id: string;
  label: string;
  menu: Menu;
}

const appId = ref<string>();
const appName = ref('');
const version = ref<number>();
const loading = ref(false);
const checkedKeys = ref<string[]>([]);
const treeData = ref<MenuNode[]>([]);

const [BasicModal, modalApi] = useVbenModal({
  onClosed: reset,
  onConfirm: handleConfirm,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const data = modalApi.getData() as {
      id?: number | string;
      menuIds?: (number | string)[];
      name?: string;
      version?: number;
    };
    appId.value = data.id == null ? undefined : String(data.id);
    appName.value = data.name ?? '';
    version.value = data.version;
    checkedKeys.value = (data.menuIds ?? []).map(String);
    await loadMenus();
  },
});

async function loadMenus() {
  loading.value = true;
  try {
    const rows = await menuList({ status: '0' });
    const bizMenus = rows.filter(
      (menu) =>
        menu.domain === 'biz' &&
        (menu.menuType === 'M' || menu.menuType === 'C'),
    );
    treeData.value = buildTree(bizMenus);
  } finally {
    loading.value = false;
  }
}

function buildTree(menus: Menu[]): MenuNode[] {
  const nodeById = new Map<string, MenuNode>();
  for (const menu of menus) {
    const id = String(menu.menuId);
    nodeById.set(id, {
      children: [],
      disableCheckbox:
        menu.businessAppId != null &&
        String(menu.businessAppId) !== String(appId.value),
      id,
      label:
        menu.businessAppId != null &&
        String(menu.businessAppId) !== String(appId.value)
          ? t('pages.system.businessApp.menuOwnedByOther', {
              name: menu.menuName,
            })
          : menu.menuName,
      menu,
    });
  }
  const roots: MenuNode[] = [];
  for (const node of nodeById.values()) {
    const parent = nodeById.get(String(node.menu.parentId));
    if (parent) {
      parent.children!.push(node);
    } else {
      roots.push(node);
    }
  }
  const prune = (nodes: MenuNode[]) => {
    for (const node of nodes) {
      node.children = node.children?.length ? node.children : undefined;
      if (node.children) {
        prune(node.children);
      }
    }
  };
  prune(roots);
  return roots;
}

const disabledIds = computed(() => {
  const ids: string[] = [];
  const walk = (nodes: MenuNode[]) => {
    for (const node of nodes) {
      if (node.disableCheckbox) {
        ids.push(node.id);
      }
      if (node.children) {
        walk(node.children);
      }
    }
  };
  walk(treeData.value);
  return ids;
});

function handleCheck(keys: unknown) {
  const list = Array.isArray(keys)
    ? keys
    : ((keys as { checked?: unknown[] })?.checked ?? []);
  checkedKeys.value = list
    .map(String)
    .filter(
      (key) => /^[1-9]\d*$/.test(key) && !disabledIds.value.includes(key),
    );
}

async function handleConfirm() {
  if (!appId.value) {
    return;
  }
  if (checkedKeys.value.length === 0) {
    window.message.warning(t('pages.system.businessApp.selectMenuRequired'));
    return;
  }
  try {
    modalApi.lock(true);
    await businessAppUpdateMenus({
      id: appId.value,
      menuIds: checkedKeys.value,
      version: version.value,
    });
    emit('reload');
    modalApi.close();
  } catch (error) {
    console.error(error);
  } finally {
    modalApi.lock(false);
  }
}

function reset() {
  appId.value = undefined;
  appName.value = '';
  version.value = undefined;
  checkedKeys.value = [];
  treeData.value = [];
}

const treeFieldNames: TreeProps['fieldNames'] = {
  children: 'children',
  key: 'id',
  title: 'label',
};
</script>

<template>
  <BasicModal
    :title="$t('pages.system.businessApp.menusTitle', { name: appName })"
    :width="620"
  >
    <Spin :spinning="loading">
      <div class="flex max-h-[60vh] flex-col gap-3 overflow-auto">
        <Alert
          :message="$t('pages.system.businessApp.menusAlert')"
          show-icon
          type="info"
        />
        <Tree
          v-if="treeData.length > 0"
          checkable
          default-expand-all
          :field-names="treeFieldNames"
          :tree-data="treeData"
          :checked-keys="checkedKeys"
          @check="handleCheck"
        />
        <Empty
          v-else
          :description="$t('pages.system.businessApp.noBizMenus')"
        />
      </div>
    </Spin>
  </BasicModal>
</template>
