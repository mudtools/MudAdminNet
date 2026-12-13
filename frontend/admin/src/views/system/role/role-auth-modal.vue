<script setup lang="ts">
import type { ID, IDS } from '@/api/common';
import type { MenuOption } from '@/api/system/menu/model';
import type { DeptOption } from '@/api/system/role/model';
import type { MenuDomain } from '@mud/foundation';

import type { EffectivePermissionsResult } from './effective-permissions';

import { computed, h, nextTick, reactive, ref, watch } from 'vue';

import {
  roleDeptTree,
  roleInfo,
  roleMenuTreeSelect,
  roleSetDataScope,
  roleSetMenus,
} from '@/api/system/role';
import { useVbenModal } from '@/components';
import { MenuSelectTable, TreeSelectPanel } from '@/components/tree';
import { $t } from '@/locales';
import { cloneDeep, eachTree } from '@/utils';
import { useBeforeCloseDiff } from '@/utils/popup';
import { SaveOutlined } from '@antdv-next/icons';
import { MENU_DOMAINS, PERMISSION_DEPENDENCIES } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  Descriptions,
  DescriptionsItem,
  Segmented,
  Select,
  Tag,
} from 'antdv-next';

import { resolveDeptScopeIds } from './auth-payload';
import { authScopeOptions } from './data';
import { buildEffectivePermissions } from './effective-permissions';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

/** 数据权限选项：词条 key → 当前语言文案 */
const authScopeSelectOptions = computed(() =>
  authScopeOptions.map((item) => ({ ...item, label: $t(item.label) })),
);

/**
 * 一级三页签：管理端菜单 / 业务端·APP 菜单 / 数据权限。
 * 菜单按域裁剪、按域独立保存（只替换本域关联），数据权限与菜单授权解耦。
 * 保存接口会回传新版本号，这里写回表单，保证连续保存多个页签不会撞乐观锁。
 */
type TabKey = 'data' | 'effective' | MenuDomain;

const activeTab = ref<TabKey>(MENU_DOMAINS.admin);
const tabOptions = computed<{ label: string; value: TabKey }[]>(() => [
  { label: t('pages.system.role.adminMenuTab'), value: MENU_DOMAINS.admin },
  { label: t('pages.system.role.bizMenuTab'), value: MENU_DOMAINS.biz },
  { label: t('pages.system.role.dataScopeTab'), value: 'data' },
  { label: t('pages.system.role.effectiveTab'), value: 'effective' },
]);
const menuDomains: MenuDomain[] = [MENU_DOMAINS.admin, MENU_DOMAINS.biz];

interface RolePermissionData {
  roleId?: ID;
  roleKey?: string;
  roleName?: string;
  /** 菜单树选择项是否关联显示（角色级，两域共用一个值） */
  menuCheckStrictly: boolean;
  dataScope?: string;
  deptCheckStrictly: boolean;
  deptIds: IDS;
  /** 乐观锁版本号（每次保存后由接口回传的最新值覆盖） */
  version?: number;
}

function getDefaultValues(): RolePermissionData {
  return {
    deptCheckStrictly: true,
    deptIds: [],
    menuCheckStrictly: true,
  };
}

const formData = ref<RolePermissionData>(getDefaultValues());

interface DomainMenuState {
  checkedKeys: IDS;
  loaded: boolean;
  menus: MenuOption[];
}

const menuStates = reactive<Record<MenuDomain, DomainMenuState>>({
  [MENU_DOMAINS.admin]: { checkedKeys: [], loaded: false, menus: [] },
  [MENU_DOMAINS.biz]: { checkedKeys: [], loaded: false, menus: [] },
});

const adminTableRef = ref<InstanceType<typeof MenuSelectTable>>();
const bizTableRef = ref<InstanceType<typeof MenuSelectTable>>();

function tableRefOf(domain: MenuDomain) {
  return domain === MENU_DOMAINS.admin ? adminTableRef : bizTableRef;
}

function checkedKeysOf(domain: MenuDomain): IDS {
  return (
    tableRefOf(domain).value?.getCheckedKeys?.() ??
    menuStates[domain].checkedKeys
  );
}

// 数据权限
let deptTreeData: DeptOption[] = [];
const deptTree = ref<DeptOption[]>([]);

const saving = ref(false);

/** 自定义数据权限空部门：会生成恒假谓词（"保存成功但看不到任何数据"），前后端双拒 */
const customDeptMissing = computed(
  () => formData.value.dataScope === '2' && formData.value.deptIds.length === 0,
);

