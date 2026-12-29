<script lang="ts" setup>
import type { ID } from '@/api/common';
import type { AiDialogPlatform } from '@mud/ai/views';
import type { AiAgentBasicConfig, AiChatStreamChunk } from '@mud/contracts/ai';

import { computed } from 'vue';
import { useI18n } from 'vue-i18n';

import { appConfig } from '@/hooks/app-config';
import {
  ExpandOutlined,
  InfoCircleOutlined,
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

const emit = defineEmits<{
  openModal: [];
  reload: [];
  streamChunk: [chunk: AiChatStreamChunk];
}>();

const { t } = useI18n();
const basePlatform = useAdminAiPlatform();

const previewPlatform = computed<AiDialogPlatform>(() => ({
  ...basePlatform,
  onStreamChunk: (chunk) => emit('streamChunk', chunk),
  streamUrl: `${appConfig.apiURL}/ai/agent/preview-chat/stream`,
}));
</script>

<template>
  <div class="flex min-h-0 flex-1 flex-col overflow-hidden">
    <div class="flex h-9 shrink-0 items-center justify-between border-b px-2.5">
      <Tooltip>
        <template #title>{{ t('pages.ai.agent.orchTrialHint') }}</template>
        <span
          class="text-muted-foreground inline-flex cursor-help items-center gap-1 text-[11px]"
        >
          <InfoCircleOutlined />
          {{ t('pages.ai.agent.orchestrationTryRun') }}
        </span>
      </Tooltip>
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
      </div>
    </div>
    <div class="min-h-0 flex-1 overflow-hidden px-2 pt-1 pb-2">
      <AiDialog
        v-if="agentVersionId !== null && agentVersionId !== undefined"
        :key="reloadKey"
        preview-compact
        embedded
        :enable-agent-picker="false"
        :lock-agent="true"
        :platform="previewPlatform"
        :preview-agent-basic="previewAgentBasic ?? undefined"
        :preview-agent-version-id="agentVersionId"
        :show-session-sidebar="false"
      />
      <div
        v-else
        class="flex h-full flex-col items-center justify-center gap-3 px-4 text-center"
      >
        <p class="text-muted-foreground text-xs leading-5">
          {{ t('pages.ai.agent.orchTrialHint') }}
        </p>
        <a-button size="small" type="primary" @click="emit('reload')">
          {{ t('pages.ai.agent.orchestrationTryRun') }}
        </a-button>
      </div>
    </div>
  </div>
</template>
