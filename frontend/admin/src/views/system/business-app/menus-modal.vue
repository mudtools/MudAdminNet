<script setup lang="ts">
import type { ID, IDS } from '@/api/common';
import type { TreeProps } from 'antdv-next';

import type { BusinessAppMenuNode, BusinessAppMenuText } from './menus-tree';

import { computed, ref } from 'vue';

import { businessAppUpdateMenus } from '@/api/system/business-app';
import { menuList } from '@/api/system/menu';
import { useVbenModal } from '@/components';
import { useBeforeCloseDiff } from '@/utils/popup';
import { useI18n } from '@mud/ui/locales';
import { Alert, Empty, Spin, Tree } from 'antdv-next';

import {
  buildBusinessAppMenuTree,
  canSaveMenuSelection,
  collectDisabledMenuIds,
  filterSelectableMenuIds,
  isMenuSelectionDirty,
} from './menus-tree';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const appId = ref<string>();
const appName = ref('');
const appStatus = ref<string>();
const version = ref<number>();
const loading = ref(false);
const checkedKeys = ref<string[]>([]);
const treeData = ref<BusinessAppMenuNode[]>([]);

/** 打开弹窗时的可选项快照，用于未保存关闭确认 */
let initialKeys: string[] = [];

const { onBeforeClose, markInitialized, resetInitialized } = useBeforeCloseDiff(
  {
    compare: () => !isMenuSelectionDirty(checkedKeys.value, initialKeys),
    currentGetter: () => '',
    initializedGetter: () => '',
  },
);

const menuText: BusinessAppMenuText = {
  disabled: (name) => t('pages.system.businessApp.menuDisabled', { name }),
  ownedByOther: (name) =>
    t('pages.system.businessApp.menuOwnedByOther', { name }),
};

const [BasicModal, modalApi] = useVbenModal({
  onBeforeClose,
  onClosed: reset,
  onConfirm: handleConfirm,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const data = modalApi.getData() as {
      id?: ID;
      menuIds?: IDS;
      name?: string;
      status?: string;
      version?: number;
    };
    appId.value = data.id == null ? undefined : String(data.id);
    appName.value = data.name ?? '';
    appStatus.value = data.status;
    version.value = data.version;
    checkedKeys.value = (data.menuIds ?? []).map(String);
    await loadMenus();
    checkedKeys.value = filterSelectableMenuIds(
      checkedKeys.value,
      disabledIds.value,
    );
    initialKeys = [...checkedKeys.value];
    await markInitialized();
  },
});

async function loadMenus() {
  loading.value = true;
  try {
    // 不过滤状态：停用菜单与停用祖先也要展示（仅作层级上下文，不可选）
    const rows = await menuList();
    const bizMenus = rows.filter(
      (menu) =>
        menu.domain === 'biz' &&
        (menu.menuType === 'M' || menu.menuType === 'C'),
    );
    treeData.value = buildBusinessAppMenuTree(bizMenus, appId.value, menuText);
  } finally {
    loading.value = false;
  }
}

const disabledIds = computed(() => collectDisabledMenuIds(treeData.value));

function handleCheck(keys: unknown) {
  const list = Array.isArray(keys)
    ? keys
    : ((keys as { checked?: unknown[] })?.checked ?? []);
  checkedKeys.value = filterSelectableMenuIds(
    list.map(String),
    disabledIds.value,
  );
}

async function handleConfirm() {
  if (!appId.value) {
    return;
  }
  if (!canSaveMenuSelection(appStatus.value, checkedKeys.value.length)) {
    window.message.warning(t('pages.system.businessApp.publishedClearBlocked'));
    return;
  }
  try {
    modalApi.lock(true);
    await businessAppUpdateMenus({
      id: appId.value,
      menuIds: checkedKeys.value,
      version: version.value,
    });
    initialKeys = [...checkedKeys.value];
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
  appStatus.value = undefined;
  version.value = undefined;
  checkedKeys.value = [];
  treeData.value = [];
  initialKeys = [];
  resetInitialized();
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