/**
 * 未保存改动按页签独立跟踪（每个页签独立保存）：
 * - 各菜单域的勾选变化只标记本页签；
 * - "是否关联"是角色级设置，随任一菜单页签保存时落库，单独记一笔；
 * - 数据权限（范围/部门）单独一页签。
 * 用脏标记而非整表单快照对比，避免两个陷阱：切换页签懒加载授权树被误判为改动；
 * 保存 A 页签后重置整体快照，把 B 页签的真实改动一起丢掉。
 */
const dirty = reactive({
  admin: false,
  biz: false,
  data: false,
  strict: false,
});

function hasUnsavedChanges() {
  return dirty.admin || dirty.biz || dirty.data || dirty.strict;
}

function resetDirty() {
  dirty.admin = false;
  dirty.biz = false;
  dirty.data = false;
  dirty.strict = false;
}

function markMenuDirty(domain: MenuDomain) {
  dirty[domain] = true;
}

function markDataDirty() {
  dirty.data = true;
}

const { onBeforeClose, markInitialized, resetInitialized } = useBeforeCloseDiff(
  {
    currentGetter: () => '',
    initializedGetter: () => '',
    compare: () => !hasUnsavedChanges(),
  },
);

const [BasicModal, modalApi] = useVbenModal({
  width: 820,
  fullscreenButton: true,
  onBeforeClose,
  onConfirm: handleClose,
  onClosed: handleClosed,
  onOpenChange: async (isOpen) => {
    if (!isOpen) {
      return null;
    }
    modalApi.modalLoading(true);
    activeTab.value = MENU_DOMAINS.admin;
    resetDirty();
    for (const domain of menuDomains) {
      menuStates[domain].loaded = false;
      menuStates[domain].menus = [];
      menuStates[domain].checkedKeys = [];
    }

    const { id } = modalApi.getData() as { id: ID };

    const [record, deptResp] = await Promise.all([
      roleInfo(id),
      roleDeptTree(id),
    ]);

    formData.value = {
      roleId: record.roleId,
      roleName: record.roleName,
      roleKey: record.roleKey,
      menuCheckStrictly: record.menuCheckStrictly,
      dataScope: record.dataScope,
      deptCheckStrictly: record.deptCheckStrictly,
      deptIds: deptResp.checkedKeys,
      version: record.version,
    };

    deptTreeData = deptResp.depts;
    deptTree.value = deptResp.depts;

    await ensureMenuTree(MENU_DOMAINS.admin);
    await markInitialized();
    modalApi.modalLoading(false);
  },
});

/** 按域懒加载授权树（每个页签一次请求，树与勾选集合都只含本域） */
async function ensureMenuTree(domain: MenuDomain) {
  const state = menuStates[domain];
  if (state.loaded || formData.value.roleId == null) {
    return;
  }
  const resp = await roleMenuTreeSelect(formData.value.roleId, domain);
  eachTree(resp.menus, (node) => {
    node.label = $t(node.label);
  });
  state.menus = resp.menus;
  await nextTick();
  state.checkedKeys = resp.checkedKeys;
  state.loaded = true;
}

const effectiveResult = ref<EffectivePermissionsResult>();

/** 数据范围摘要：档位文案 + 自定义档位的部门数 */
const dataScopeSummary = computed(() => {
  const found = authScopeOptions.find(
    (item) => item.value === formData.value.dataScope,
  );
  return found ? $t(found.label) : String(formData.value.dataScope ?? '');
});

/** 有效权限页签：两域树都加载完，再按当前勾选实时计算（只读预览，不落库、不改勾选） */
async function loadEffectivePermissions() {
  await Promise.all(menuDomains.map((domain) => ensureMenuTree(domain)));
  effectiveResult.value = buildEffectivePermissions({
    dataScope: formData.value.dataScope,
    dependencies: PERMISSION_DEPENDENCIES,
    deptIds: formData.value.deptIds,
    domains: menuDomains.map((domain) => ({
      checkedKeys: checkedKeysOf(domain),
      domain,
      menus: menuStates[domain].menus,
    })),
  });
}

watch(activeTab, (value) => {
  if (value === 'effective') {
    void loadEffectivePermissions();
    return;
  }
  if (value !== 'data') {
    void ensureMenuTree(value);
  }
});

function handleClose() {
  modalApi.close();
}

function handleMenuCheckStrictlyChange(value: boolean) {
  formData.value.menuCheckStrictly = value;
  // 关联模式随菜单授权一起落库，保存任一菜单页签后即视为已保存
  dirty.strict = true;
}

