<script setup lang="ts">
import type { AiToolRoleOption } from '@/api/ai/tool/model';
import type { ID } from '@/api/common';

import { ref } from 'vue';

import { saveAiToolGrant } from '@/api/ai/tool';
import { useVbenModal } from '@/components';
import { Select } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

const roleOptions = ref<AiToolRoleOption[]>([]);
const selectedRoleIds = ref<ID[]>([]);
const tool = ref<{ displayName?: string; name?: string; toolKey?: string }>();

const [BasicModal, modalApi] = useVbenModal({
  onConfirm: handleConfirm,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const data = modalApi.getData() as {
      displayName?: string;
      name?: string;
      roleIds: ID[];
      roles: AiToolRoleOption[];
      toolKey?: string;
    };
    tool.value = {
      displayName: data.displayName,
      name: data.name,
      toolKey: data.toolKey,
    };
    roleOptions.value = data.roles ?? [];
    selectedRoleIds.value = [...(data.roleIds ?? [])];
  },
});

/** 覆盖式保存：可见角色 = 选中角色，清空 = 仅超级管理员 */
async function handleConfirm() {
  try {
    modalApi.lock(true);
    await saveAiToolGrant({
      roleIds: selectedRoleIds.value,
      toolKey: tool.value?.toolKey ?? '',
    });
    emit('reload');
    modalApi.close();
  } finally {
    modalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal :title="$t('pages.ai.tool.grantTitle')" :width="560">
    <div class="flex flex-col gap-3 py-2">
      <div class="text-sm">
        <span class="text-muted-foreground">
          {{ $t('pages.ai.tool.toolLabel') }}
        </span>
        {{ tool?.displayName || tool?.name }}
      </div>
      <div
        v-if="tool?.displayName !== tool?.name"
        class="text-muted-foreground font-mono text-xs break-all"
      >
        {{ $t('pages.ai.tool.identifierLabel') }}{{ tool?.name }}
      </div>
      <div class="text-muted-foreground text-xs break-all">
        {{ $t('pages.ai.tool.grantKeyLabel') }}{{ tool?.toolKey }}
      </div>
      <div class="text-muted-foreground text-xs leading-5">
        {{ $t('pages.ai.tool.grantHint') }}
      </div>
      <Select
        v-model:value="selectedRoleIds"
        mode="multiple"
        :options="
          roleOptions.map((role) => ({ label: role.name, value: role.id }))
        "
        :placeholder="$t('pages.ai.tool.selectRolesPlaceholder')"
        class="w-full"
      />
    </div>
  </BasicModal>
</template>
