<script setup lang="ts">
import type { ID } from '@/api/common';
import type { AiDialogPlatform } from '@mud/ai/views';
import type {
  AiAgentBasicConfig,
  AiChatStreamChunk,
} from '@mud/contracts/ai';

import { computed, ref } from 'vue';

import { useVbenModal } from '@/components';
import { appConfig } from '@/hooks/app-config';
import { AiDialog } from '@mud/ai/views';
import { useI18n } from '@mud/ui/locales';

import { useAdminAiPlatform } from '../assistant/platform';

/**
 * 草稿试聊弹窗：嵌入标准 AiDialog 的 embedded 形态，
 * 请求走 `/ai/agent/preview-chat/stream`（不落会话/不记用量、忽略 sessionId），
 * 配置取「最近一次保存的草稿版本」。权限由后端 ai:agent:edit 守护。
 */
const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const basePlatform = useAdminAiPlatform();
const previewPlatform = computed<AiDialogPlatform>(() => ({
  ...basePlatform,
  onStreamChunk: (chunk) => onTrialStream.value?.(chunk),
  streamUrl: `${appConfig.apiURL}/ai/agent/preview-chat/stream`,
}));

/** 当前试聊的草稿版本：打开时由父组件通过 setData 传入 */
const agentVersionId = ref<ID | null>(null);
/**
 * 草稿的基础交互配置（背景图/开场白/快捷指令/推荐问题）：
 * 预览面板没有选中的真实智能体，展示项必须由父组件用当前表单值提供。
 */
const previewAgentBasic = ref<AiAgentBasicConfig | null>(null);
const onTrialStream = ref<((chunk: AiChatStreamChunk) => void) | null>(null);

const [BasicModal, modalApi] = useVbenModal({
  contentClass: 'agent-preview-modal-body',
  footer: false,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const {
      agentVersionId: id,
      previewAgentBasic: basic,
      onTrialStream: cb,
    } = modalApi.getData() as {
      agentVersionId?: ID | null;
      onTrialStream?: (chunk: AiChatStreamChunk) => void;
      previewAgentBasic?: AiAgentBasicConfig | null;
    };
    agentVersionId.value = id ?? null;
    previewAgentBasic.value = basic ?? null;
    onTrialStream.value = cb ?? null;
    return null;
  },
  onClosed() {
    agentVersionId.value = null;
    onTrialStream.value = null;
  },
});
</script>

<template>
  <BasicModal
    :title="t('pages.ai.agent.previewTitle')"
    width="min(760px, 94vw)"
  >
    <div class="agent-preview-inner flex min-h-0 flex-col">
      <p class="text-muted-foreground shrink-0 pb-2 text-[11px] leading-4">
        {{ t('pages.ai.agent.previewHint') }}
      </p>
      <!-- 非全屏随内容自适应高度；超过弹窗上限后仅消息列表内部滚动 -->
      <div class="agent-preview-chat-wrap flex min-h-0 flex-col">
        <AiDialog
          v-if="agentVersionId !== null"
          preview-compact
          embedded
          :enable-agent-picker="false"
          :lock-agent="true"
          :platform="previewPlatform"
          :preview-agent-basic="previewAgentBasic"
          :preview-agent-version-id="agentVersionId"
          :show-session-sidebar="false"
        />
      </div>
    </div>
  </BasicModal>
</template>

<style>
/* Modal 默认内容容器自带 overflow-y-auto 与 max-h，必须覆盖后才能避免双滚动条 */
.vben-modal .agent-preview-modal-body {
  display: flex;
  height: auto;
  max-height: min(68vh, 720px, calc(100vh - 160px));
  min-height: 0;
  flex-direction: column;
  overflow: hidden !important;
}

/*
 * 贯通真实 DOM 链路（Vben 的 .vben-modal-content 夹心与 antdv-next Spin 根节点 .ant-spin）：
 * 统一设为纵向 flex + min-height: 0 + height: auto，主尺寸全部交给 flex 分配，不用百分比高度传递。
 */
