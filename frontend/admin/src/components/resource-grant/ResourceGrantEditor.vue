<script setup lang="ts">
import type {
  ResourceAccessSchema,
  ResourceGrantActionOption,
  ResourceGrantConfig,
  ResourceGrantInheritedGroup,
  ResourceGrantItemPayload,
} from '@/api/security/resource-grant';
import type { DeptTree, User } from '@/api/system/user/model';

import { computed, ref, watch } from 'vue';

import {
  GrantSubject,
  hasAction,
  toggleActionValue,
} from '@/api/security/resource-grant';
import { roleOptionSelect } from '@/api/system/role';
import { getDeptTree, userList } from '@/api/system/user';
import {
  Alert,
  Button,
  Checkbox,
  Empty,
  message,
  Select,
  Spin,
  Tag,
} from 'antdv-next';

interface Option {
  label: string;
  value: number | string;
}

interface GrantRow {
  actions: string;
  key: string;
  subjectId: string;
  subjectType: number;
}

const props = withDefaults(
  defineProps<{
    config?: null | ResourceGrantConfig;
    /** 资源访问描述符（useResourceGrantSchema 拉取），决定主体类型与动作列渲染 */
    descriptor?: null | ResourceAccessSchema;
    error?: string;
    loading?: boolean;
    readonly?: boolean;
  }>(),
  {
    config: null,
    descriptor: null,
    error: '',
    loading: false,
    readonly: false,
  },
);

const rows = ref<GrantRow[]>([]);
const userOptions = ref<Option[]>([]);
const roleOptions = ref<Option[]>([]);
const deptOptions = ref<Option[]>([]);
const inherited = ref<ResourceGrantInheritedGroup[]>([]);
let rowSequence = 0;
let lookupToken = 0;

const actions = computed<ResourceGrantActionOption[]>(() =>
  (props.descriptor?.actions ?? []).map((action) => ({
    bit: action.bit,
    code: action.code,
    label: action.name,
  })),
);

const allowedSubjects = computed<number[]>(
  () => props.descriptor?.allowedSubjects ?? [],
);

const subjectOptions = computed(() => {
  const all = [
    { label: '全员', value: GrantSubject.Everyone },
    { label: '用户', value: GrantSubject.User },
    { label: '部门', value: GrantSubject.Dept },
    { label: '角色', value: GrantSubject.Role },
  ];
  return all.filter((item) => allowedSubjects.value.includes(item.value));
});

watch(
  () => props.config,
  (config) => {
    rows.value = (config?.items ?? []).map((item) => ({
      actions: item.actions,
      key: `grant-${++rowSequence}`,
      subjectId: item.subjectId,
      subjectType: item.subjectType,
    }));
    inherited.value = config?.inherited ?? [];
    void loadLookups();
  },
  { immediate: true },
);

function messageOf(error: unknown, fallback: string) {
  return error instanceof Error && error.message ? error.message : fallback;
}

function flattenDepts(items: DeptTree[], parents: string[] = []): Option[] {
  const result: Option[] = [];
  for (const item of items) {
    const path = [...parents, item.label];
    result.push({ label: path.join(' / '), value: String(item.id) });
    if (item.children?.length) {
      result.push(...flattenDepts(item.children, path));
    }
  }
  return result;
}

function mergeUsers(users: User[]) {
  const map = new Map(
    userOptions.value.map((item) => [String(item.value), item]),
  );
  for (const user of users) {
    map.set(String(user.userId), {
      label: user.nickName
        ? `${user.nickName}(${user.userName})`
        : user.userName,
      value: String(user.userId),
    });
  }
  userOptions.value = [...map.values()];
}

