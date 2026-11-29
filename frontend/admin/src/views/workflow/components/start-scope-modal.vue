<script setup lang="ts">
import type { DeptTree, User } from '@/api/system/user/model';
import type {
  FlowStartScopeBo,
  FlowStartScopeConfig,
  FlowStartScopeInherited,
  FlowStartScopeTarget,
} from '@/api/workflow/start-scope';

import { computed, ref } from 'vue';

import { roleOptionSelect } from '@/api/system/role';
import { getDeptTree, userList } from '@/api/system/user';
import {
  getFlowStartScope,
  saveFlowStartScope,
} from '@/api/workflow/start-scope';
import { useVbenModal } from '@/components';
import { DeptTreeSelect } from '@/components/dept-tree-select';
import { $t } from '@/locales';
import { useBeforeCloseDiff } from '@/utils/popup';
import { FORM_LABEL_COL } from '@mud/foundation';
import {
  Alert,
  Button,
  Collapse,
  CollapsePanel,
  Empty,
  Form,
  FormItem,
  message,
  Select,
  Switch,
  Tag,
} from 'antdv-next';

import userSelectModal from './user-select-modal.vue';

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
const deptNames = ref<Record<string, string>>({});
/** 已选用户的详情缓存：用于标签文案，缺失时回退为 id */
const userDetails = ref<Record<string, User>>({});

interface OpenTarget {
  id: string;
  name?: string;
  target: FlowStartScopeTarget;
}

const target = ref<FlowStartScopeTarget>('definition');
const targetName = ref('');
const activeTarget = ref<OpenTarget>();
let openToken = 0;

/** 部门树同时供选择器渲染与只读继承信息取名，同一次打开只请求一次 */
let deptTreeRequest: Promise<DeptTree[]> | undefined;

const title = computed(() => {
  const base = $t('pages.workflow.startScope.title');
  return targetName.value ? `${base} - ${targetName.value}` : base;
});

const policyText = computed(() =>
  config.value?.unconfiguredPolicy === 'Everyone'
    ? $t('pages.workflow.startScope.policyEveryone')
    : $t('pages.workflow.startScope.policyAdminOnly'),
);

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

const roleNames = computed(() =>
  Object.fromEntries(roleOptions.value.map((item) => [item.value, item.label])),
);

function labels(ids: string[], names: Record<string, string>) {
  return ids.map((id) => names[id] ?? id);
}

function describeScope(scope: FlowStartScopeBo | FlowStartScopeInherited) {
  if (scope.allUsers) {
    return $t('pages.workflow.startScope.scopeEveryone');
  }
  const separator = $t('pages.workflow.startScope.scopeSeparator');
  const parts: string[] = [];
  if (scope.roleIds.length > 0) {
    parts.push(
      $t('pages.workflow.startScope.scopeRole', {
        names: labels(scope.roleIds, roleNames.value).join(separator),
      }),
    );
  }
  if (scope.deptIds.length > 0) {
    parts.push(
      $t('pages.workflow.startScope.scopeDept', {
        names: labels(scope.deptIds, deptNames.value).join(separator),
      }),
    );
  }
  if (scope.userIds.length > 0) {
    parts.push(
      $t('pages.workflow.startScope.scopeUser', {
        names: scope.userIds.map((id) => userLabel(id)).join(separator),
      }),
    );
  }
  return (
    parts.join($t('pages.workflow.startScope.scopePartSeparator')) ||
    $t('pages.workflow.startScope.scopeNone')
  );
}

function userLabel(id: string) {
  const user = userDetails.value[id];
  if (!user) {
    return id;
  }
  return user.nickName ? `${user.nickName}(${user.userName})` : user.userName;
}

function collectDeptNames(rows: DeptTree[]) {
  for (const row of rows) {
    deptNames.value[String(row.id)] = row.label;
    if (row.children) {
      collectDeptNames(row.children);
    }
  }
}

function loadDeptTree() {
  deptTreeRequest ??= getDeptTree().catch(() => [] as DeptTree[]);
  return deptTreeRequest;
}

async function loadDeptNames(token: number) {
  const rows = await loadDeptTree();
  if (token !== openToken) {
    return;
  }
  deptNames.value = {};
  collectDeptNames(rows);
}

async function loadUserDetails(ids: string[], token: number) {
  const wanted = [
    ...new Set(ids.map(String).filter((id) => /^[1-9]\d*$/.test(id))),
  ];
  if (wanted.length === 0) {
    return;
  }
  const result = await userList({
    pageNum: 1,
    pageSize: Math.min(wanted.length, 100),
    userIds: wanted.join(','),
  }).catch(() => undefined);
  if (token !== openToken) {
    return;
  }
  const map = { ...userDetails.value };
  for (const user of result?.rows ?? []) {
    map[String(user.userId)] = user;
  }
  userDetails.value = map;
}

async function loadLookups(scope: FlowStartScopeConfig, token: number) {
  const [roles] = await Promise.all([
    roleOptionSelect().catch(() => []),
    loadDeptNames(token),
    loadUserDetails(
      [...scope.userIds, ...scope.inherited.flatMap((item) => item.userIds)],
      token,
    ),
  ]);
  if (token !== openToken) {
    return;
  }
  roleOptions.value = roles.map((role) => ({
    label: role.roleName,
    value: String(role.roleId),
  }));
}