.vben-modal .agent-preview-modal-body > .vben-modal-content,
.vben-modal .agent-preview-modal-body .agent-preview-inner,
.vben-modal .agent-preview-modal-body .agent-preview-chat-wrap,
.vben-modal .agent-preview-modal-body .agent-preview-chat-wrap > div,
.vben-modal .agent-preview-modal-body .agent-preview-chat-wrap > div > .ant-spin,
.vben-modal .agent-preview-modal-body .ant-spin-container,
.vben-modal .agent-preview-modal-body .ant-spin-container > div,
.vben-modal .agent-preview-modal-body .ant-spin-container > div > div,
.vben-modal .agent-preview-modal-body .relative.min-h-0.flex-1,
.vben-modal
  .agent-preview-modal-body
  .relative.min-h-0.flex-1
  > .overflow-y-auto {
  display: flex;
  height: auto !important;
  min-height: 0;
  flex-direction: column;
}

/* 头部、提示、输入区等固定项不参与纵向压缩 */
.vben-modal .agent-preview-modal-body .agent-preview-inner > :not(.agent-preview-chat-wrap),
.vben-modal .agent-preview-modal-body .agent-preview-chat-wrap > div > :not(.ant-spin),
.vben-modal .agent-preview-modal-body .ant-spin-container > div > div > :not(.relative) {
  flex-shrink: 0;
}

/* 非全屏：flex-grow 全为 0，弹窗随内容收缩；触顶 max-height 后仅消息列表滚动框收缩并内部滚动 */
.vben-modal .agent-preview-modal-body > .vben-modal-content,
.vben-modal .agent-preview-modal-body .agent-preview-inner,
.vben-modal .agent-preview-modal-body .agent-preview-chat-wrap,
.vben-modal .agent-preview-modal-body .agent-preview-chat-wrap > div,
.vben-modal .agent-preview-modal-body .agent-preview-chat-wrap > div > .ant-spin,
.vben-modal .agent-preview-modal-body .ant-spin-container,
.vben-modal .agent-preview-modal-body .ant-spin-container > div,
.vben-modal .agent-preview-modal-body .ant-spin-container > div > div,
.vben-modal .agent-preview-modal-body .relative.min-h-0.flex-1,
.vben-modal
  .agent-preview-modal-body
  .relative.min-h-0.flex-1
  > .overflow-y-auto {
  flex: 0 1 auto;
}

/* 全屏：按 Vben 自身 h-full 体系铺满 .ant-modal-body，消息列表 flex 1 占满剩余空间 */
.vben-modal.vben-modal-fullscreen .agent-preview-modal-body {
  height: 100% !important;
  max-height: none;
}

.vben-modal.vben-modal-fullscreen .agent-preview-modal-body > .vben-modal-content,
.vben-modal.vben-modal-fullscreen .agent-preview-modal-body .agent-preview-inner,
.vben-modal.vben-modal-fullscreen .agent-preview-modal-body .agent-preview-chat-wrap,
.vben-modal.vben-modal-fullscreen .agent-preview-modal-body .agent-preview-chat-wrap > div,
.vben-modal.vben-modal-fullscreen .agent-preview-modal-body .ant-spin-container,
.vben-modal.vben-modal-fullscreen .agent-preview-modal-body .ant-spin-container > div,
.vben-modal.vben-modal-fullscreen .agent-preview-modal-body .ant-spin-container > div > div,
.vben-modal.vben-modal-fullscreen .agent-preview-modal-body .relative.min-h-0.flex-1,
.vben-modal.vben-modal-fullscreen
  .agent-preview-modal-body
  .relative.min-h-0.flex-1
  > .overflow-y-auto {
  flex: 1 1 0%;
}

.vben-modal.vben-modal-fullscreen
  .agent-preview-modal-body
  .agent-preview-chat-wrap
  > div
  > .ant-spin {
  flex: 1 1 0%;
}
</style>
