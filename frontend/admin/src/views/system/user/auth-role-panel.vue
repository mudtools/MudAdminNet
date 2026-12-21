<script setup lang="ts">
import type { ID } from '@/api/common';
import type { UserInfoResponse } from '@/api/system/user/model';

import { computed, onMounted, ref } from 'vue';
import { useRoute } from 'vue-router';

import { getUserAuthRole, userAuthRoleUpdate } from '@/api/system/user';
import { useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { useI18n } from '@mud/ui/locales';
import { Empty, Input, message, Select, Spin } from 'antdv-next';

const props = defineProps<{ userId?: ID }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const { hasAccessByCodes } = useAccess();

const route = useRoute();
/** 路由页把 userId 作为 prop 传入；弹窗宿主通过 setData 注入 */
const routeUserId = computed(() => {
  const raw = route.params.userId;
  return raw ? String(Array.isArray(raw) ? raw[0] : raw) : undefined;
});
const isRouteMode = computed(
  () => props.userId !== undefined || routeUserId.value !== undefined,
);
const targetUserId = computed(() => {
  const routeId = props.userId ?? routeUserId.value;
  if (routeId !== undefined && routeId !== '') {
    return String(routeId);
  }
  const data = modalApi.getData() as undefined | { userId?: ID };
  return data?.userId ? String(data.userId) : undefined;
});

const [BasicModal, modalApi] = useVbenModal({
  onOpenChange: handleOpenChange,
});

const loading = ref(false);
const saving = ref(false);
const info = ref<null | UserInfoResponse>(null);
const keyword = ref('');
const selectedRoleIds = ref<string[]>([]);

async function load(userId: string) {
  loading.value = true;
  try {
    const response = await getUserAuthRole(userId);
    info.value = response;
    selectedRoleIds.value = (response.roleIds ?? []).map(String);
  } catch {
    message.error(t('pages.system.user.authRoleLoadFailed'));
  } finally {
    loading.value = false;
  }
}

function handleOpenChange(open: boolean) {
  if (!open || isRouteMode.value || !targetUserId.value) {
    return null;
  }
  return load(targetUserId.value);
}

onMounted(() => {
  if (isRouteMode.value && targetUserId.value) {
    void load(targetUserId.value);
  }
});

const summary = computed(() => {
  const user = info.value?.user;
  if (!user) {
    return '-';
  }
  return `${user.userName ?? '-'} / ${user.nickName ?? '-'} / ${user.deptName ?? '-'}`;
});

const canEdit = computed(() => hasAccessByCodes(['system:user:edit']));

const roleOptions = computed(() =>
  (info.value?.roles ?? [])
    .filter((role) => {
      const key = keyword.value.trim().toLowerCase();
      if (!key) {
        return true;
      }
      return (
        role.roleName.toLowerCase().includes(key) ||
        role.roleKey.toLowerCase().includes(key)
      );
    })
    .map((role) => ({
      disabled: role.status !== '0',
      label: role.roleName,
      value: String(role.roleId),
    })),
);

async function handleSave() {
  const userId = targetUserId.value;
  if (!userId) {
    return;
  }
  saving.value = true;
  try {
    await userAuthRoleUpdate(userId, selectedRoleIds.value);
    message.success(t('pages.system.user.authRoleSuccess'));
    if (!isRouteMode.value) {
      modalApi.close();
    }
  } catch (error) {
    console.error(error);
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <component
    :is="isRouteMode ? 'div' : BasicModal"
    :class="isRouteMode ? 'bg-card rounded-lg p-4' : undefined"
    v-bind="
      isRouteMode
        ? {}
        : {
            footer: false,
            fullscreenButton: false,
            title: t('pages.system.user.authRoleTitle'),
          }
    "
  >
    <Spin :spinning="loading">
      <div class="flex flex-col gap-3">
        <div class="text-sm font-medium">{{ summary }}</div>
        <Input
          v-model:value="keyword"
          allow-clear
          :placeholder="t('pages.system.user.authRoleKeywordPlaceholder')"
        />
        <Select
          v-model:value="selectedRoleIds"
          :disabled="!canEdit"
          :options="roleOptions"
          :placeholder="t('pages.system.user.selectPlaceholder')"
          class="w-full"
          mode="multiple"
          show-search
        />
        <Empty
          v-if="!loading && roleOptions.length === 0"
          :description="t('pages.system.user.authRoleEmpty')"
        />
        <div v-if="canEdit" class="flex justify-end">
          <a-button :loading="saving" type="primary" @click="handleSave">
            {{ t('pages.system.user.authRoleSave') }}
          </a-button>
        </div>
      </div>
    </Spin>
  </component>
</template>
