<script lang="ts" setup>
import type { AboutInfo } from '@/api/system/about/model';
import type { DescriptionsProps, TableProps } from 'antdv-next';

import { computed, h, onMounted, ref } from 'vue';

import { aboutInfo } from '@/api/system/about';
import { Page } from '@/components';
import { Alert, Button, Card, Descriptions, Table, Tag } from 'antdv-next';
import dayjs from 'dayjs';

defineOptions({ name: 'About' });

declare global {
  const __VBEN_ADMIN_METADATA__: {
    authorEmail: string;
    authorName: string;
    authorUrl: string;
    buildTime: string;
    dependencies: Record<string, string>;
    description: string;
    devDependencies: Record<string, string>;
    homepage: string;
    license: string;
    repositoryUrl: string;
    version: string;
  };
}

type AboutDescriptionItem = NonNullable<DescriptionsProps['items']>;

const description =
  'RuoYi-Vue-Plus 的 .NET 10 重写版：后端采用 DDD + CQRS + FreeSql，管理端基于 Vben 5.7 单仓重构、组件库为 antdv-next，本页汇总前后端版本与运行信息。';
const name = 'MudAdmin.Net';
const title = '关于项目';

const renderLink = (href: string, text: string) =>
  h(
    'a',
    { href, target: '_blank', class: 'vben-link' },
    { default: () => text },
  );

const {
  authorName,
  authorUrl,
  buildTime,
  dependencies = {},
  devDependencies = {},
  license,
  version,
  // vite inject-metadata 插件注入的全局变量
} = __VBEN_ADMIN_METADATA__ || {};

const descriptionColumn = {
  lg: 4,
  md: 3,
  sm: 1,
  xl: 4,
  xs: 1,
};

/* ---------------------------------- 前端 ---------------------------------- */

const baseInfoItems = computed<AboutDescriptionItem>(() => [
  {
    content: version,
    label: '版本号',
  },
  {
    content: license,
    label: '开源许可协议',
  },
  {
    content: buildTime,
    label: '最后构建时间',
  },
  {
    content: renderLink('https://gitee.com/mudtools/RuoYiPlusNet/', '点击查看'),
    label: '文档地址',
  },
  {
    content: renderLink('https://gitee.com/dapppp/bell-plus', '点击查看'),
    label: 'Gitee',
  },
  {
    content: h('div', [renderLink(authorUrl, `${authorName}  `)]),
    label: '作者',
  },
]);

/** 前端关键技术栈：只挑代表项，全量依赖见 package.json */
const keyFrontendPackages = [
  { category: '框架', pkg: 'vue' },
  { category: '路由', pkg: 'vue-router' },
  { category: '状态管理', pkg: 'pinia' },
  { category: 'UI 组件库', pkg: 'antdv-next' },
  { category: '图标', pkg: '@iconify/vue' },
  { category: '请求库', pkg: 'alova' },
  { category: '构建工具', pkg: 'vite' },
  { category: '语言', pkg: 'typescript' },
  { category: '样式方案', pkg: 'tailwindcss' },
  { category: '国际化', pkg: 'vue-i18n' },
  { category: '表格', pkg: 'vxe-table' },
  { category: '表单设计器', pkg: 'form-create-antd-designer-next' },
  { category: '图表', pkg: 'echarts' },
  { category: '富文本', pkg: '@tiptap/vue-3' },
  { category: '组合式工具', pkg: '@vueuse/core' },
];

const frontendStackRows = computed(() =>
  keyFrontendPackages.map(({ category, pkg }) => ({
    category,
    pkg,
    version: dependencies[pkg] ?? devDependencies[pkg] ?? '-',
  })),
);

const frontendColumns: TableProps['columns'] = [
  { dataIndex: 'category', title: '能力', width: 140 },
  { dataIndex: 'pkg', title: '依赖包', width: 260 },
  { dataIndex: 'version', title: '版本' },
];

/* ---------------------------------- 后端 ---------------------------------- */

const backendInfo = ref<AboutInfo>();
const backendLoading = ref(false);
const backendError = ref('');

async function loadBackendInfo() {
  if (backendLoading.value) {
    return;
  }
  backendLoading.value = true;
  try {
    backendInfo.value = await aboutInfo();
    backendError.value = '';
  } catch {
    // 后端未启动或网关不可达时不阻断页面，仅降级提示
    backendError.value = '后端服务信息加载失败，请确认服务端已启动或稍后重试';
  } finally {
    backendLoading.value = false;
  }
}

