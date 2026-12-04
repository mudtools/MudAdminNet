<script setup lang="ts">
import type { AiToolRoleOption } from '@/api/ai/tool/model';

import { ref } from 'vue';

import { saveAiToolGrant } from '@/api/ai/tool';
import { useVbenModal } from '@/components';
import { Select } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

const roleOptions = ref<AiToolRoleOption[]>([]);
const selectedRoleIds = ref<number[]>([]);
const tool = ref<{ name?: string; toolKey?: string }>();

const [BasicModal, modalApi] = useVbenModal({
  onConfirm: handleConfirm,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const data = modalApi.getData() as {
      name?: string;
      roleIds: number[];
      roles: AiToolRoleOption[];
      toolKey?: string;
    };
    tool.value = { name: data.name, toolKey: data.toolKey };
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
  <BasicModal title="配置工具授权" :width="560">
    <div class="flex flex-col gap-3 py-2">
      <div class="text-sm">
        <span class="text-muted-foreground">工具：</span>
        {{ tool?.name }}
      </div>
      <div class="text-muted-foreground text-xs break-all">
        授权标识：{{ tool?.toolKey }}
      </div>
      <div class="text-muted-foreground text-xs leading-5">
        内置对所有登录用户开放；业务与 MCP 默认仅超管，按角色显式授权。
      </div>
      <Select
        v-model:value="selectedRoleIds"
        mode="multiple"
        :options="
          roleOptions.map((role) => ({ label: role.name, value: role.id }))
        "
        placeholder="选择可见角色"
        class="w-full"
      />
    </div>
  </BasicModal>
</template>
