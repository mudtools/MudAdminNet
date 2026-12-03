<script setup lang="ts">
import type {
  DocumentItem,
  DocumentPermissionInput,
  DocumentSubjectType,
} from '@/api/document/model';
import type { DeptTree, User } from '@/api/system/user/model';

import { computed, ref } from 'vue';

import { documentPermissions, documentSetPermissions } from '@/api/document';
import { roleOptionSelect } from '@/api/system/role';
import { getDeptTree, userList } from '@/api/system/user';
import { useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { errorMessage } from '@/views/document/shared';
import {
  Alert,
  Button,
  Checkbox,
  Empty,
  message,
  Select,
  Spin,
} from 'antdv-next';

type PermissionActionField =
  'canDelete' | 'canDownload' | 'canEdit' | 'canShare' | 'canView';

interface PermissionRow extends DocumentPermissionInput {
  key: string;
  subjectName?: null | string;
}

interface Option {
  label: string;
  value: string;
}

interface PermissionPayload {
  document?: DocumentItem | null;
}

const emit = defineEmits<{ reload: [] }>();

const { hasAccessByCodes } = useAccess();
const canSet = hasAccessByCodes(['document:permission:set']);
const currentDocument = ref<DocumentItem | null>(null);
const rows = ref<PermissionRow[]>([]);
const loading = ref(false);
const error = ref('');
const userOptions = ref<Option[]>([]);
const roleOptions = ref<Option[]>([]);
const deptOptions = ref<Option[]>([]);
let rowSequence = 0;
let openVersion = 0;

const title = computed(() =>
  currentDocument.value
    ? `设置权限 · ${currentDocument.value.name}`
    : '设置权限',
);

const actionLabels: Array<{ field: PermissionActionField; label: string }> = [
  { field: 'canView', label: '查看' },
  { field: 'canDownload', label: '下载' },
  { field: 'canEdit', label: '编辑' },
  { field: 'canDelete', label: '删除' },
  { field: 'canShare', label: '分享' },
];

const [BasicModal, modalApi] = useVbenModal({
  width: 920,
  confirmDisabled: !canSet,
  onOpenChange(isOpen) {
    if (!isOpen) {
      openVersion += 1;
      return null;
    }
    currentDocument.value =
      modalApi.getData<PermissionPayload>().document ?? null;
    void load();
    return null;
  },
  onConfirm: handleConfirm,
});

function createRow(): PermissionRow {
  rowSequence += 1;
  return {
    canDelete: false,
    canDownload: false,
    canEdit: false,
    canShare: false,
    canView: true,
    key: `permission-${rowSequence}`,
    subjectId: '',
    subjectType: 'User',
  };
}

function mergeUserOptions(users: User[]) {
  const map = new Map(userOptions.value.map((item) => [item.value, item]));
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

async function loadUsersByIds(ids: string[]) {
  const wanted = [...new Set(ids.filter(Boolean))];
  if (wanted.length === 0) {
    return;
  }
  const result = await userList({
    pageNum: 1,
    pageSize: Math.min(Math.max(wanted.length, 20), 100),
    userIds: wanted.join(','),
  });
  mergeUserOptions(result.rows ?? []);
}

async function searchUsers(keyword: string) {
  try {
    const result = await userList({
      keyword: keyword.trim() || undefined,
      pageNum: 1,
      pageSize: 20,
    });
    mergeUserOptions(result.rows ?? []);
  } catch (caught) {
    message.error(errorMessage(caught, '用户选项加载失败'));
  }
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

async function load() {
  const document = currentDocument.value;
  if (!document) {
    return;
  }
  const version = ++openVersion;
  loading.value = true;
  error.value = '';
  rows.value = [];
  try {
    const permissions = await documentPermissions(document.id);
    const mapped: PermissionRow[] = (permissions ?? []).map((permission) => ({
      ...permission,
      key: `permission-${++rowSequence}`,
    }));
    const [roles, depts] = await Promise.all([
      roleOptionSelect().catch(() => []),
      getDeptTree().catch(() => [] as DeptTree[]),
    ]);
    await loadUsersByIds(
      mapped
        .filter((item) => item.subjectType === 'User')
        .map((item) => item.subjectId),
    ).catch(() => undefined);
    if (version !== openVersion) {
      return;
    }
    rows.value = mapped;
    roleOptions.value = roles.map((role) => ({
      label: role.roleName,
      value: String(role.roleId),
    }));
    deptOptions.value = flattenDepts(depts);
  } catch (caught) {
    if (version === openVersion) {
      error.value = errorMessage(caught, '文档权限加载失败');
    }
  } finally {
    if (version === openVersion) {
      loading.value = false;
    }
  }
}

function optionsFor(row: PermissionRow): Option[] {
  switch (row.subjectType) {
    case 'Dept': {
      return deptOptions.value;
    }
    case 'Role': {
      return roleOptions.value;
    }
    default: {
      return userOptions.value;
    }
  }
}

function handleTypeChange(row: PermissionRow, value: unknown) {
  row.subjectType = String(value) as DocumentSubjectType;
  row.subjectId = '';
  row.subjectName = null;
}

function handleSubjectChange(row: PermissionRow, value: unknown) {
  row.subjectId = String(value ?? '');
  row.subjectName =
    optionsFor(row).find((item) => item.value === row.subjectId)?.label ?? null;
}

function allChecked(row: PermissionRow) {
  return actionLabels.every(({ field }) => row[field] === true);
}

function toggleAll(row: PermissionRow) {
  const checked = !allChecked(row);
  for (const { field } of actionLabels) {
    row[field] = checked;
  }
}

function removeRow(row: PermissionRow) {
  rows.value = rows.value.filter((item) => item.key !== row.key);
}

async function handleConfirm() {
  const document = currentDocument.value;
  if (!document || !canSet) {
    return;
  }
  const incomplete = rows.value.find((row) => !row.subjectId);
  if (incomplete) {
    message.error('请为每行权限选择授权主体');
    return;
  }
  const keys = rows.value.map((row) => `${row.subjectType}:${row.subjectId}`);
  if (new Set(keys).size !== keys.length) {
    message.error('同一主体不能重复配置，请合并权限勾选');
    return;
  }

  modalApi.lock(true);
  try {
    await documentSetPermissions(document.id, {
      permissions: rows.value.map((row) => ({
        canDelete: row.canDelete,
        canDownload: row.canDownload,
        canEdit: row.canEdit,
        canShare: row.canShare,
        canView: row.canView,
        subjectId: row.subjectId,
        subjectType: row.subjectType,
      })),
      version: document.version,
    });
    message.success('文档权限已保存');
    emit('reload');
    await modalApi.close();
  } catch (caught) {
    message.error(errorMessage(caught, '文档权限保存失败'));
  } finally {
    modalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal :title="title">
    <Spin :spinning="loading">
      <div class="text-muted-foreground mb-3 text-xs">
        权限为加法模型：所有者与超级管理员始终拥有全部权限；保存后整体覆盖当前文档
        ACL。
      </div>
      <Alert
        v-if="error"
        class="mb-3"
        :message="error"
        type="error"
        show-icon
      />
      <div v-if="!loading && rows.length === 0" class="py-6">
        <Empty description="尚未配置显式权限，将按所有者和部门数据权限兜底" />
      </div>
      <div class="flex flex-col gap-3">
        <div v-for="row in rows" :key="row.key" class="rounded-lg border p-3">
          <div class="flex flex-wrap items-end gap-2">
            <div class="w-28">
              <div class="text-muted-foreground mb-1 text-xs">主体类型</div>
              <Select
                :value="row.subjectType"
                class="w-full"
                :options="[
                  { label: '用户', value: 'User' },
                  { label: '部门', value: 'Dept' },
                  { label: '角色', value: 'Role' },
                ]"
                @update:value="handleTypeChange(row, $event)"
              />
            </div>
            <div class="min-w-52 flex-1">
              <div class="text-muted-foreground mb-1 text-xs">授权主体</div>
              <Select
                :value="row.subjectId || undefined"
                :options="optionsFor(row)"
                :loading="row.subjectType === 'User' && loading"
                allow-clear
                show-search
                option-filter-prop="label"
                placeholder="搜索或选择授权主体"
                class="w-full"
                @search="
                  row.subjectType === 'User' && searchUsers(String($event))
                "
                @update:value="handleSubjectChange(row, $event)"
              />
            </div>
            <Button danger type="text" @click="removeRow(row)">移除</Button>
          </div>
          <div class="mt-3 flex flex-wrap items-center gap-4 border-t pt-3">
            <Checkbox
              :checked="allChecked(row)"
              @update:checked="toggleAll(row)"
            >
              全选
            </Checkbox>
            <Checkbox
              v-for="action in actionLabels"
              :key="action.field"
              v-model:checked="row[action.field]"
            >
              {{ action.label }}
            </Checkbox>
          </div>
        </div>
      </div>
      <Button
        v-if="canSet"
        class="mt-3 w-full"
        dashed
        @click="rows.push(createRow())"
      >
        添加授权主体
      </Button>
    </Spin>
  </BasicModal>
</template>