async function loadLookups() {
  const token = ++lookupToken;
  const wantedUserIds = [
    ...rows.value
      .filter((row) => row.subjectType === GrantSubject.User)
      .map((row) => row.subjectId),
    ...inherited.value
      .flatMap((group) => group.items)
      .filter((item) => item.subjectType === GrantSubject.User)
      .map((item) => item.subjectId),
  ].filter(Boolean);
  try {
    const [roles, depts, users] = await Promise.all([
      roleOptionSelect().catch(() => []),
      getDeptTree().catch(() => [] as DeptTree[]),
      wantedUserIds.length === 0
        ? Promise.resolve({ rows: [] as User[] })
        : userList({
            pageNum: 1,
            pageSize: Math.min(Math.max(wantedUserIds.length, 20), 100),
            userIds: [...new Set(wantedUserIds)].join(','),
          }),
    ]);
    if (token !== lookupToken) {
      return;
    }
    roleOptions.value = roles.map((role) => ({
      label: role.roleName,
      value: String(role.roleId),
    }));
    deptOptions.value = flattenDepts(depts);
    mergeUsers(users.rows ?? []);
  } catch (caught) {
    if (token === lookupToken) {
      message.error(messageOf(caught, '授权主体选项加载失败'));
    }
  }
}

async function searchUsers(keyword: string) {
  try {
    const result = await userList({
      keyword: keyword.trim() || undefined,
      pageNum: 1,
      pageSize: 20,
    });
    mergeUsers(result.rows ?? []);
  } catch (caught) {
    message.error(messageOf(caught, '用户选项加载失败'));
  }
}

function optionsFor(row: GrantRow): Option[] {
  switch (row.subjectType) {
    case GrantSubject.Dept: {
      return deptOptions.value;
    }
    case GrantSubject.Everyone: {
      return [{ label: '全员', value: '0' }];
    }
    case GrantSubject.Role: {
      return roleOptions.value;
    }
    default: {
      return userOptions.value;
    }
  }
}

function handleTypeChange(row: GrantRow, value: unknown) {
  row.subjectType = Number(value);
  row.subjectId = row.subjectType === GrantSubject.Everyone ? '0' : '';
}

function handleSubjectChange(row: GrantRow, value: unknown) {
  row.subjectId = String(value ?? '');
}

function addRow() {
  const subjectType = allowedSubjects.value.includes(GrantSubject.User)
    ? GrantSubject.User
    : allowedSubjects.value[0]!;
  rows.value.push({
    actions: actions.value[0]?.bit ?? '1',
    key: `grant-${++rowSequence}`,
    subjectId: subjectType === GrantSubject.Everyone ? '0' : '',
    subjectType,
  });
}

function removeRow(row: GrantRow) {
  rows.value = rows.value.filter((item) => item.key !== row.key);
}

function hasAll(row: GrantRow) {
  return actions.value.every((action) => hasAction(row.actions, action.bit));
}

function toggleAll(row: GrantRow) {
  const checked = !hasAll(row);
  let mask = Number(row.actions);
  for (const action of actions.value) {
    const bit = Number(action.bit);
    mask = checked ? mask | bit : mask & ~bit;
  }
  row.actions = String(mask);
}

function inheritedActions(group: ResourceGrantInheritedGroup) {
  const mask = group.items.reduce((acc, item) => acc | Number(item.actions), 0);
  return actions.value
    .filter((action) => (mask & Number(action.bit)) !== 0)
    .map((action) => action.label);
}

function inheritedSubjects(group: ResourceGrantInheritedGroup) {
  return group.items.map((item) =>
    subjectLabel(item.subjectType, item.subjectId),
  );
}

function subjectLabel(subjectType: number, subjectId: string) {
  if (subjectType === GrantSubject.Everyone) {
    return '全员';
  }
  const options =
    subjectType === GrantSubject.Dept
      ? deptOptions.value
      : subjectType === GrantSubject.Role
        ? roleOptions.value
        : userOptions.value;
  return (
    options.find((item) => String(item.value) === String(subjectId))?.label ??
    String(subjectId)
  );
}

function getItems(): ResourceGrantItemPayload[] {
  return rows.value.map((row) => ({
    actions: row.actions,
    subjectId: row.subjectId,
    subjectType: row.subjectType,
  }));
}

