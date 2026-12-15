<script setup lang="ts">
import type { AiToolItem, AiToolRoleOption } from '@/api/ai/tool/model';
import type { VxeGridInstance } from 'vxe-table';

import { computed, h, nextTick, ref, useTemplateRef } from 'vue';

import { getAiToolList } from '@/api/ai/tool';
import { Page, useVbenModal } from '@/components';
import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import { ReloadOutlined } from '@antdv-next/icons';
import { CardViewPanel } from '@mud/ui/business/card-view-panel';
import { ViewModeSwitch } from '@mud/ui/business/view-mode-switch';
import { useDualViewList } from '@mud/ui/grid/use-dual-view-list';
import { useI18n } from '@mud/ui/locales';
import { Button, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import AiToolCard from './ai-tool-card.vue';
import { columns, filterTools, roleNameMapOf, toolScopeText } from './data';
import ToolGrantModal from './tool-grant-modal.vue';
import ToolSearchForm from './tool-search.vue';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const tools = ref<AiToolItem[]>([]);
const roles = ref<AiToolRoleOption[]>([]);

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
  // 数据由 loadTable() 手动灌入，关闭全局 proxyConfig.autoLoad 的代理查询
  proxyConfig: { autoLoad: false },
  rowConfig: { keyField: 'toolKey' },
  toolbarConfig: { slots: { buttons: 'toolbar-left' } },
  id: 'system-ai-tool-index',
});

const [ToolGrantModalComponent, grantModalApi] = useVbenModal({
  connectedComponent: ToolGrantModal,
});

/** 表格由 v-if 控制挂载，重建后需重新灌入已加载的清单 */
async function loadTable() {
  await nextTick();
  await tableRef.value?.loadData(tools.value);
}

/**
 * 工具清单一次下发全量（不分页），卡片与表格共用同一份数据：
 * 取数成功后同步灌表，刷新按钮与授权弹窗都只需重取一次。
 */
/**
 * 工具清单一次下发全量（不分页），卡片与表格共用同一份筛选结果：
 * 取数后按当前查询条件过滤并同步灌表，刷新、搜索与授权弹窗都只需重取一次。
 */
const {
  viewMode,
  cardRows,
  cardLoading,
  refresh,
  handleSearchSubmit,
  handleSearchReset,
} = useDualViewList<AiToolItem>({
  buildQuery: (values) => ({
    keyword: String(values.keyword ?? '').trim() || undefined,
    requiresGrant: values.requiresGrant || undefined,
    source: values.source || undefined,
  }),
  fetch: async (query) => {
    const result = await getAiToolList();
    const items = result.items ?? [];
    tools.value = filterTools(items, query);
    roles.value = result.roles ?? [];
    void loadTable();
    return { rows: tools.value };
  },
  onError: () => window.message.error(t('pages.ai.tool.empty')),
  // 切回表格只重灌已加载的清单，不重复请求
  onViewChange: (mode) => {
    if (mode === 'table') {
      return loadTable();
    }
  },
  paged: false,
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
</script>

<template>
  <Page :auto-content-height="true">
    <Spin
      :delay="300"
      size="large"
      :spinning="cardLoading"
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
    >
      <div class="flex h-full flex-col gap-3">
        <ToolSearchForm
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        >
          <template #toolbar>
            <div class="flex min-w-0 flex-wrap items-center gap-2">
              <ViewModeSwitch v-model="viewMode" />
              <span class="bg-border mx-1 h-5 w-px shrink-0" />
              <Button :icon="h(ReloadOutlined)" @click="refresh">
                {{ $t('pages.common.refresh') }}
              </Button>
            </div>
          </template>
        </ToolSearchForm>

        <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            v-if="viewMode === 'table'"
            ref="tableRef"
            v-bind="gridOptions"
            class="pt-0 pb-2"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.ai.tool.listTitle') }}
              </div>
            </template>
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
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>

          <CardViewPanel
            v-else
            :empty-text="$t('pages.ai.tool.empty')"
            :loading="cardLoading"
            :rows="cardRows"
            row-key="toolKey"
          >
            <template #default="{ record }">
              <AiToolCard
                :record="record"
                :scope-text="roleSummary(record)"
                @grant="handleGrant"
              />
            </template>
          </CardViewPanel>
        </div>
      </div>
    </Spin>
    <ToolGrantModalComponent @reload="refresh" />
  </Page>
</template>
