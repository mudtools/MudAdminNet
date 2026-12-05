<script setup lang="tsx">
import type { RedisInfo } from '@/api/monitor/cache';
import type { DescriptionsProps } from 'antdv-next';

import { computed } from 'vue';

import { useI18n } from '@mud/ui/locales';
import { Descriptions } from 'antdv-next';

interface IRedisInfo extends RedisInfo {
  dbSize: string;
}

const props = defineProps<{ data: IRedisInfo }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const items = computed<DescriptionsProps['items']>(() => {
  const { data } = props;
  return [
    {
      content: data.redis_version,
      label: t('pages.monitor.cache.redisVersion'),
    },
    {
      content:
        data.redis_mode === 'standalone'
          ? t('pages.monitor.cache.standaloneMode')
          : t('pages.monitor.cache.clusterMode'),
      label: t('pages.monitor.cache.redisMode'),
    },
    {
      content: data.tcp_port,
      label: t('pages.monitor.cache.tcpPort'),
    },
    {
      content: data.connected_clients,
      label: t('pages.monitor.cache.connectedClients'),
    },
    {
      content: t('pages.monitor.cache.uptimeDays', {
        days: data.uptime_in_days ?? 0,
      }),
      label: t('pages.monitor.cache.uptime'),
    },
    {
      content: data.used_memory_human,
      label: t('pages.monitor.cache.usedMemory'),
    },
    {
      content: Number.parseFloat(data?.used_cpu_user_children ?? '0').toFixed(
        2,
      ),
      label: t('pages.monitor.cache.usedCpu'),
    },
    {
      content: data.maxmemory_human,
      label: t('pages.monitor.cache.maxMemory'),
    },
    {
      content:
        data.aof_enabled === '0'
          ? t('pages.monitor.cache.no')
          : t('pages.monitor.cache.yes'),
      label: t('pages.monitor.cache.aofEnabled'),
    },
    {
      content: data.rdb_last_bgsave_status,
      label: t('pages.monitor.cache.rdbStatus'),
    },
    {
      content: data.dbSize,
      label: t('pages.monitor.cache.keyCount'),
    },
    {
      content: `${data.instantaneous_input_kbps}kps/${data.instantaneous_output_kbps}kps`,
      label: t('pages.monitor.cache.network'),
    },
  ];
});
</script>

<template>
  <Descriptions
    :column="{ lg: 4, md: 3, sm: 1, xl: 4, xs: 1 }"
    :items="items"
    bordered
    size="small"
  />
</template>