async function saveMenus(domain: MenuDomain) {
  const roleId = formData.value.roleId;
  if (roleId == null) {
    return;
  }
  saving.value = true;
  try {
    const version = await roleSetMenus({
      domain,
      menuCheckStrictly: formData.value.menuCheckStrictly,
      menuIds: checkedKeysOf(domain),
      roleId,
      roleName: formData.value.roleName,
      version: formData.value.version,
    });
    applyVersion(version);
    window.message.success(
      domain === MENU_DOMAINS.admin
        ? t('pages.system.role.adminSaved')
        : t('pages.system.role.bizSaved'),
    );
    // 只清理本页签（含随本页签落库的关联模式），另一页签的未保存改动继续提示
    dirty[domain] = false;
    dirty.strict = false;
    emit('reload');
  } finally {
    saving.value = false;
  }
}

async function saveDataScope() {
  const roleId = formData.value.roleId;
  if (roleId == null) {
    return;
  }
  // 自定义数据权限空部门会生成恒假谓词（"保存成功但看不到任何数据"），前后端双拒
  if (formData.value.dataScope === '2' && formData.value.deptIds.length === 0) {
    window.message.warning(t('pages.system.role.customDeptRequired'));
    return;
  }
  saving.value = true;
  try {
    const data = cloneDeep(formData.value);
    const deptIds = resolveDeptScopeIds(
      data.dataScope,
      data.deptCheckStrictly,
      data.deptIds,
      deptTreeData,
    );

    const version = await roleSetDataScope({
      dataScope: data.dataScope,
      deptCheckStrictly: data.deptCheckStrictly,
      deptIds,
      roleId,
      roleName: data.roleName,
      version: data.version,
    });
    applyVersion(version);
    window.message.success(t('pages.system.role.dataScopeSaved'));
    dirty.data = false;
    emit('reload');
  } finally {
    saving.value = false;
  }
}

/** 保存接口回传最新版本号：写回表单，后续页签保存沿用，避免第二次保存撞 CAS */
function applyVersion(version?: null | number | string) {
  const parsed = Number(version);
  if (Number.isFinite(parsed) && parsed > 0) {
    formData.value.version = parsed;
  }
}

function handleClosed() {
  formData.value = getDefaultValues();
  for (const domain of menuDomains) {
    menuStates[domain].loaded = false;
    menuStates[domain].menus = [];
    menuStates[domain].checkedKeys = [];
  }
  deptTree.value = [];
  deptTreeData = [];
  resetDirty();
  resetInitialized();
}
</script>