const environmentColor: Record<string, string> = {
  Development: 'blue',
  Production: 'green',
  Staging: 'orange',
};

function renderEnvironment(environment?: string) {
  if (!environment) {
    return '-';
  }
  return h(
    Tag,
    { color: environmentColor[environment] ?? 'default' },
    () => environment,
  );
}

function formatTime(value?: string) {
  if (!value) {
    return '-';
  }
  const time = dayjs(value);
  return time.isValid() ? time.format('YYYY-MM-DD HH:mm:ss') : '-';
}

function formatUptime(seconds?: number) {
  if (seconds === undefined || seconds < 0) {
    return '-';
  }
  const days = Math.floor(seconds / 86_400);
  const hours = Math.floor((seconds % 86_400) / 3600);
  const minutes = Math.floor((seconds % 3600) / 60);
  if (days > 0) {
    return `${days} 天 ${hours} 小时`;
  }
  if (hours > 0) {
    return `${hours} 小时 ${minutes} 分`;
  }
  return `${minutes} 分 ${seconds % 60} 秒`;
}

const backendInfoItems = computed<AboutDescriptionItem>(() => {
  const info = backendInfo.value;
  if (!info) {
    return [];
  }
  return [
    { label: '服务标识', content: info.product ?? '-' },
    { label: '服务版本', content: info.version ?? '-' },
    { label: '运行环境', content: renderEnvironment(info.environment) },
    { label: '运行时', content: info.frameworkDescription ?? '-' },
    { label: '操作系统', content: info.osDescription ?? '-' },
    { label: '系统架构', content: info.osArchitecture ?? '-' },
    { label: '进程架构', content: info.processArchitecture ?? '-' },
    { label: '主机名', content: info.machineName ?? '-' },
    { label: '时区', content: info.timeZone ?? '-' },
    { label: '启动时间', content: formatTime(info.startedAt) },
    { label: '已运行', content: formatUptime(info.uptimeSeconds) },
    { label: '服务器时间', content: formatTime(info.serverTime) },
  ];
});

const componentColumns: TableProps['columns'] = [
  { dataIndex: 'name', title: '组件', width: 240 },
  { dataIndex: 'version', title: '版本', width: 110 },
  { dataIndex: 'description', title: '说明', ellipsis: true },
];

onMounted(loadBackendInfo);
</script>

<template>
  <Page :title="title" content-class="flex flex-col gap-4">
    <template #description>
      <p class="text-foreground mt-3 text-sm/6">
        <a href="https://www.baidu.com" class="vben-link" target="_blank">
          {{ name }}
        </a>
        {{ description }}
      </p>
    </template>

    <Alert
      v-if="backendError"
      show-icon
      type="warning"
      :message="backendError"
    />

    <Card size="small" title="前端基本信息">
      <Descriptions
        :column="descriptionColumn"
        :items="baseInfoItems"
        bordered
        size="small"
      />
    </Card>

    <Card size="small" title="前端关键技术栈">
      <Table
        :columns="frontendColumns"
        :data-source="frontendStackRows"
        :pagination="false"
        row-key="pkg"
        size="small"
      />
    </Card>

    <Card size="small" title="后端服务信息">
      <template #extra>
        <div class="flex items-center gap-2">
          <Tag :color="backendInfo ? 'green' : 'red'">
            {{ backendInfo ? '服务在线' : '未连接' }}
          </Tag>
          <Button
            size="small"
            :loading="backendLoading"
            @click="loadBackendInfo"
          >
            刷新
          </Button>
        </div>
      </template>
      <Descriptions
        v-if="backendInfoItems.length > 0"
        :column="descriptionColumn"
        :items="backendInfoItems"
        bordered
        size="small"
      />
      <div v-else class="text-sm text-gray-500">
        {{ backendLoading ? '正在获取后端服务信息…' : '暂无后端服务信息' }}
      </div>
    </Card>

    <Card size="small" title="后端关键组件">
      <Table
        :columns="componentColumns"
        :data-source="backendInfo?.components ?? []"
        :loading="backendLoading"
        :pagination="false"
        row-key="name"
        size="small"
      />
    </Card>
  </Page>
</template>
