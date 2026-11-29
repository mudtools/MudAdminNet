<script setup lang="ts">
import type { DeptTree } from '@/api/system/user/model';
import type {
  FlowStartScopeBo,
  FlowStartScopeConfig,
  FlowStartScopeInherited,
  FlowStartScopeTarget,
} from '@/api/workflow/start-scope';

import { computed, ref } from 'vue';

import { roleOptionSelect } from '@/api/system/role';
import { getDeptTree } from '@/api/system/user';
import {
  getFlowStartScope,
  saveFlowStartScope,
} from '@/api/workflow/start-scope';
import { useVbenModal } from '@/components';
import { useBeforeCloseDiff } from '@/utils/popup';
import { useUserOptions } from '@/views/system/business-app/user-options';
import {
  Alert,
  Divider,
  Empty,
  message,
  Select,
  Switch,
  Tag,
  TreeSelect,
} from 'antdv-next';

interface DeptTreeOption {
  children?: DeptTreeOption[];
  label: string;
  value: string;
}

const emit = defineEmits<{ reload: [] }>();

const emptyForm = (): FlowStartScopeBo => ({
  allUsers: false,
  deptIds: [],
  roleIds: [],
  userIds: [],
});

const form = ref<FlowStartScopeBo>(emptyForm());
const config = ref<FlowStartScopeConfig>();
const roleOptions = ref<{ label: string; value: string }[]>([]);
const deptTree = ref<DeptTreeOption[]>([]);
const deptNames = ref<Record<string, string>>({});
const {
  loadByIds,
  loading: userLoading,
  options: userOptions,
  search: searchUsers,
} = useUserOptions();

interface OpenTarget {
  id: string;
  target: FlowStartScopeTarget;
  title: string;
}

const target = ref<FlowStartScopeTarget>('definition');
const title = ref('发起范围');
const activeTarget = ref<OpenTarget>();
let openToken = 0;
const hasDirectScope = computed(
  () =>
    form.value.allUsers ||
    form.value.roleIds.length > 0 ||
    form.value.deptIds.length > 0 ||
    form.value.userIds.length > 0,
);

const formValueGetter = () => JSON.stringify(form.value);
const { markInitialized, onBeforeClose, resetInitialized } = useBeforeCloseDiff(
  {
    currentGetter: formValueGetter,
    initializedGetter: formValueGetter,
  },
);

function toDeptTree(rows: DeptTree[]): DeptTreeOption[] {
  return rows.map((row) => ({
    label: row.label,
    value: String(row.id),
    children: row.children ? toDeptTree(row.children) : undefined,
  }));
}

function collectDeptNames(rows: DeptTree[]) {
  for (const row of rows) {
    deptNames.value[String(row.id)] = row.label;
    if (row.children) {
      collectDeptNames(row.children);
    }
  }
}

async function loadLookups(scope: FlowStartScopeConfig, token: number) {
  const allUserIds = [
    ...scope.userIds,
    ...scope.inherited.flatMap((item) => item.userIds),
  ];
  const [roles, depts] = await Promise.all([
    roleOptionSelect().catch(() => []),
    getDeptTree().catch(() => []),
    loadByIds(allUserIds).catch(() => undefined),
  ]);
  if (token !== openToken) return;
  roleOptions.value = roles.map((role) => ({
    label: role.roleName,
    value: String(role.roleId),
  }));
  deptNames.value = {};
  collectDeptNames(depts);
  deptTree.value = toDeptTree(depts);
}

const roleNames = computed(() =>
  Object.fromEntries(roleOptions.value.map((item) => [item.value, item.label])),
);
const userNames = computed(() =>
  Object.fromEntries(
    userOptions.value.map((item) => [String(item.value), item.label]),
  ),
);

function labels(ids: string[], names: Record<string, string>) {
  return ids.map((id) => names[id] ?? id);
}

function describeScope(scope: FlowStartScopeBo | FlowStartScopeInherited) {
  if (scope.allUsers) return '全员';
  const parts: string[] = [];
  if (scope.roleIds.length > 0) {
    parts.push(`角色：${labels(scope.roleIds, roleNames.value).join('、')}`);
  }
  if (scope.deptIds.length > 0) {
    parts.push(`部门：${labels(scope.deptIds, deptNames.value).join('、')}`);
  }
  if (scope.userIds.length > 0) {
    parts.push(`用户：${labels(scope.userIds, userNames.value).join('、')}`);
  }
  return parts.join('；') || '未配置';
}

const [BasicModal, modalApi] = useVbenModal({
  onBeforeClose,
  onClosed() {
    openToken += 1;
    activeTarget.value = undefined;
    form.value = emptyForm();
    config.value = undefined;
    roleOptions.value = [];
    deptTree.value = [];
    deptNames.value = {};
    resetInitialized();
  },
  async onOpenChange(isOpen) {
    const token = ++openToken;
    if (!isOpen) {
      activeTarget.value = undefined;
      return;
    }
    const data = modalApi.getData<OpenTarget>();
    const snapshot = { ...data };
    activeTarget.value = snapshot;
    target.value = snapshot.target;
    title.value = snapshot.title;
    form.value = emptyForm();
    config.value = undefined;
    roleOptions.value = [];
    deptTree.value = [];
    deptNames.value = {};
    resetInitialized();
    modalApi.modalLoading(true);
    try {
      const scope = await getFlowStartScope(snapshot.target, snapshot.id);
      if (token !== openToken) return;
      const nextForm: FlowStartScopeBo = {
        allUsers: scope.allUsers,
        deptIds: scope.deptIds.map(String),
        roleIds: scope.roleIds.map(String),
        userIds: scope.userIds.map(String),
      };
      config.value = scope;
      form.value = nextForm;
      await markInitialized(JSON.stringify(nextForm));
      if (token === openToken) void loadLookups(scope, token);
    } catch (error) {
      if (token === openToken) {
        config.value = undefined;
        form.value = emptyForm();
        message.error(
          error instanceof Error ? error.message : '发起范围加载失败',
        );
      }
    } finally {
      if (token === openToken) modalApi.modalLoading(false);
    }
  },
  onConfirm: handleConfirm,
});

