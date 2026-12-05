<script setup lang="ts">
import type { AiToolItem, AiToolRoleOption } from '@/api/ai/tool/model';
import type { VxeGridInstance } from 'vxe-table';

import { computed, h, onMounted, ref, useTemplateRef } from 'vue';

import { getAiToolList } from '@/api/ai/tool';
import { Page, useVbenModal } from '@/components';
import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import { ReloadOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Button, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';
import ToolGrantModal from './tool-grant-modal.vue';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const tools = ref<AiToolItem[]>([]);
const roles = ref<AiToolRoleOption[]>([]);
const tableLoading = ref(false);

const tableRef = useTemplateRef<VxeGridInstance<AiToolItem>>('tableRef');

const roleNameMap = computed(
  () => new Map(roles.value.map((role) => [role.id, role.name])),
);

/** 可见范围文案：内置工具对所有登录用户开放，业务与 MCP 工具按角色授权 */
function roleSummary(row: AiToolItem) {
  if (!row.requiresGrant) {
    return t('pages.ai.tool.allLoggedInUsers');
  }
  if (row.roleIds.length === 0) {
    return t('pages.ai.tool.superAdminOnly');
  }
  return row.roleIds
    .map((id) => roleNameMap.value.get(id) ?? `#${id}`)
    .join(t('pages.ai.tool.roleSeparator'));
}

const gridOptions = withDefaultVxeGridOptions<AiToolItem>({
  columns,
  height: 'auto',
  keepSource: true,
  // 工具清单不分页，禁用全局分页条
  pagerConfig: { enabled: false },
  // 数据由 load() 手动灌入，关闭全局 proxyConfig.autoLoad 的代理查询
  proxyConfig: { autoLoad: false },
  rowConfig: { keyField: 'toolKey' },
  toolbarConfig: { slots: { buttons: 'toolbar-left', tools: 'toolbar-right' } },
  id: 'system-ai-tool-index',
});

const [ToolGrantModalComponent, grantModalApi] = useVbenModal({
  connectedComponent: ToolGrantModal,
});

async function load() {
  tableLoading.value = true;
  try {
    const result = await getAiToolList();
    tools.value = result.items ?? [];
    roles.value = result.roles ?? [];
    await tableRef.value?.loadData(tools.value);
  } finally {
    tableLoading.value = false;
  }
}

function handleGrant(row: AiToolItem) {
  grantModalApi.setData({
    name: row.name,
    roleIds: row.roleIds,
    roles: roles.value,
    toolKey: row.toolKey,
  });
  grantModalApi.open();
}

onMounted(load);
</script>

<template>
  <Page :auto-content-height="true">
    <Spin
      :delay="300"
      size="large"
      :spinning="tableLoading"
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
    >
      <div class="flex h-full flex-col gap-3">
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid ref="tableRef" class="pt-0 pb-2" v-bind="gridOptions">
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.ai.tool.listTitle') }}
              </div>
            </template>
            <template #toolbar-right>
              <Button :icon="h(ReloadOutlined)" @click="load">
                {{ $t('pages.common.refresh') }}
              </Button>
            </template>
            <template #roles="{ row }">
              {{ roleSummary(row) }}
            </template>
            <template #requiresGrant="{ row }">
              <Tag :color="row.requiresGrant ? 'orange' : 'green'">
                {{
                  row.requiresGrant
                    ? $t('pages.ai.tool.grantRequired')
                    : $t('pages.ai.tool.builtin')
                }}
              </Tag>
            </template>
            <template #action="{ row }">
              <action-button
                v-access:code="['ai:tool:edit']"
                :disabled="!row.requiresGrant"
                @click="handleGrant(row)"
              >
                {{ $t('pages.ai.tool.configureGrant') }}
              </action-button>
            </template>
            <template #empty>
              <div class="text-muted-foreground py-10 text-sm">
                {{ $t('pages.ai.tool.empty') }}
              </div>
            </template>
          </VxeGrid>
        </div>
      </div>
    </Spin>
    <ToolGrantModalComponent @reload="load" />
  </Page>
</template>
