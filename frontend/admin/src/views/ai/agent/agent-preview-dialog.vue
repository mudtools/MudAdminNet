<script setup lang="ts">
import type { ID } from '@/api/common';
import type { AiDialogPlatform } from '@mud/ai/views';
import type { AiAgentBasicConfig } from '@mud/contracts/ai';

import { computed, ref } from 'vue';

import { useVbenModal } from '@/components';
import { appConfig } from '@/hooks/app-config';
import { AiDialog } from '@mud/ai/views';
import { useI18n } from '@mud/ui/locales';
import { Alert } from 'antdv-next';

import { useAdminAiPlatform } from '../assistant/platform';

/**
 * 草稿试聊抽屉（PRD-24 P2）：嵌入标准 AiDialog 的 embedded 形态，
 * 请求走 `/ai/agent/preview-chat/stream`（不落会话/不记用量、忽略 sessionId），
 * 配置取「最近一次保存的草稿版本」。权限由后端 ai:agent:edit 守护。
 */
const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const basePlatform = useAdminAiPlatform();
const previewPlatform = computed<AiDialogPlatform>(() => ({
  ...basePlatform,
  streamUrl: `${appConfig.apiURL}/ai/agent/preview-chat/stream`,
}));

/** 当前试聊的草稿版本：打开时由父组件通过 setData 传入 */
const agentVersionId = ref<ID | null>(null);
/**
 * 草稿的基础交互配置（背景图/开场白/快捷指令/推荐问题）：
 * 预览面板没有选中的真实智能体，展示项必须由父组件用当前表单值提供。
 */
const previewAgentBasic = ref<AiAgentBasicConfig | null>(null);

const [BasicModal, modalApi] = useVbenModal({
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const { agentVersionId: id, previewAgentBasic: basic } =
      modalApi.getData() as {
        agentVersionId?: ID | null;
        previewAgentBasic?: AiAgentBasicConfig | null;
      };
    agentVersionId.value = id ?? null;
    previewAgentBasic.value = basic ?? null;
    return null;
  },
});
</script>

<template>
  <BasicModal
    :title="t('pages.ai.agent.previewTitle')"
    width="min(680px, 94vw)"
  >
    <Alert
      class="!mb-3"
      :message="t('pages.ai.agent.previewHint')"
      show-icon
      type="info"
    />
    <!-- embedded 形态由外层给定高度，消息区自行滚动 -->
    <div class="flex h-[72vh] min-h-0 flex-col">
      <AiDialog
        v-if="agentVersionId !== null"
        embedded
        :enable-agent-picker="false"
        :lock-agent="true"
        :platform="previewPlatform"
        :preview-agent-basic="previewAgentBasic"
        :preview-agent-version-id="agentVersionId"
        :show-session-sidebar="false"
      />
    </div>
  </BasicModal>
</template>
