<script setup lang="ts">
import type { BusinessAppScope } from '@/api/system/business-app/model';

import { computed, onMounted, ref } from 'vue';

import { ScopeTypes } from '@/api/system/business-app';
import { roleOptionSelect } from '@/api/system/role';
import { getDeptTree } from '@/api/system/user';
import { DeptTreeSelect } from '@/components/dept-tree-select';
import {
  createUserSelectorSource,
  userSelectorColumns,
  userSelectorLabels,
  userStatusOptions,
} from '@/components/selectors';
import { SelectorField } from '@mud/ui/business/selector';
import { useI18n } from '@mud/ui/locales';
import { Button, Select, Switch } from 'antdv-next';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const scopes = defineModel<BusinessAppScope[]>({ default: () => [] });

const typeOptions = computed(() => [
  { label: t('pages.system.businessApp.role'), value: ScopeTypes.Role },
  { label: t('pages.system.businessApp.dept'), value: ScopeTypes.Dept },
  { label: t('pages.system.businessApp.user'), value: ScopeTypes.User },
]);

const roleOptions = ref<{ label: string; value: number | string }[]>([]);
/** 用户范围行：一个行一个人，选择器负责关键词检索与名称回显（不再自己缓存选项） */
const userSource = createUserSelectorSource();

/** 行内用户选择器只接受单值，空值统一回落 0（与新增行时的占位一致） */
function setScopeUser(
  scope: BusinessAppScope,
  value: string | string[] | undefined,
) {
  const next = Array.isArray(value) ? value[0] : value;
  scope.scopeId = next || 0;
}

const isAll = computed(() =>
  scopes.value.some((scope) => scope.scopeType === ScopeTypes.All),
);

const allEnabled = computed({
  get: () => isAll.value,
  set: (checked: boolean) => {
    scopes.value = checked ? [{ scopeId: 0, scopeType: ScopeTypes.All }] : [];
  },
});

function addScope() {
  scopes.value = [...scopes.value, { scopeId: 0, scopeType: ScopeTypes.Role }];
}

function removeScope(index: number) {
  scopes.value = scopes.value.filter((_, current) => current !== index);
}

function changeScopeType(index: number) {
  scopes.value = scopes.value.map((scope, current) =>
    current === index ? { ...scope, scopeId: 0 } : scope,
  );
}

async function loadRoleOptions() {
  const roles = await roleOptionSelect();
  roleOptions.value = roles.map((role) => ({
    label: role.roleName,
    value: role.roleId,
  }));
}

onMounted(loadRoleOptions);
</script>

<template>
  <div class="flex flex-col gap-3">
    <div class="flex items-center gap-3">
      <Switch v-model:checked="allEnabled" />
      <span class="text-sm">
        {{ $t('pages.system.businessApp.scopeAllLabel') }}
      </span>
    </div>
    <template v-if="!isAll">
      <div
        v-for="(scope, index) in scopes"
        :key="index"
        class="flex items-center gap-2"
      >
        <Select
          class="w-[130px]"
          :options="typeOptions"
          v-model:value="scope.scopeType"
          @change="changeScopeType(index)"
        />
        <Select
          v-if="scope.scopeType === ScopeTypes.Role"
          allow-clear
          class="flex-1"
          option-filter-prop="label"
          :options="roleOptions"
          :placeholder="$t('pages.system.businessApp.selectRole')"
          show-search
          v-model:value="scope.scopeId"
        />
        <DeptTreeSelect
          v-else-if="scope.scopeType === ScopeTypes.Dept"
          class="flex-1"
          :api="getDeptTree"
          v-model:value="scope.scopeId"
        />
        <SelectorField
          v-else
          :columns="userSelectorColumns(t)"
          :labels="userSelectorLabels(t)"
          :model-value="scope.scopeId ? String(scope.scopeId) : undefined"
          :placeholder="$t('pages.system.businessApp.ownerPlaceholder')"
          :source="userSource"
          :status-options="userStatusOptions(t)"
          :title="$t('pages.system.businessApp.user')"
          @update:model-value="setScopeUser(scope, $event)"
        />
        <Button danger type="text" @click="removeScope(index)">
          {{ $t('pages.system.businessApp.remove') }}
        </Button>
      </div>
      <Button class="w-fit" type="dashed" @click="addScope">
        {{ $t('pages.system.businessApp.addScope') }}
      </Button>
      <span v-if="scopes.length === 0" class="text-xs text-orange-500">
        {{ $t('pages.system.businessApp.scopeRequired') }}
      </span>
    </template>
  </div>
</template>