async function handleConfirm() {
  const snapshot = activeTarget.value;
  if (!snapshot || !config.value) return;
  const token = openToken;
  const payload: FlowStartScopeBo = {
    allUsers: form.value.allUsers,
    deptIds: [...new Set(form.value.deptIds.map(String))],
    roleIds: [...new Set(form.value.roleIds.map(String))],
    userIds: [...new Set(form.value.userIds.map(String))],
  };
  modalApi.lock(true);
  try {
    await saveFlowStartScope(snapshot.target, snapshot.id, payload);
    emit('reload');
    if (token === openToken) {
      resetInitialized();
      modalApi.close();
    }
  } catch (error) {
    console.error(error);
  } finally {
    modalApi.lock(false);
  }
}

function updateIds(key: 'deptIds' | 'roleIds' | 'userIds', value: unknown) {
  form.value[key] = (Array.isArray(value) ? value : value ? [value] : []).map(
    String,
  );
}

function updateAllUsers(checked: unknown) {
  const enabled = checked === true || checked === 'true';
  form.value.allUsers = enabled;
  if (enabled) {
    form.value.deptIds = [];
    form.value.roleIds = [];
    form.value.userIds = [];
  }
}
</script>

<template>
  <BasicModal :fullscreen-button="false" :title="title" :width="760">
    <div v-if="config" class="flex flex-col gap-4">
      <Alert
        :message="
          config.unconfiguredPolicy === 'Everyone'
            ? '未配置直接范围且未命中分类范围时，所有具备发起权限的用户可发起。'
            : '未配置直接范围且未命中分类范围时，仅超级管理员可发起。'
        "
        type="info"
        show-icon
      />
      <div class="flex items-center gap-3">
        <Switch :checked="form.allUsers" @update:checked="updateAllUsers" />
        <div>
          <div class="font-medium">全员可发起</div>
          <div class="text-xs opacity-60">
            开启后不能同时指定角色、部门或用户
          </div>
        </div>
      </div>
      <div v-if="!form.allUsers" class="grid grid-cols-1 gap-4">
        <div>
          <div class="mb-2 font-medium">角色</div>
          <Select
            :options="roleOptions"
            :value="form.roleIds"
            allow-clear
            class="w-full"
            mode="multiple"
            option-filter-prop="label"
            placeholder="选择角色，多选取并集"
            show-search
            @update:value="updateIds('roleIds', $event)"
          />
        </div>
        <div>
          <div class="mb-2 font-medium">部门</div>
          <TreeSelect
            :tree-data="deptTree"
            :value="form.deptIds"
            allow-clear
            class="w-full"
            mode="multiple"
            placeholder="选择部门，包含下级部门"
            show-search
            tree-default-expand-all
            tree-node-filter-prop="label"
            @update:value="updateIds('deptIds', $event)"
          />
        </div>
        <div>
          <div class="mb-2 font-medium">用户</div>
          <Select
            :filter-option="false"
            :loading="userLoading"
            :options="userOptions"
            :value="form.userIds"
            allow-clear
            class="w-full"
            mode="multiple"
            placeholder="输入昵称或账号搜索用户"
            show-search
            @search="searchUsers"
            @update:value="updateIds('userIds', $event)"
          />
        </div>
      </div>
      <Alert
        v-if="!hasDirectScope"
        message="直接范围为空：保存后删除本层级配置，再按默认策略或分类继承生效。"
        type="warning"
        show-icon
      />
      <template v-if="target === 'definition'">
        <Divider>分类继承（只读）</Divider>
        <div v-if="config.inherited.length > 0" class="flex flex-col gap-3">
          <div
            v-for="item in config.inherited"
            :key="item.categoryId"
            class="rounded-lg border border-solid p-3"
          >
            <div class="mb-2 font-medium">
              {{ item.categoryName || '未命名分类' }}
              <span class="ml-2 text-xs opacity-50">{{ item.categoryId }}</span>
            </div>
            <div class="flex flex-wrap gap-1">
              <Tag>{{ describeScope(item) }}</Tag>
            </div>
          </div>
          <div class="text-xs opacity-60">
            分类继承与直接配置取并集；修改继承规则请前往流程分类页面。
          </div>
        </div>
        <Empty
          v-else
          :description="
            hasDirectScope
              ? '没有命中的分类继承规则'
              : '没有直接配置或分类继承规则'
          "
          :image="Empty.PRESENTED_IMAGE_SIMPLE"
        />
      </template>
    </div>
  </BasicModal>
</template>
