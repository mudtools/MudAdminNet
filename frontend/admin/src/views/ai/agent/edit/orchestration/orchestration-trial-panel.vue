<script lang="ts" setup>
import type { ID } from '@/api/common';
import type { AiDialogPlatform } from '@mud/ai/views';
import type { AiAgentBasicConfig } from '@mud/contracts/ai';

import { computed } from 'vue';
import { useI18n } from 'vue-i18n';

import { appConfig } from '@/hooks/app-config';
import {
  CloseOutlined,
  ExpandOutlined,
  ReloadOutlined,
} from '@antdv-next/icons';
import { AiDialog } from '@mud/ai/views';
import { Tooltip } from 'antdv-next';

import { useAdminAiPlatform } from '../../../assistant/platform';

defineOptions({ name: 'OrchestrationTrialPanel' });

defineProps<{
  agentVersionId?: ID | null;
  previewAgentBasic?: AiAgentBasicConfig | null;
  reloadKey?: number;
}>();

const emit = defineEmits<{ close: []; openModal: []; reload: [] }>();

const { t } = useI18n();
const basePlatform = useAdminAiPlatform();

const previewPlatform = computed<AiDialogPlatform>(() => ({
  ...basePlatform,
  streamUrl: `${appConfig.apiURL}/ai/agent/preview-chat/stream`,
}));
</script>

<template>
  <aside
    class="bg-card flex min-h-0 flex-col overflow-hidden rounded-lg border"
  >
    <div class="flex h-11 shrink-0 items-center justify-between border-b px-3">
      <span class="truncate text-xs font-semibold">
        {{ t('pages.ai.agent.orchTrialTitle') }}
      </span>
      <div class="flex items-center gap-0.5">
        <Tooltip>
          <template #title>{{ t('pages.ai.agent.orchTrialReload') }}</template>
          <a-button size="small" type="text" @click="emit('reload')">
            <ReloadOutlined class="text-xs" />
          </a-button>
        </Tooltip>
        <Tooltip>
          <template #title>{{
            t('pages.ai.agent.orchTrialOpenModal')
          }}</template>
          <a-button size="small" type="text" @click="emit('openModal')">
            <ExpandOutlined class="text-xs" />
          </a-button>
        </Tooltip>
        <a-button size="small" type="text" @click="emit('close')">
          <CloseOutlined class="text-xs" />
        </a-button>
      </div>
    </div>
    <div
      class="bg-muted/30 text-muted-foreground border-b px-3 py-2 text-[11px] leading-4"
    >
      {{ t('pages.ai.agent.orchTrialHint') }}
    </div>
    <div class="min-h-0 flex-1 overflow-hidden p-2">
      <AiDialog
        v-if="agentVersionId !== null && agentVersionId !== undefined"
        :key="reloadKey"
        embedded
        :enable-agent-picker="false"
        :lock-agent="true"
        :platform="previewPlatform"
        :preview-agent-basic="previewAgentBasic ?? undefined"
        :preview-agent-version-id="agentVersionId"
        :show-session-sidebar="false"
      />
    </div>
  </aside>
</template>
