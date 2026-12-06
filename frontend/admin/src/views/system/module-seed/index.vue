<script lang="ts" setup>
import type {
  DemoDataResult,
  ModuleSeed,
  ModuleSeedSyncResult,
} from '@/api/system/module-seed/model';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { computed, h, ref, useTemplateRef } from 'vue';

import {
  demoDataImport,
  moduleSeedList,
  moduleSeedSync,
} from '@/api/system/module-seed';
import { Page } from '@/components';
import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import {
  ExperimentOutlined,
  ReloadOutlined,
  SyncOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Alert, Button } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const syncing = ref(false);
const importingDemo = ref(false);
const result = ref<ModuleSeedSyncResult>();
const demoResult = ref<DemoDataResult>();

const gridOptions = withDefaultVxeGridOptions<ModuleSeed>({
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      // 后端返回全量模块登记清单（不分页），翻页由前端切片实现
      query: async ({ page }) => {
        const rows = await moduleSeedList();
        const start = (page.currentPage - 1) * page.pageSize;
        return {
          rows: rows.slice(start, start + page.pageSize),
          total: rows.length,
        };
      },
    },
  },
  scrollY: { enabled: true, gt: 0 },
  rowConfig: { keyField: 'moduleName' },
  toolbarConfig: {
    slots: { buttons: 'toolbar-left', tools: 'toolbar-right' },
  },
  id: 'system-module-seed-index',
});

const gridEvents: VxeGridListeners = {};
const tableRef = useTemplateRef<VxeGridInstance<ModuleSeed>>('tableRef');

const alertType = computed(() => {
  if (!result.value) {
    return 'info' as const;
  }
  if (result.value.errors.length > 0) {
    return 'error' as const;
  }
  return result.value.warnings.length > 0
    ? ('warning' as const)
    : ('success' as const);
});

function moduleDetail(item: ModuleSeedSyncResult['modules'][number]) {
  const counts = t('pages.system.moduleSeed.moduleCounts', {
    menus: item.menus,
    dictTypes: item.dictTypes,
    dictData: item.dictData,
    configs: item.configs,
  });
  const message = item.message
    ? t('pages.system.moduleSeed.moduleMessage', { message: item.message })
    : '';
  const detail = `${counts}${message}`;
  return item.applied
    ? detail
    : t('pages.system.moduleSeed.notApplied', { detail });
}

async function handleSync() {
  syncing.value = true;
  try {
    result.value = await moduleSeedSync();
    await tableRef.value?.commitProxy('query');
  } finally {
    syncing.value = false;
  }
}

/** 导入演示数据：安装时未勾选的场景下补装；幂等，重复点击只补缺 */
function handleImportDemoData() {
  window.modal.confirm({
    title: t('pages.system.moduleSeed.importDemoData'),
    content: t('pages.system.moduleSeed.importDemoContent'),
    okText: t('pages.common.import'),
    onOk: async () => {
      importingDemo.value = true;
      try {
        demoResult.value = await demoDataImport();
        tableRef.value?.commitProxy('query');
      } finally {
        importingDemo.value = false;
      }
    },
  });
}
</script>

<template>
  <Page :auto-content-height="true">
    <div class="flex h-full flex-col gap-3">
      <Alert
        show-icon
        type="info"
        :message="$t('pages.system.moduleSeed.syncHint')"
      />

      <Alert v-if="result" show-icon :type="alertType">
        <template #message>
          {{
            $t('pages.system.moduleSeed.syncDone', {
              elapsed: result.elapsedMs,
              trigger: result.trigger,
            })
          }}
        </template>
        <template #description>
          <div>
            {{
              $t('pages.system.moduleSeed.insertedSummary', {
                menus: result.menuInserted,
                updated: result.menuUpdated,
                dictTypes: result.dictTypeInserted,
                dictData: result.dictDataInserted,
                configs: result.configInserted,
                roleMenus: result.roleMenuInserted,
              })
            }}
          </div>
          <div v-for="item in result.modules" :key="item.moduleName">
            {{
              $t('pages.system.moduleSeed.moduleLine', {
                module: item.moduleName,
                detail: moduleDetail(item),
              })
            }}
          </div>
          <div v-if="result.disabledModules.length > 0">
            {{
              $t('pages.system.moduleSeed.disabledModules', {
                modules: result.disabledModules.join(
                  $t('pages.system.moduleSeed.listSeparator'),
                ),
              })
            }}
          </div>
          <div v-if="result.warnings.length > 0">
            {{
              $t('pages.system.moduleSeed.warnings', {
                warnings: result.warnings.join(
                  $t('pages.system.moduleSeed.sentenceSeparator'),
                ),
              })
            }}
          </div>
          <div v-if="result.errors.length > 0">
            {{
              $t('pages.system.moduleSeed.errors', {
                errors: result.errors.join(
                  $t('pages.system.moduleSeed.sentenceSeparator'),
                ),
              })
            }}
          </div>
        </template>
      </Alert>

      <Alert v-if="demoResult" show-icon type="success">
        <template #message>
          {{
            demoResult.alreadyInstalled
              ? $t('pages.system.moduleSeed.demoAlreadyInstalled')
              : $t('pages.system.moduleSeed.demoImported')
          }}
        </template>
        <template #description>
          <div>
            {{
              $t('pages.system.moduleSeed.demoSummary', {
                depts: demoResult.depts,
                posts: demoResult.posts,
                roles: demoResult.roles,
                users: demoResult.users,
                billRules: demoResult.billRules,
                menus: demoResult.menuInserted,
                dictTypes: demoResult.dictTypeInserted,
                dictData: demoResult.dictDataInserted,
                roleMenus: demoResult.roleMenuInserted,
              })
            }}
          </div>
          <div v-for="(message, index) in demoResult.messages" :key="index">
            {{ message }}
          </div>
        </template>
      </Alert>

      <div class="bg-card flex-1 overflow-hidden rounded-lg">
        <VxeGrid
          ref="tableRef"
          class="pt-0 pb-2"
          v-bind="gridOptions"
          v-on="gridEvents"
        >
          <template #toolbar-left>
            <div class="text-[16px] font-medium">
              {{ $t('pages.system.moduleSeed.list') }}
            </div>
          </template>
          <template #toolbar-right>
            <div class="flex items-center gap-2">
              <Button
                :icon="h(ReloadOutlined)"
                :loading="syncing"
                @click="tableRef?.commitProxy('query')"
              >
                {{ $t('pages.common.refresh') }}
              </Button>
              <Button
                v-access:code="['system:moduleSeed:sync']"
                :disabled="syncing"
                :icon="h(ExperimentOutlined)"
                :loading="importingDemo"
                @click="handleImportDemoData"
              >
                {{ $t('pages.system.moduleSeed.importDemoData') }}
              </Button>
              <Button
                v-access:code="['system:moduleSeed:sync']"
                :icon="h(SyncOutlined)"
                :loading="syncing"
                type="primary"
                @click="handleSync"
              >
                {{ $t('pages.system.moduleSeed.syncModules') }}
              </Button>
            </div>
          </template>
        </VxeGrid>
      </div>
    </div>
  </Page>
</template>
