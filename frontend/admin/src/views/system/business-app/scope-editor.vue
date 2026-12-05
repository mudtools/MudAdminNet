<script setup lang="ts">
import type { BusinessAppScope } from '@/api/system/business-app/model';

import { computed, onMounted, ref, watch } from 'vue';

import { ScopeTypes } from '@/api/system/business-app';
import { roleOptionSelect } from '@/api/system/role';
import { getDeptTree } from '@/api/system/user';
import { DeptTreeSelect } from '@/components/dept-tree-select';
import { useI18n } from '@mud/ui/locales';
import { Button, Select, Switch } from 'antdv-next';

import { useUserOptions } from './user-options';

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
const {
  loadByIds,
  loading: userLoading,
  options: userOptions,
  search: searchUsers,
} = useUserOptions();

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

watch(
  () => scopes.value.filter((scope) => scope.scopeType === ScopeTypes.User),
  (userScopes) => {
    void loadByIds(userScopes.map((scope) => String(scope.scopeId)));
  },
  { deep: true, immediate: true },
);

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
        <Select
          v-else
          allow-clear
          class="flex-1"
          :filter-option="false"
          :loading="userLoading"
          :options="userOptions"
          :placeholder="$t('pages.system.businessApp.ownerPlaceholder')"
          show-search
          v-model:value="scope.scopeId"
          @search="searchUsers"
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
