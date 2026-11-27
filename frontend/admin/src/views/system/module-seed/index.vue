<script lang="ts" setup>
import type {
  DemoDataResult,
  ModuleSeed,
  ModuleSeedSyncResult,
} from '@/api/system/module-seed/model';
import type {
  VxeGridInstance,
  VxeGridListeners,
  VxeGridProps,
} from 'vxe-table';

import { computed, ref, useTemplateRef } from 'vue';

import {
  demoDataImport,
  moduleSeedList,
  moduleSeedSync,
} from '@/api/system/module-seed';
import { Page } from '@/components';
import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import { dateCell } from '@mud/foundation';
import { Alert, Button } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

const syncing = ref(false);
const importingDemo = ref(false);
const result = ref<ModuleSeedSyncResult>();
const demoResult = ref<DemoDataResult>();

const columns: VxeGridProps['columns'] = [
  { type: 'seq', title: '序号', width: 50, align: 'center' },
  { title: '模块', field: 'moduleName', minWidth: 140 },
  { title: '种子版本', field: 'seedVersion', width: 120 },
  { title: '菜单', field: 'menuCount', width: 90 },
  { title: '字典类型', field: 'dictTypeCount', width: 110 },
  { title: '字典数据', field: 'dictDataCount', width: 110 },
  { title: '参数', field: 'configCount', width: 90 },
  { title: '最近同步', field: 'appliedAt', formatter: dateCell, minWidth: 180 },
];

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
  const counts = `菜单 ${item.menus}、字典类型 ${item.dictTypes}、字典数据 ${item.dictData}、参数 ${item.configs}`;
  const message = item.message ? `；${item.message}` : '';
  return item.applied ? `${counts}${message}` : `${counts}${message}（未应用）`;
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
    title: '导入演示数据',
    content:
      '将写入演示部门与岗位、演示账号 test / test1（初始密码 666666）、请假示例流程与示例单据规则。生产环境请谨慎使用，导入后请及时修改或停用演示账号。',
    okText: '导入',
    onOk: async () => {
      importingDemo.value = true;
      try {
        demoResult.value = await demoDataImport();
        await tableRef.value?.commitProxy('query');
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
        message="同步会补齐缺失数据，并按种子声明更新菜单名称/父子/排序/路径/图标（不覆盖权限码）；不删除菜单；模块被移除时其菜单会停用并保留数据，重新启用后自动恢复。"
      />

      <Alert v-if="result" show-icon :type="alertType">
        <template #message>
          同步完成（{{ result.elapsedMs }} ms，触发来源 {{ result.trigger }}）
        </template>
        <template #description>
          <div>
            新增：菜单 {{ result.menuInserted }}、更新菜单
            {{ result.menuUpdated }}、字典类型
            {{ result.dictTypeInserted }}、字典数据
            {{ result.dictDataInserted }}、参数
            {{ result.configInserted }}、授权
            {{ result.roleMenuInserted }}
          </div>
          <div v-for="item in result.modules" :key="item.moduleName">
            {{ item.moduleName }}：{{ moduleDetail(item) }}
          </div>
          <div v-if="result.disabledModules.length > 0">
            已停用模块菜单：{{ result.disabledModules.join('、') }}
          </div>
          <div v-if="result.warnings.length > 0">
            告警：{{ result.warnings.join('；') }}
          </div>
          <div v-if="result.errors.length > 0">
            错误：{{ result.errors.join('；') }}
          </div>
        </template>
      </Alert>

      <Alert v-if="demoResult" show-icon type="success">
        <template #message>
          {{
            demoResult.alreadyInstalled
              ? '演示数据已存在，本次仅补齐缺失项'
              : '演示数据导入完成'
          }}
        </template>
        <template #description>
          <div>
            新增：部门 {{ demoResult.depts }}、岗位 {{ demoResult.posts }}、角色
            {{ demoResult.roles }}、演示账号
            {{ demoResult.users }}、示例单据规则
            {{ demoResult.billRules }}、菜单
            {{ demoResult.menuInserted }}、字典类型
            {{ demoResult.dictTypeInserted }}、字典数据
            {{ demoResult.dictDataInserted }}、授权
            {{ demoResult.roleMenuInserted }}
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
            <div class="text-[16px] font-medium">模块种子登记</div>
          </template>
          <template #toolbar-right>
            <div class="flex items-center gap-2">
              <Button
                :loading="syncing"
                @click="tableRef?.commitProxy('query')"
              >
                刷新
              </Button>
              <Button
                v-access:code="['system:moduleSeed:sync']"
                :loading="importingDemo"
                :disabled="syncing"
                @click="handleImportDemoData"
              >
                导入演示数据
              </Button>
              <Button
                v-access:code="['system:moduleSeed:sync']"
                type="primary"
                :loading="syncing"
                @click="handleSync"
              >
                同步模块数据
              </Button>
            </div>
          </template>
        </VxeGrid>
      </div>
    </div>
  </Page>
</template>
