<script lang="ts" setup>
import type {
  ModuleSeed,
  ModuleSeedSyncResult,
} from '@/api/system/module-seed/model';

import { onMounted, ref } from 'vue';

import { moduleSeedList, moduleSeedSync } from '@/api/system/module-seed';
import { Page } from '@/components';

const loading = ref(false);
const syncing = ref(false);
const rows = ref<ModuleSeed[]>([]);
const result = ref<ModuleSeedSyncResult>();

const columns = [
  { title: '模块', dataIndex: 'moduleName', key: 'moduleName', width: 140 },
  {
    title: '种子版本',
    dataIndex: 'seedVersion',
    key: 'seedVersion',
    width: 110,
  },
  { title: '菜单', dataIndex: 'menuCount', key: 'menuCount', width: 80 },
  {
    title: '字典类型',
    dataIndex: 'dictTypeCount',
    key: 'dictTypeCount',
    width: 100,
  },
  {
    title: '字典数据',
    dataIndex: 'dictDataCount',
    key: 'dictDataCount',
    width: 100,
  },
  { title: '参数', dataIndex: 'configCount', key: 'configCount', width: 80 },
  { title: '最近同步', dataIndex: 'appliedAt', key: 'appliedAt' },
];

onMounted(load);

async function load() {
  loading.value = true;
  try {
    rows.value = await moduleSeedList();
  } finally {
    loading.value = false;
  }
}

async function handleSync() {
  syncing.value = true;
  try {
    result.value = await moduleSeedSync();
    await load();
  } finally {
    syncing.value = false;
  }
}

function formatTime(value?: string) {
  return value ? new Date(value).toLocaleString() : '-';
}
</script>

<template>
  <Page>
    <a-card size="small" title="模块数据同步">
      <template #extra>
        <a-space>
          <a-button :loading="loading" @click="load">刷新</a-button>
          <a-button
            v-access:code="['system:moduleSeed:sync']"
            type="primary"
            :loading="syncing"
            @click="handleSync"
          >
            同步模块数据
          </a-button>
        </a-space>
      </template>

      <a-alert
        show-icon
        style="margin-bottom: 12px"
        type="info"
        message="同步只补缺：不覆盖已有数据、不删除菜单；模块被移除时其菜单会停用并保留历史数据。"
      />

      <a-table
        :columns="columns"
        :data-source="rows"
        :loading="loading"
        :pagination="false"
        row-key="moduleName"
        size="small"
      >
        <template #bodyCell="{ column, record }">
          <template v-if="column.key === 'appliedAt'">
            {{ formatTime(record.appliedAt) }}
          </template>
        </template>
      </a-table>

      <a-alert
        v-if="result"
        show-icon
        style="margin-top: 12px"
        :type="result.errors.length > 0 ? 'warning' : 'success'"
      >
        <template #message> 同步完成（{{ result.elapsedMs }} ms） </template>
        <template #description>
          <div>
            新增：菜单 {{ result.menuInserted }}、字典类型
            {{ result.dictTypeInserted }}、字典数据
            {{ result.dictDataInserted }}、参数
            {{ result.configInserted }}、授权
            {{ result.roleMenuInserted }}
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
      </a-alert>
    </a-card>
  </Page>
</template>
