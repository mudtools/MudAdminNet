<script setup lang="ts">
import type { OrgSyncRunResult } from '@/api/org-sync/model';

import { computed } from 'vue';

import { useVbenModal } from '@/components';
import { $t } from '@/locales';
import { Descriptions, DescriptionsItem } from 'antdv-next';

const [BasicModal, modalApi] = useVbenModal({
  width: 640,
  onConfirm: async () => {
    await modalApi.close();
  },
});

const result = computed<null | OrgSyncRunResult>(() => {
  return (modalApi.getData() as { result?: OrgSyncRunResult })?.result ?? null;
});

const countEntries = computed(() => {
  const counts = result.value?.counts ?? {};
  return Object.entries(counts);
});
</script>

<template>
  <BasicModal :title="$t('pages.system.orgSync.runResult')">
    <div v-if="result" class="flex flex-col gap-3">
      <Descriptions :column="1" bordered size="small">
        <DescriptionsItem :label="$t('pages.system.orgSync.dryRunFlag')">
          {{
            result.dryRun
              ? $t('pages.system.orgSync.yes')
              : $t('pages.system.orgSync.no')
          }}
        </DescriptionsItem>
        <DescriptionsItem
          v-if="result.runId"
          :label="$t('pages.system.orgSync.runId')"
        >
          {{ result.runId }}
        </DescriptionsItem>
      </Descriptions>
      <div class="font-medium">
        {{ $t('pages.system.orgSync.countTitle') }}
      </div>
      <div class="grid grid-cols-2 gap-2">
        <div
          v-for="[key, value] in countEntries"
          :key="key"
          class="bg-card flex items-center justify-between rounded px-3 py-2"
        >
          <span>{{ key }}</span>
          <span class="font-medium">{{ value }}</span>
        </div>
      </div>
      <template v-if="result.warnings.length">
        <div class="text-danger font-medium">
          {{ $t('pages.system.orgSync.warningTitle') }}
        </div>
        <ul class="list-disc pl-5">
          <li v-for="(warning, index) in result.warnings" :key="index">
            {{ warning }}
          </li>
        </ul>
      </template>
    </div>
  </BasicModal>
</template>
