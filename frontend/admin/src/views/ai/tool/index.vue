<script setup lang="ts">
import type { AiToolItem, AiToolRoleOption } from '@/api/ai/tool/model';
import type { VxeGridInstance } from 'vxe-table';

import {
  computed,
  h,
  nextTick,
  onMounted,
  ref,
  useTemplateRef,
  watch,
} from 'vue';

import { getAiToolList } from '@/api/ai/tool';
import { Page, useVbenModal } from '@/components';
import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import {
  AppstoreOutlined,
  BarsOutlined,
  ReloadOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Button, Segmented, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import AiToolCard from './ai-tool-card.vue';
import { columns, roleNameMapOf, toolScopeText } from './data';
import ToolGrantModal from './tool-grant-modal.vue';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const tools = ref<AiToolItem[]>([]);
const roles = ref<AiToolRoleOption[]>([]);
const tableLoading = ref(false);
/** 卡片视图（面板）：与表格视图共用同一份工具清单，切换不重复请求 */
const viewMode = ref<'card' | 'table'>('card');

const tableRef = useTemplateRef<VxeGridInstance<AiToolItem>>('tableRef');

const roleNameMap = computed(() => roleNameMapOf(roles.value));

/** 可见范围文案：内置工具对所有登录用户开放，业务与 MCP 工具按角色授权 */
function roleSummary(row: AiToolItem) {
  return toolScopeText(row, roleNameMap.value, t);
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
  // 标题、视图切换与刷新统一放在页头，表格不再重复渲染工具栏
  toolbarConfig: { enabled: false },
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
    await loadTable();
  } finally {
    tableLoading.value = false;
  }
}

/** 表格由 v-if 控制挂载，重建后需重新灌入已加载的清单 */
async function loadTable() {
  await nextTick();
  await tableRef.value?.loadData(tools.value);
}

watch(viewMode, (mode) => {
  if (mode === 'table') {
    void loadTable();
  }
});

function handleGrant(row: AiToolItem) {
  grantModalApi.setData({
    displayName: row.displayName,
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
        <div class="flex min-w-0 flex-wrap items-center gap-2">
          <div class="text-[16px] font-medium">
            {{ $t('pages.ai.tool.listTitle') }}
          </div>
          <span class="bg-border mx-1 h-5 w-px shrink-0" />
          <Segmented
            v-model:value="viewMode"
            class="shrink-0"
            :options="[
              {
                label: $t('pages.ai.tool.viewCard'),
                value: 'card',
                icon: h(AppstoreOutlined),
              },
              {
                label: $t('pages.ai.tool.viewList'),
                value: 'table',
                icon: h(BarsOutlined),
              },
            ]"
          />
          <Button class="ml-auto" :icon="h(ReloadOutlined)" @click="load">
            {{ $t('pages.common.refresh') }}
          </Button>
        </div>

        <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            v-if="viewMode === 'table'"
            ref="tableRef"
            v-bind="gridOptions"
            class="pt-0 pb-2"
          >
            <template #toolIdentifier="{ row }">
              <span class="font-mono text-xs">{{ row.name }}</span>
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

          <div v-else class="h-full overflow-auto p-3">
            <div
              v-if="tools.length === 0"
              class="text-muted-foreground py-10 text-center text-sm"
            >
              {{ $t('pages.ai.tool.empty') }}
            </div>
            <div
              v-else
              class="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-3 2xl:grid-cols-4"
            >
              <AiToolCard
                v-for="record in tools"
                :key="record.toolKey"
                :record="record"
                :scope-text="roleSummary(record)"
                @grant="handleGrant"
              />
            </div>
          </div>
        </div>
      </div>
    </Spin>
    <ToolGrantModalComponent @reload="load" />
  </Page>
</template>