function validate(): null | string {
  if (rows.value.some((row) => !row.subjectId)) {
    return '请为每行授权选择主体';
  }
  if (rows.value.some((row) => Number(row.actions) === 0)) {
    return '每行授权至少选择一个动作';
  }
  const keys = rows.value.map((row) => `${row.subjectType}:${row.subjectId}`);
  if (new Set(keys).size !== keys.length) {
    return '同一主体不能重复配置，请合并动作勾选';
  }
  return null;
}

defineExpose({ getItems, validate });
</script>

<template>
  <Spin :spinning="loading">
    <Alert v-if="error" class="mb-3" :message="error" type="error" show-icon />
    <div class="text-muted-foreground mb-3 text-xs">
      {{
        descriptor?.grantMode === 'Restrictive'
          ? '授权为限制模式：一旦配置授权行，仅被授权主体可执行动作；未配置时按资源默认策略兜底。'
          : '授权为加法模型：所有者 / 超级管理员按资源规则放行；保存后整体覆盖当前资源的直接授权。'
      }}
    </div>
    <div v-if="!loading && rows.length === 0" class="py-6">
      <Empty description="尚未配置显式授权，将按资源默认策略兜底" />
    </div>
    <div class="flex flex-col gap-3">
      <div v-for="row in rows" :key="row.key" class="rounded-lg border p-3">
        <div class="flex flex-wrap items-end gap-2">
          <div class="w-28">
            <div class="text-muted-foreground mb-1 text-xs">主体类型</div>
            <Select
              :disabled="readonly"
              :options="subjectOptions"
              :value="row.subjectType"
              class="w-full"
              @update:value="handleTypeChange(row, $event)"
            />
          </div>
          <div class="min-w-52 flex-1">
            <div class="text-muted-foreground mb-1 text-xs">授权主体</div>
            <Select
              :disabled="readonly || row.subjectType === GrantSubject.Everyone"
              :loading="row.subjectType === GrantSubject.User && loading"
              :options="optionsFor(row)"
              :value="row.subjectId || undefined"
              allow-clear
              class="w-full"
              option-filter-prop="label"
              placeholder="搜索或选择授权主体"
              show-search
              @search="
                row.subjectType === GrantSubject.User &&
                searchUsers(String($event))
              "
              @update:value="handleSubjectChange(row, $event)"
            />
          </div>
          <Button v-if="!readonly" danger type="text" @click="removeRow(row)">
            移除
          </Button>
        </div>
        <div class="mt-3 flex flex-wrap items-center gap-4 border-t pt-3">
          <Checkbox
            :checked="hasAll(row)"
            :disabled="readonly"
            @update:checked="toggleAll(row)"
          >
            全选
          </Checkbox>
          <Checkbox
            v-for="action in actions"
            :key="action.bit"
            :checked="hasAction(row.actions, action.bit)"
            :disabled="readonly"
            @update:checked="
              row.actions = toggleActionValue(
                row.actions,
                action.bit,
                $event === true,
              )
            "
          >
            {{ action.label }}
          </Checkbox>
        </div>
      </div>
    </div>
    <Button
      v-if="!readonly && descriptor"
      class="mt-3 w-full"
      dashed
      @click="addRow"
    >
      添加授权主体
    </Button>

    <div v-if="inherited.length > 0" class="mt-5">
      <div class="mb-2 text-sm font-medium">继承授权（只读）</div>
      <div class="flex flex-col gap-3">
        <div
          v-for="group in inherited"
          :key="group.groupId"
          class="rounded-lg border p-3"
        >
          <div class="mb-2 font-medium">
            {{ group.groupName || group.groupId }}
          </div>
          <div class="flex flex-wrap gap-1">
            <Tag v-for="label in inheritedActions(group)" :key="label">
              {{ label }}
            </Tag>
            <Tag
              v-for="label in inheritedSubjects(group)"
              :key="`s-${label}`"
              color="blue"
            >
              {{ label }}
            </Tag>
          </div>
        </div>
      </div>
      <div class="text-muted-foreground mt-2 text-xs">
        继承授权来自上级分类，需在对应分类上修改。
      </div>
    </div>
  </Spin>
</template>