<template>
  <BasicModal :title="$t('pages.system.role.assignTitle')">
    <div class="flex flex-col gap-4">
      <!-- 角色信息 -->
      <Descriptions :column="1" size="small" bordered>
        <DescriptionsItem :label="$t('pages.system.role.name')">
          {{ formData.roleName }}
        </DescriptionsItem>
        <DescriptionsItem :label="$t('pages.system.role.keyLabel')">
          {{ formData.roleKey }}
        </DescriptionsItem>
      </Descriptions>

      <!-- 分段器：菜单按域分页签，数据权限独立 -->
      <Segmented v-model:value="activeTab" :options="tabOptions" block />

      <!-- 菜单权限：管理端 / 业务端各一棵域裁剪树 -->
      <div
        v-show="activeTab === MENU_DOMAINS.admin"
        class="flex flex-col gap-2"
      >
        <div class="flex items-center justify-between text-xs opacity-70">
          <span>{{ $t('pages.system.role.adminMenuTip') }}</span>
          <Button
            :icon="h(SaveOutlined)"
            :loading="saving"
            size="small"
            type="primary"
            @click="saveMenus(MENU_DOMAINS.admin)"
          >
            {{ $t('pages.system.role.saveTab') }}
          </Button>
        </div>
        <div class="h-[500px] max-h-[60vh]">
          <MenuSelectTable
            ref="adminTableRef"
            :association="formData.menuCheckStrictly"
            :checked-keys="menuStates[MENU_DOMAINS.admin].checkedKeys"
            :menus="menuStates[MENU_DOMAINS.admin].menus"
            @change="markMenuDirty(MENU_DOMAINS.admin)"
            @update:association="handleMenuCheckStrictlyChange"
          />
        </div>
      </div>

      <div v-show="activeTab === MENU_DOMAINS.biz" class="flex flex-col gap-2">
        <div class="flex items-center justify-between text-xs opacity-70">
          <span>{{ $t('pages.system.role.bizMenuTip') }}</span>
          <Button
            :icon="h(SaveOutlined)"
            :loading="saving"
            size="small"
            type="primary"
            @click="saveMenus(MENU_DOMAINS.biz)"
          >
            {{ $t('pages.system.role.saveTab') }}
          </Button>
        </div>
        <div class="h-[500px] max-h-[60vh]">
          <MenuSelectTable
            ref="bizTableRef"
            :association="formData.menuCheckStrictly"
            :checked-keys="menuStates[MENU_DOMAINS.biz].checkedKeys"
            :menus="menuStates[MENU_DOMAINS.biz].menus"
            @change="markMenuDirty(MENU_DOMAINS.biz)"
            @update:association="handleMenuCheckStrictlyChange"
          />
        </div>
      </div>

      <!-- 数据权限 -->
      <div v-show="activeTab === 'data'" class="flex flex-col gap-4">
        <Alert
          v-if="customDeptMissing"
          :message="$t('pages.system.role.customDeptRequired')"
          show-icon
          type="warning"
        />
        <div class="flex items-center justify-between text-xs opacity-70">
          <span>{{ $t('pages.system.role.dataScopeTip') }}</span>
          <Button
            :disabled="customDeptMissing"
            :icon="h(SaveOutlined)"
            :loading="saving"
            size="small"
            type="primary"
            @click="saveDataScope"
          >
            {{ $t('pages.system.role.saveTab') }}
          </Button>
        </div>
        <div>
          <div class="mb-1 text-sm">
            {{ $t('pages.system.role.scopeLabel') }}
          </div>
          <Select
            v-model:value="formData.dataScope"
            :options="authScopeSelectOptions"
            class="w-full"
            @change="markDataDirty"
          />
        </div>
        <div v-if="formData.dataScope === '2'">
          <div class="mb-1 text-sm">
            {{ $t('pages.system.role.deptPermission') }}
          </div>
          <TreeSelectPanel
            v-model:value="formData.deptIds"
            v-model:check-strictly="formData.deptCheckStrictly"
            :expand-all-on-init="true"
            :tree-data="deptTree"
            @update:check-strictly="markDataDirty"
            @update:value="markDataDirty"
          />
        </div>
      </div>

      <!-- 有效权限（只读预览：真实勾选 + 依赖自动补齐） -->
      <div
        v-show="activeTab === 'effective'"
        class="flex flex-col gap-3 text-sm"
      >
        <Alert
          :message="$t('pages.system.role.effectiveTip')"
          show-icon
          type="info"
        />
        <div class="text-xs opacity-70">
          {{ $t('pages.system.role.scopeLabel') }}：{{ dataScopeSummary }}
          <span v-if="formData.dataScope === '2'">
            ·
            {{
              $t('pages.system.role.effectiveDeptCount', {
                count: formData.deptIds.length,
              })
            }}
          </span>
        </div>
        <div
          v-for="group in effectiveResult?.groups ?? []"
          :key="`${group.domain}-${group.module}`"
          class="rounded border border-solid border-[var(--ant-color-border)] p-2"
        >
          <div class="mb-2 flex items-center gap-2 font-medium">
            <span>{{ group.module }}</span>
            <Tag color="blue">
              {{
                group.domain === MENU_DOMAINS.admin
                  ? $t('pages.common.adminDomain')
                  : $t('pages.common.bizDomain')
              }}
            </Tag>
          </div>
          <div class="flex flex-wrap gap-2">
            <Tag v-for="item in group.menus" :key="`m-${item.id}`">
              {{ item.label }}
            </Tag>
            <Tag
              v-for="item in group.buttons"
              :key="`b-${item.id}`"
              :color="item.auto ? 'gold' : 'green'"
            >
              {{ item.label }}
            </Tag>
          </div>
        </div>
        <div v-if="!effectiveResult?.groups.length" class="opacity-60">
          {{ $t('pages.system.role.effectiveEmpty') }}
        </div>
        <div
          v-if="effectiveResult?.autoAdded.length"
          class="text-xs opacity-70"
        >
          {{ $t('pages.system.role.effectiveAutoAdded') }}：
          <Tag
            v-for="item in effectiveResult.autoAdded"
            :key="`${item.source}-${item.code}`"
            color="gold"
          >
            {{ item.code }} ← {{ item.source }}
          </Tag>
        </div>
      </div>
    </div>
  </BasicModal>
</template>