const [UserSelectModal, userSelectModalApi] = useVbenModal({
  connectedComponent: userSelectModal,
});

function openUserSelect() {
  userSelectModalApi.setData({
    userList: form.value.userIds
      .map((id) => userDetails.value[id])
      .filter((user): user is User => Boolean(user)),
  });
  userSelectModalApi.open();
}

function handleUsersSelected(users: User[]) {
  const map = { ...userDetails.value };
  for (const user of users) {
    map[String(user.userId)] = user;
  }
  userDetails.value = map;
  form.value.userIds = users.map((user) => String(user.userId));
}

function removeUser(id: string) {
  form.value.userIds = form.value.userIds.filter((item) => item !== id);
}

const [BasicModal, modalApi] = useVbenModal({
  onBeforeClose,
  onClosed() {
    openToken += 1;
    activeTarget.value = undefined;
    form.value = emptyForm();
    config.value = undefined;
    roleOptions.value = [];
    deptNames.value = {};
    userDetails.value = {};
    targetName.value = '';
    deptTreeRequest = undefined;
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
    targetName.value = snapshot.name ?? '';
    form.value = emptyForm();
    config.value = undefined;
    roleOptions.value = [];
    deptNames.value = {};
    userDetails.value = {};
    deptTreeRequest = undefined;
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
    userDetails.value = {};
  }
}
</script>

<template>
  <BasicModal :fullscreen-button="false" :title="title" :width="550">
    <div v-if="config" class="min-h-[400px]">
      <Alert class="mb-6" :message="policyText" show-icon type="info" />
      <Form :label-col="FORM_LABEL_COL" :model="form">
        <FormItem
          :extra="$t('pages.workflow.startScope.allUsersTip')"
          :label="$t('pages.workflow.startScope.allUsers')"
        >
          <Switch :checked="form.allUsers" @update:checked="updateAllUsers" />
        </FormItem>
        <FormItem
          v-if="!form.allUsers"
          :label="$t('pages.workflow.startScope.role')"
        >
          <Select
            :options="roleOptions"
            :placeholder="$t('pages.workflow.startScope.rolePlaceholder')"
            :value="form.roleIds"
            allow-clear
            class="w-full"
            mode="multiple"
            option-filter-prop="label"
            show-search
            @update:value="updateIds('roleIds', $event)"
          />
        </FormItem>
        <FormItem
          v-if="!form.allUsers"
          :label="$t('pages.workflow.startScope.dept')"
        >
          <DeptTreeSelect
            :api="loadDeptTree"
            :multiple="true"
            :placeholder="$t('pages.workflow.startScope.deptPlaceholder')"
            :values="form.deptIds"
            @update:values="updateIds('deptIds', $event)"
          />
        </FormItem>
        <FormItem
          v-if="!form.allUsers"
          :label="$t('pages.workflow.startScope.user')"
        >
          <div class="flex flex-wrap items-center gap-2">
            <Tag
              v-for="id in form.userIds"
              :key="id"
              closable
              @close="removeUser(id)"
            >
              {{ userLabel(id) }}
            </Tag>
            <span v-if="form.userIds.length === 0" class="text-xs opacity-60">
              {{ $t('pages.workflow.startScope.userEmpty') }}
            </span>
            <Button size="small" @click="openUserSelect">
              {{ $t('pages.workflow.startScope.selectUsers') }}
            </Button>
          </div>
        </FormItem>
      </Form>
      <Alert
        v-if="!hasDirectScope"
        class="mt-4"
        :message="$t('pages.workflow.startScope.emptyScope')"
        show-icon
        type="warning"
      />
      <Collapse
        v-if="target === 'definition'"
        class="mt-6"
        :default-active-key="['inherited']"
        ghost
      >
        <CollapsePanel
          key="inherited"
          :header="$t('pages.workflow.startScope.inherited')"
        >
          <div v-if="config.inherited.length > 0" class="flex flex-col gap-3">
            <div
              v-for="item in config.inherited"
              :key="item.categoryId"
              class="rounded-lg border border-solid p-3"
            >
              <div class="mb-2 font-medium">
                {{
                  item.categoryName ||
                  $t('pages.workflow.startScope.unnamedCategory')
                }}
                <span class="ml-2 text-xs opacity-50">{{
                  item.categoryId
                }}</span>
              </div>
              <div class="flex flex-wrap gap-1">
                <Tag>{{ describeScope(item) }}</Tag>
              </div>
            </div>
            <div class="text-xs opacity-60">
              {{ $t('pages.workflow.startScope.inheritedTip') }}
            </div>
          </div>
          <Empty
            v-else
            :description="
              hasDirectScope
                ? $t('pages.workflow.startScope.inheritedEmpty')
                : $t('pages.workflow.startScope.inheritedNone')
            "
            :image="Empty.PRESENTED_IMAGE_SIMPLE"
          />
        </CollapsePanel>
      </Collapse>
    </div>
    <UserSelectModal
      :modal-title="$t('pages.workflow.startScope.selectUsers')"
      @finish="handleUsersSelected"
    />
  </BasicModal>
</template>
