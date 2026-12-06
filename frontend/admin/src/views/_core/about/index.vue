<script lang="ts" setup>
import type { AboutInfo } from '@/api/system/about/model';
import type { DescriptionsProps, TableProps } from 'antdv-next';

import { computed, h, onMounted, ref } from 'vue';

import { aboutInfo } from '@/api/system/about';
import { Page } from '@/components';
import { ReloadOutlined } from '@antdv-next/icons';
import { BRAND_NAME } from '@mud/core/branding';
import { GITEE_LINK } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Alert, Button, Card, Descriptions, Table, Tag } from 'antdv-next';
import dayjs from 'dayjs';

defineOptions({ name: 'About' });

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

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

const name = BRAND_NAME;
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
    label: t('pages.core.about.version'),
  },
  {
    content: license,
    label: t('pages.core.about.license'),
  },
  {
    content: buildTime,
    label: t('pages.core.about.buildTime'),
  },
  {
    content: renderLink(docsUrl, t('pages.core.about.viewDocs')),
    label: t('pages.core.about.docsUrl'),
  },
  {
    content: renderLink(repositoryUrl, t('pages.core.about.viewSource')),
    label: t('pages.core.about.codeRepository'),
  },
  {
    content: renderLink(authorUrl, authorName),
    label: t('pages.core.about.author'),
  },
]);

/** 前端关键技术栈：只挑代表项，全量依赖见 package.json */
const keyFrontendPackages = [
  { category: 'pages.core.about.categories.framework', pkg: 'vue' },
  { category: 'pages.core.about.categories.router', pkg: 'vue-router' },
  { category: 'pages.core.about.categories.stateManagement', pkg: 'pinia' },
  { category: 'pages.core.about.categories.uiLibrary', pkg: 'antdv-next' },
  { category: 'pages.core.about.categories.icon', pkg: '@iconify/vue' },
  { category: 'pages.core.about.categories.httpClient', pkg: 'alova' },
  { category: 'pages.core.about.categories.buildTool', pkg: 'vite' },
  { category: 'pages.core.about.categories.language', pkg: 'typescript' },
  { category: 'pages.core.about.categories.styling', pkg: 'tailwindcss' },
  { category: 'pages.core.about.categories.i18n', pkg: 'vue-i18n' },
  { category: 'pages.core.about.categories.table', pkg: 'vxe-table' },
  {
    category: 'pages.core.about.categories.formDesigner',
    pkg: 'form-create-antd-designer-next',
  },
  { category: 'pages.core.about.categories.chart', pkg: 'echarts' },
  { category: 'pages.core.about.categories.richText', pkg: '@tiptap/vue-3' },
  { category: 'pages.core.about.categories.composables', pkg: '@vueuse/core' },
];

const frontendStackRows = computed(() =>
  keyFrontendPackages.map(({ category, pkg }) => ({
    category: t(category),
    pkg,
    version: dependencies[pkg] ?? devDependencies[pkg] ?? '-',
  })),
);

const frontendColumns = computed<TableProps['columns']>(() => [
  {
    dataIndex: 'category',
    title: t('pages.core.about.capability'),
    width: 120,
  },
  {
    dataIndex: 'pkg',
    title: t('pages.core.about.package'),
    ellipsis: true,
    render: (value: string) => h('span', { class: 'font-mono text-xs' }, value),
  },
  {
    dataIndex: 'version',
    title: t('pages.core.about.versionLabel'),
    width: 96,
    align: 'right',
    render: (value: string) =>
      h('span', { class: 'font-mono text-xs tabular-nums' }, value),
  },
]);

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
    backendError.value = t('pages.core.about.backendLoadFailed');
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
    return t('pages.core.about.durationDaysHours', { days, hours });
  }
  if (hours > 0) {
    return t('pages.core.about.durationHoursMinutes', { hours, minutes });
  }
  return t('pages.core.about.durationMinutesSeconds', {
    minutes,
    seconds: seconds % 60,
  });
}

/** 概览指标：只放排查时最先看、且不与下方明细重复的几项 */
const kpiItems = computed(() => {
  const info = backendInfo.value;
  return [
    {
      label: t('pages.core.about.runtime'),
      value: info?.frameworkDescription ?? '-',
    },
    {
      label: t('pages.core.about.uptime'),
      value: info ? formatUptime(info.uptimeSeconds) : '-',
    },
    {
      label: t('pages.core.about.serverTime'),
      value: formatTime(info?.serverTime),
    },
    { label: t('pages.core.about.hostName'), value: info?.machineName ?? '-' },
  ];
});

