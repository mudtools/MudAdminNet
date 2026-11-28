<script lang="ts" setup>
import type { AboutInfo } from '@/api/system/about/model';
import type { DescriptionsProps, TableProps } from 'antdv-next';

import { computed, h, onMounted, ref } from 'vue';

import { aboutInfo } from '@/api/system/about';
import { Page } from '@/components';
import { BRAND_NAME } from '@mud/core/branding';
import { GITEE_LINK } from '@mud/foundation';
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

/** 信息卡在窄栏内两列、手机端单列（与两栏栅格共用） */
const infoColumn = { sm: 2, xs: 1 };

const description =
  'Java RuoYi-Vue-Plus 6.x 的 .NET 10 + Vue 3 全量重写版：后端以 DDD + CQRS（Mediator）+ FreeSql 分层承载系统管理、监控调度、工作流、AI 助手与代码生成；前端基于 Vben 5.7 单仓重构，采用 Vue 3 + TypeScript + antdv-next + Tailwind CSS v4 + alova。';
const name = BRAND_NAME;
const title = '关于项目';
const repositoryUrl = GITEE_LINK;
const docsUrl = `${GITEE_LINK}/tree/master/docs`;
const authorName = 'mudtools';
const authorUrl = 'https://gitee.com/mudtools';

const renderLink = (href: string, text: string) =>
  h(
    'a',
    { href, target: '_blank', class: 'vben-link' },
    { default: () => text },
  );

const {
  buildTime,
  dependencies = {},
  devDependencies = {},
  license,
  version,
  // vite inject-metadata 插件注入的全局变量
} = __VBEN_ADMIN_METADATA__ || {};

const environmentColor: Record<string, string> = {
  Development: 'blue',
  Production: 'green',
  Staging: 'orange',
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
    content: renderLink(docsUrl, '查看文档'),
    label: '文档地址',
  },
  {
    content: renderLink(repositoryUrl, '查看源码'),
    label: '代码仓库',
  },
  {
    content: renderLink(authorUrl, authorName),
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
  { dataIndex: 'category', title: '能力', width: 120 },
  {
    dataIndex: 'pkg',
    title: '依赖包',
    ellipsis: true,
    render: (value: string) => h('span', { class: 'font-mono text-xs' }, value),
  },
  {
    dataIndex: 'version',
    title: '版本',
    width: 96,
    align: 'right',
    render: (value: string) =>
      h('span', { class: 'font-mono text-xs tabular-nums' }, value),
  },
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

/** 概览指标：只放排查时最先看、且不与下方明细重复的几项 */
const kpiItems = computed(() => {
  const info = backendInfo.value;
  return [
    { label: '.NET 运行时', value: info?.frameworkDescription ?? '-' },
    { label: '已运行', value: info ? formatUptime(info.uptimeSeconds) : '-' },
    { label: '服务端时间', value: formatTime(info?.serverTime) },
    { label: '主机名', value: info?.machineName ?? '-' },
  ];
});

const backendInfoItems = computed<AboutDescriptionItem>(() => {
  const info = backendInfo.value;
  if (!info) {
    return [];
  }
  return [
    { label: '服务标识', content: info.product ?? '-' },
    { label: '操作系统', content: info.osDescription ?? '-' },
    { label: '系统架构', content: info.osArchitecture ?? '-' },
    { label: '进程架构', content: info.processArchitecture ?? '-' },
    { label: '时区', content: info.timeZone ?? '-' },
    { label: '启动时间', content: formatTime(info.startedAt) },
  ];
});

const componentColumns: TableProps['columns'] = [
  {
    dataIndex: 'name',
    title: '组件',
    ellipsis: true,
    render: (value: string) => h('span', { class: 'font-mono text-xs' }, value),
  },
  {
    dataIndex: 'version',
    title: '版本',
    width: 96,
    align: 'right',
    render: (value: string) =>
      h('span', { class: 'font-mono text-xs tabular-nums' }, value),
  },
  { dataIndex: 'description', title: '说明', ellipsis: true },
];

onMounted(loadBackendInfo);
</script>

<template>
  <Page :title="title" content-class="flex flex-col gap-4">
    <template #description>
      <p class="text-foreground/70 max-w-5xl text-sm leading-6">
        {{ description }}
      </p>
    </template>

    <Alert
      v-if="backendError"
      show-icon
      type="warning"
      :message="backendError"
    />

    <Card size="small">
      <template #extra>
        <Button size="small" :loading="backendLoading" @click="loadBackendInfo">
          刷新
        </Button>
      </template>
      <div
        class="flex flex-col gap-6 xl:flex-row xl:items-center xl:justify-between"
      >
        <div class="min-w-0 space-y-3">
          <div class="flex flex-wrap items-center gap-2">
            <span class="text-xl font-semibold tracking-tight">{{ name }}</span>
            <Tag color="blue">前端 v{{ version }}</Tag>
            <Tag v-if="backendInfo?.version" color="geekblue">
              后端 v{{ backendInfo.version }}
            </Tag>
            <Tag
              v-if="backendInfo?.environment"
              :color="environmentColor[backendInfo.environment] ?? 'default'"
            >
              {{ backendInfo.environment }}
            </Tag>
            <Tag :color="backendInfo ? 'green' : 'red'">
              {{ backendInfo ? '服务在线' : '未连接' }}
            </Tag>
          </div>
          <div
            class="text-foreground/60 flex flex-wrap items-center gap-x-5 gap-y-2 text-sm"
          >
            <a class="vben-link" :href="docsUrl" target="_blank">开发文档</a>
            <a class="vben-link" :href="repositoryUrl" target="_blank">
              代码仓库
            </a>
            <a class="vben-link" :href="authorUrl" target="_blank">
              作者 {{ authorName }}
            </a>
          </div>
        </div>

        <div
          class="grid shrink-0 grid-cols-2 gap-x-10 gap-y-4 sm:grid-cols-4 xl:text-right"
        >
          <div v-for="item in kpiItems" :key="item.label" class="min-w-0">
            <div class="text-foreground/50 text-xs">{{ item.label }}</div>
            <div class="mt-1 truncate text-sm font-medium">
              {{ item.value }}
            </div>
          </div>
        </div>
      </div>
    </Card>

    <div class="grid grid-cols-1 gap-4 xl:grid-cols-2">
      <Card class="h-full" size="small" title="前端信息">
        <Descriptions
          :column="infoColumn"
          :items="baseInfoItems"
          size="small"
        />
      </Card>

      <Card class="h-full" size="small" title="后端服务">
        <Descriptions
          v-if="backendInfoItems.length > 0"
          :column="infoColumn"
          :items="backendInfoItems"
          size="small"
        />
        <div v-else class="text-sm text-gray-500">
          {{ backendLoading ? '正在获取后端服务信息…' : '暂无后端服务信息' }}
        </div>
      </Card>
    </div>

    <div class="grid grid-cols-1 gap-4 xl:grid-cols-2">
      <Card class="h-full" size="small" title="前端关键技术栈">
        <Table
          :columns="frontendColumns"
          :data-source="frontendStackRows"
          :pagination="false"
          row-key="pkg"
          size="small"
        />
      </Card>

      <Card class="h-full" size="small" title="后端关键组件">
        <Table
          :columns="componentColumns"
          :data-source="backendInfo?.components ?? []"
          :loading="backendLoading"
          :pagination="false"
          row-key="name"
          size="small"
        />
      </Card>
    </div>
  </Page>
</template>
