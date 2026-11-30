<script setup lang="ts">
import type { AiToolItem, AiToolRoleOption } from '@/api/ai/tool/model';
import type { VxeGridProps } from 'vxe-table';

import { computed, h, onMounted, ref } from 'vue';

import { getAiToolList, saveAiToolGrant } from '@/api/ai/tool';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import { Button, Modal, Select, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

const { hasAccessByCodes } = useAccess();

const tools = ref<AiToolItem[]>([]);
const roles = ref<AiToolRoleOption[]>([]);
const loading = ref(false);
const modalOpen = ref(false);
const saving = ref(false);
const editing = ref<AiToolItem>();
const selectedRoleIds = ref<number[]>([]);

const roleNameMap = computed(
  () => new Map(roles.value.map((role) => [role.id, role.name])),
);

const roleOptions = computed(() =>
  roles.value.map((role) => ({ label: role.name, value: role.id })),
);

/** 可见范围文案：内置工具对所有登录用户开放，业务与 MCP 工具按角色授权 */
function roleSummary(row: AiToolItem) {
  if (!row.requiresGrant) {
    return '所有登录用户';
  }
  if (row.roleIds.length === 0) {
    return '仅超级管理员';
  }
  return row.roleIds
    .map((id) => roleNameMap.value.get(id) ?? `#${id}`)
    .join('、');
}

const gridOptions = withDefaultVxeGridOptions<AiToolItem>({
  columns: [
    { field: 'name', minWidth: 200, title: '工具名' },
    { field: 'description', minWidth: 320, title: '说明' },
    { align: 'center', field: 'source', title: '来源', width: 100 },
    {
      minWidth: 220,
      slots: { default: ({ row }: { row: AiToolItem }) => roleSummary(row) },
      title: '可见范围',
    },
    {
      align: 'center',
      slots: {
        default: ({ row }: { row: AiToolItem }) =>
          h(Tag, { color: row.requiresGrant ? 'orange' : 'green' }, () =>
            row.requiresGrant ? '需授权' : '内置',
          ),
      },
      title: '类型',
      width: 100,
    },
    {
      align: 'center',
      slots: {
        default: ({ row }: { row: AiToolItem }) =>
          h(
            Button,
            {
              disabled:
                !row.requiresGrant || !hasAccessByCodes(['ai:tool:edit']),
              onClick: () => openGrant(row),
              size: 'small',
              type: 'link',
            },
            () => '配置授权',
          ),
      },
      title: '操作',
      width: 120,
    },
  ],
  height: 'auto',
  id: 'system-ai-tool-index',
  rowConfig: { keyField: 'toolKey' },
} as VxeGridProps<AiToolItem>);

async function load() {
  loading.value = true;
  try {
    const result = await getAiToolList();
    tools.value = result.items ?? [];
    roles.value = result.roles ?? [];
  } finally {
    loading.value = false;
  }
}

function openGrant(row: AiToolItem) {
  editing.value = row;
  selectedRoleIds.value = [...row.roleIds];
  modalOpen.value = true;
}

async function handleSave() {
  if (!editing.value) {
    return;
  }
  saving.value = true;
  try {
    await saveAiToolGrant({
      roleIds: selectedRoleIds.value,
      toolKey: editing.value.toolKey,
    });
    window.message.success('工具授权已保存');
    modalOpen.value = false;
    await load();
  } finally {
    saving.value = false;
  }
}

onMounted(load);
</script>

<template>
  <Page :auto-content-height="true">
    <div class="bg-card flex-1 overflow-hidden rounded-lg">
      <VxeGrid :data="tools" :loading="loading" v-bind="gridOptions" />
    </div>
    <Modal
      v-model:open="modalOpen"
      :confirm-loading="saving"
      title="配置工具授权"
      @ok="handleSave"
    >
      <div class="flex flex-col gap-3 py-2">
        <div class="text-sm">
          <span class="text-muted-foreground">工具：</span>
          {{ editing?.name }}
        </div>
        <div class="text-muted-foreground text-xs break-all">
          授权标识：{{ editing?.toolKey }}
        </div>
        <div class="text-muted-foreground text-xs leading-5">
          内置对所有登录用户开放；业务与 MCP 默认仅超管，按角色显式授权。
        </div>
        <Select
          v-model:value="selectedRoleIds"
          mode="multiple"
          :options="roleOptions"
          placeholder="选择可见角色"
          style="width: 100%"
        />
      </div>
    </Modal>
  </Page>
</template>