const backendInfoItems = computed<AboutDescriptionItem>(() => {
  const info = backendInfo.value;
  if (!info) {
    return [];
  }
  return [
    { label: t('pages.core.about.serviceId'), content: info.product ?? '-' },
    { label: t('pages.core.about.os'), content: info.osDescription ?? '-' },
    {
      label: t('pages.core.about.osArchitecture'),
      content: info.osArchitecture ?? '-',
    },
    {
      label: t('pages.core.about.processArchitecture'),
      content: info.processArchitecture ?? '-',
    },
    { label: t('pages.core.about.timeZone'), content: info.timeZone ?? '-' },
    {
      label: t('pages.core.about.startedAt'),
      content: formatTime(info.startedAt),
    },
  ];
});

const componentColumns = computed<TableProps['columns']>(() => [
  {
    dataIndex: 'name',
    title: t('pages.core.about.component'),
    ellipsis: true,
    render: (value: string) => h('span', { class: 'font-mono text-xs' }, value),
  },
  {
    dataIndex: 'version',
    title: t('pages.core.about.versionLabel'),
    width: 96,
    align: 'right',
    render: (value: string) =>
      h('span', { class: 'font-mono text-xs tabular-nums' }, value),
  },
  {
    dataIndex: 'description',
    title: t('pages.core.about.descriptionLabel'),
    ellipsis: true,
  },
]);

onMounted(loadBackendInfo);
</script>

<template>
  <Page
    :title="$t('pages.core.about.title')"
    content-class="flex flex-col gap-4"
  >
    <template #description>
      <p class="text-foreground/70 max-w-5xl text-sm leading-6">
        {{ $t('pages.core.about.description') }}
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
        <Button
          :icon="h(ReloadOutlined)"
          size="small"
          :loading="backendLoading"
          @click="loadBackendInfo"
        >
          {{ $t('pages.common.refresh') }}
        </Button>
      </template>
      <div
        class="flex flex-col gap-6 xl:flex-row xl:items-center xl:justify-between"
      >
        <div class="min-w-0 space-y-3">
          <div class="flex flex-wrap items-center gap-2">
            <span class="text-xl font-semibold tracking-tight">{{ name }}</span>
            <Tag color="blue">
              {{ $t('pages.core.about.frontendVersion', { version }) }}
            </Tag>
            <Tag v-if="backendInfo?.version" color="geekblue">
              {{
                $t('pages.core.about.backendVersion', {
                  version: backendInfo.version,
                })
              }}
            </Tag>
            <Tag
              v-if="backendInfo?.environment"
              :color="environmentColor[backendInfo.environment] ?? 'default'"
            >
              {{ backendInfo.environment }}
            </Tag>
            <Tag :color="backendInfo ? 'green' : 'red'">
              {{
                backendInfo
                  ? $t('pages.core.about.serviceOnline')
                  : $t('pages.core.about.serviceOffline')
              }}
            </Tag>
          </div>
          <div
            class="text-foreground/60 flex flex-wrap items-center gap-x-5 gap-y-2 text-sm"
          >
            <a class="vben-link" :href="docsUrl" target="_blank">
              {{ $t('pages.core.about.devDocs') }}
            </a>
            <a class="vben-link" :href="repositoryUrl" target="_blank">
              {{ $t('pages.core.about.codeRepository') }}
            </a>
            <a class="vben-link" :href="authorUrl" target="_blank">
              {{ $t('pages.core.about.authorWithName', { name: authorName }) }}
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
      <Card
        class="h-full"
        size="small"
        :title="$t('pages.core.about.frontendInfo')"
      >
        <Descriptions
          :column="infoColumn"
          :items="baseInfoItems"
          size="small"
        />
      </Card>

      <Card
        class="h-full"
        size="small"
        :title="$t('pages.core.about.backendService')"
      >
        <Descriptions
          v-if="backendInfoItems.length > 0"
          :column="infoColumn"
          :items="backendInfoItems"
          size="small"
        />
        <div v-else class="text-sm text-gray-500">
          {{
            backendLoading
              ? $t('pages.core.about.loadingBackend')
              : $t('pages.core.about.emptyBackend')
          }}
        </div>
      </Card>
    </div>

    <div class="grid grid-cols-1 gap-4 xl:grid-cols-2">
      <Card
        class="h-full"
        size="small"
        :title="$t('pages.core.about.frontendStack')"
      >
        <Table
          :columns="frontendColumns"
          :data-source="frontendStackRows"
          :pagination="false"
          row-key="pkg"
          size="small"
        />
      </Card>

      <Card
        class="h-full"
        size="small"
        :title="$t('pages.core.about.backendComponents')"
      >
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
